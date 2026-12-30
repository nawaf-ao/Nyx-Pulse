using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using Microsoft.Win32;
using IOPath=System.IO.Path;

partial class Pulse
{
    // A checksum list is data, never a trusted instruction to load or install a file.
    static class OfflineRelease
    {
        const string Component=@"(0|[1-9][0-9]{0,5})";
        static int[] Parts(string version)
        {
            if(string.IsNullOrEmpty(version) || version.Length>40) throw new InvalidDataException();
            var m=Regex.Match(version,@"\A"+Component+@"\."+Component+@"\."+Component+
                @"(?:-(beta|rc)\.([1-9][0-9]{0,5}))?\z",RegexOptions.CultureInvariant);
            if(!m.Success) throw new InvalidDataException();
            return new[]{int.Parse(m.Groups[1].Value),int.Parse(m.Groups[2].Value),int.Parse(m.Groups[3].Value),
                m.Groups[4].Value=="beta"?0:m.Groups[4].Value=="rc"?1:2,
                m.Groups[5].Success?int.Parse(m.Groups[5].Value):0};
        }
        internal static int Compare(string a,string b)
        {
            int[] x=Parts(a),y=Parts(b);
            for(int i=0;i<x.Length;i++) if(x[i]!=y[i]) return x[i].CompareTo(y[i]);
            return 0;
        }
        static readonly string[] kinds={"Setup.exe","Portable.zip","Source.zip"};
        internal static string Parse(string text,Dictionary<string,string> hashes)
        {
            if(string.IsNullOrEmpty(text) || text.Length>2048) throw new InvalidDataException();
            string version=null;
            var parsed=new Dictionary<string,string>(StringComparer.Ordinal);
            using(var reader=new StringReader(text))
            {
                for(int i=0;i<kinds.Length;i++)
                {
                    var line=reader.ReadLine();
                    if(line==null) throw new InvalidDataException();
                    var match=Regex.Match(line,@"\A([0-9A-Fa-f]{64})  (NyxPulse-([0-9a-z.-]{5,40})-(Setup\.exe|Portable\.zip|Source\.zip))\z");
                    if(!match.Success) throw new InvalidDataException();
                    string next=match.Groups[3].Value,name=match.Groups[2].Value;
                    Parts(next);
                    if((version!=null && version!=next) || parsed.ContainsKey(name)) throw new InvalidDataException();
                    parsed.Add(name,match.Groups[1].Value);
                    version=next;
                }
                if(reader.ReadLine()!=null) throw new InvalidDataException();
            }
            foreach(var pair in parsed) hashes.Add(pair.Key,pair.Value);
            return version;
        }
        static FileStream OpenLocal(string file,int limit)
        {
            var root=IOPath.GetPathRoot(file);
            if(string.IsNullOrEmpty(root) || root.StartsWith(@"\\") || new DriveInfo(root).DriveType==DriveType.Network ||
               (File.GetAttributes(file)&FileAttributes.ReparsePoint)!=0) throw new InvalidDataException();
            var stream=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read);
            if(stream.Length>0 && stream.Length<=limit) return stream;
            stream.Dispose();
            throw new InvalidDataException();
        }
        internal static string Read(string file,Dictionary<string,string> hashes)
        {
            using(var input=OpenLocal(file,2048))
            using(var reader=new StreamReader(input,new UTF8Encoding(false,true),false))
                return Parse(reader.ReadToEnd(),hashes);
        }
        internal static bool Verify(string file,Dictionary<string,string> hashes)
        {
            string expected;
            if(!hashes.TryGetValue(IOPath.GetFileName(file),out expected)) return false;
            using(var input=OpenLocal(file,256*1024*1024))
            using(var sha=SHA256.Create())
                return string.Equals(BitConverter.ToString(sha.ComputeHash(input)).Replace("-",""),expected,StringComparison.OrdinalIgnoreCase);
        }
        internal static void Check()
        {
            var table=new Dictionary<string,string>();
            const string v="0.9.0-rc.1";
            var list=string.Join("\n",kinds.Select(k=>new string('a',64)+"  NyxPulse-"+v+"-"+k));
            if(Parse(list,table)!=v || table.Count!=3 || Compare(v,"0.9.0-beta.99")<=0 ||
               Compare("0.9.0",v)<=0 || Compare("0.9.0-beta.2","0.9.0-beta.11")>=0)
                throw new InvalidDataException("Release comparison");
            foreach(string bad in new[]{list+"x",list.Replace("Setup.exe","Source.zip"),list.Replace("rc.1","rc.01"),
                    list.Replace("NyxPulse","../NyxPulse"),list.Replace("1-Setup","2-Setup"),list.Substring(1)})
            {
                bool rejected=false;
                try { Parse(bad,new Dictionary<string,string>()); } catch(InvalidDataException){rejected=true;}
                if(!rejected) throw new InvalidDataException("Ambiguous release manifest");
            }
        }
    }
    bool checkingRelease;
    async void CheckReleaseFile()
    {
        if(test || checkingRelease) return;
        checkingRelease=true;
        const string title="Check a downloaded release";
        try
        {
            var picker=new OpenFileDialog {Title="Choose SHA256SUMS from a trusted release",Filter="Checksum list|SHA256SUMS;*.sha256|All files|*.*"};
            if(picker.ShowDialog()!=true) return;
            string file=picker.FileName;
            var hashes=new Dictionary<string,string>();
            string version=await Task.Run(()=>OfflineRelease.Read(file,hashes));
            int order=OfflineRelease.Compare(version,VersionLabel.Split('+')[0]);
            string verdict=order>0?"A newer release is listed.":order<0?"Your version is newer.":"The versions match.";
            if(MessageBox.Show(verdict+"\n\nRunning   "+VersionLabel+"\nSelected   "+version+
                "\n\nCompare a local download with this checksum list? A match checks file integrity only. Confirm the source separately. Pulse will not open or install the file.",
                title,MessageBoxButton.YesNo,MessageBoxImage.Information)!=MessageBoxResult.Yes) return;
            var pick=new OpenFileDialog {Title="Select the original release file",Filter="Pulse packages|*.exe;*.zip"};
            if(pick.ShowDialog()!=true) return;
            string artifact=pick.FileName;
            bool ok=await Task.Run(()=>OfflineRelease.Verify(artifact,hashes));
            MessageBox.Show(ok?"The file name and SHA-256 match the selected list.":"The name or SHA-256 does not match. Do not install this file.",title,
                MessageBoxButton.OK,ok?MessageBoxImage.Information:MessageBoxImage.Warning);
        }
        catch(Exception) { MessageBox.Show("Choose an original Pulse SHA256SUMS list and package on a local drive.",title); }
        finally { checkingRelease=false; }
    }
}
