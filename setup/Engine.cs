using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;
using System.Web.Script.Serialization;

// Setup never loads an existing application as a managed assembly. The digest
// identifies the payload bundled at build time. It is not a publisher signature.
internal static class SetupEngine
{
    const string Id="NyxPulseBeta";
    const string RunKey=@"Software\Microsoft\Windows\CurrentVersion\Run";
    const string ProgramsKey=@"Software\Microsoft\Windows\CurrentVersion\Uninstall\"+Id;
    static readonly string Local=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    internal static readonly string Root=Path.Combine(Local,"Programs","NyxPulse");
    static readonly string Data=Path.Combine(Local,Id);
    internal static readonly string App=Path.Combine(Root,"NyxPulse.exe");
    internal static readonly string Setup=Path.Combine(Root,"NyxPulseSetup.exe");
    internal static readonly string Self=Assembly.GetExecutingAssembly().Location;
    static readonly string License=Path.Combine(Root,"LICENSE");
    static readonly string Shortcut=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs),"Nyx Pulse.lnk");
    static readonly string Journal=Path.Combine(Root,"setup.pending");
    static readonly string Receipt=Path.Combine(Root,"setup.receipt");
    static readonly string Previous=Path.Combine(Root,"previous.dat");
    static readonly string[] Files={App,Setup,License,Shortcut,Receipt,Previous};
    static readonly string[] Preferences=new[]{"settings","profile-0","profile-1","profile-2","profile-3"}
        .SelectMany(x=>new[]{Path.Combine(Data,x+".json"),Path.Combine(Data,x+".json.bak")}).ToArray();
    static readonly string[] Fields={"DisplayName","DisplayVersion","DisplayIcon","InstallLocation",
        "UninstallString","QuietUninstallString","Publisher","NoModify","NoRepair"};
    static readonly Encoding Wire=Encoding.GetEncoding(28591);
    const int MaxFile=8*1024*1024;
    const int MaxBundle=32*1024*1024;

    internal static bool ValidVersion(string version)
    {
        return version!=null && Regex.IsMatch(version,
            @"\A(?:0|[1-9][0-9]{0,5})(?:\.(?:0|[1-9][0-9]{0,5})){2}(?:-(?:rc|beta)\.[1-9][0-9]{0,5})?\z");
    }
    internal static int CompareVersions(string first,string second)
    {
        if(!ValidVersion(first) || !ValidVersion(second)) throw new ArgumentException();
        var a=first.Split('.','-');
        var b=second.Split('.','-');
        for(int i=0;i<3;i++) {
            int result=int.Parse(a[i]).CompareTo(int.Parse(b[i]));
            if(result!=0) return result;
        }
        if(a.Length==3 || b.Length==3) return b.Length.CompareTo(a.Length);
        if(a[3]!=b[3]) return a[3]=="rc"?1:-1;
        return int.Parse(a[4]).CompareTo(int.Parse(b[4]));
    }
    static string Hash(byte[] bytes)
    {
        using(var sha=SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","");
    }
    static bool PublicId(byte[] bytes)
    {
        return bytes!=null && bytes.Length>=1024 && bytes.Length<=MaxFile &&
            Wire.GetString(bytes).Contains(Wire.GetString(Encoding.Unicode.GetBytes(Id)));
    }
    internal static bool PayloadValid(byte[] bytes) { return PublicId(bytes) && Hash(bytes)==BuildStamp.Hash; }
    static void Require(bool ok)
    {
        if(!ok) throw new InvalidDataException("The installation could not be verified.");
    }
    internal static bool SamePath(string a,string b)
    {
        return string.Equals(a,b,StringComparison.OrdinalIgnoreCase);
    }
    static string Quote(string path) { return "\""+path+"\""; }
    internal static byte[] Resource(string name)
    {
        using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
        using(var buffer=new MemoryStream()) {
            stream.CopyTo(buffer);
            return buffer.ToArray();
        }
    }
    // Refuse links and junctions, including ancestors. Never enumerate and
    // delete a directory tree. All writable filenames are fixed by Setup.
    static void Guard(string path)
    {
        Require(Path.IsPathRooted(path));
        for(string p=Path.GetFullPath(path);p!=null;p=Path.GetDirectoryName(p)) {
            try { Require((File.GetAttributes(p)&FileAttributes.ReparsePoint)==0); }
            catch(FileNotFoundException) {}
            catch(DirectoryNotFoundException) {}
        }
    }
    static byte[] Read(string path)
    {
        if(!SamePath(path,Self) || SamePath(path,Setup)) Guard(path);
        if(!File.Exists(path)) return null;
        long limit=path==Previous || path==Journal?MaxBundle:MaxFile;
        if(Preferences.Contains(path)) limit=65536;
        Require(new FileInfo(path).Length<=limit);
        return File.ReadAllBytes(path);
    }
    static void Put(string path,byte[] bytes)
    {
        Guard(path);
        if(bytes==null) {
            if(File.Exists(path)) File.Delete(path);
            return;
        }
        if(File.Exists(path) && bytes.SequenceEqual(Read(path))) return;
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        string stage=path+"."+Guid.NewGuid().ToString("N")+".new";
        try {
            using(var f=new FileStream(stage,FileMode.CreateNew,FileAccess.Write,FileShare.None)) {
                f.Write(bytes,0,bytes.Length);
                f.Flush(true);
            }
            Require(Hash(File.ReadAllBytes(stage))==Hash(bytes));
            if(File.Exists(path)) File.Replace(stage,path,null);
            else File.Move(stage,path);
        } finally { if(File.Exists(stage)) File.Delete(stage); }
    }
    static string PublicVersion(string path)
    {
        Require(PublicId(Read(path)));
        var info=FileVersionInfo.GetVersionInfo(path);
        Require(info.ProductName=="Nyx Pulse" && info.FileDescription=="Nyx Pulse" &&
                info.InternalName=="NyxPulse.exe" && ValidVersion(info.ProductVersion));
        return info.ProductVersion;
    }

    // DPAPI gives per-user confidentiality and integrity. Packed records are
    // positional, never unpacked to paths supplied by an archive.
    static byte[] Salt(string kind) { return Encoding.UTF8.GetBytes(Id+".setup.v1."+kind); }
    static byte[] Pack(string kind,params byte[][] parts)
    {
        using(var buffer=new MemoryStream())
        using(var writer=new BinaryWriter(buffer)) {
            foreach(byte[] bytes in parts) {
                writer.Write(bytes==null?-1:bytes.Length);
                if(bytes!=null) writer.Write(bytes);
            }
            writer.Flush();
            var output=ProtectedData.Protect(buffer.ToArray(),Salt(kind),DataProtectionScope.CurrentUser);
            Require(output.Length<=MaxBundle);
            return output;
        }
    }
    static byte[][] Unpack(string kind,byte[] bytes,int count)
    {
        var parts=new byte[count][];
        using(var stream=new MemoryStream(ProtectedData.Unprotect(bytes,Salt(kind),DataProtectionScope.CurrentUser)))
        using(var reader=new BinaryReader(stream)) {
            for(int i=0;i<count;i++) {
                int size=reader.ReadInt32();
                Require(size>=-1 && size<=stream.Length-stream.Position);
                if(size>=0) parts[i]=reader.ReadBytes(size);
            }
            Require(stream.Position==stream.Length);
            return parts;
        }
    }
    static byte[] Fingerprint()
    {
        return Encoding.ASCII.GetBytes(string.Join("|",new[]{App,Setup,License}.Select(path=>Hash(Read(path)))));
    }
    static bool OwnedRegistration()
    {
        using(var key=Registry.CurrentUser.OpenSubKey(ProgramsKey)) {
            if(key==null) return false;
            Require(SamePath(key.GetValue("InstallLocation") as string,Root) &&
                SamePath(key.GetValue("UninstallString") as string,Quote(Setup)+" --remove"));
            return true;
        }
    }
    static void Register(bool enabled)
    {
        if(!enabled) {
            using(var key=Registry.CurrentUser.OpenSubKey(ProgramsKey,true)) {
                if(key==null) return;
                foreach(var name in Fields) key.DeleteValue(name,false);
                if(key.SubKeyCount!=0 || key.ValueCount!=0) return;
            }
            Registry.CurrentUser.DeleteSubKey(ProgramsKey,false);
            return;
        }
        using(var key=Registry.CurrentUser.CreateSubKey(ProgramsKey)) {
            object[] values={"Nyx Pulse",PublicVersion(App),Quote(App)+",0",Root,
                Quote(Setup)+" --remove",Quote(Setup)+" --uninstall","Nyx Pulse contributors",1,1};
            for(int i=0;i<Fields.Length;i++) key.SetValue(Fields[i],values[i]);
        }
    }
    static bool OwnsStartup()
    {
        using(var key=Registry.CurrentUser.OpenSubKey(RunKey)) {
            var value=key==null?null:key.GetValue(Id) as string;
            return SamePath(value,Quote(App)) || SamePath(value,App);
        }
    }
    internal static bool OtherStartup()
    {
        using(var key=Registry.CurrentUser.OpenSubKey(RunKey))
            return key!=null && key.GetValue(Id)!=null && !OwnsStartup();
    }
    static void RemoveStartup()
    {
        if(!OwnsStartup()) return;
        using(var key=Registry.CurrentUser.OpenSubKey(RunKey,true)) {
            if(key!=null && OwnsStartup()) key.DeleteValue(Id,false);
        }
    }
    static void RestoreStartup()
    {
        using(var key=Registry.CurrentUser.CreateSubKey(RunKey))
            if(key.GetValue(Id)==null) key.SetValue(Id,Quote(App));
    }
    static dynamic Shell() { return Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")); }
    static void ShortcutCheck()
    {
        Guard(Shortcut);
        if(!File.Exists(Shortcut)) return;
        dynamic link=Shell().CreateShortcut(Shortcut);
        Require(SamePath((string)link.TargetPath,App) && string.IsNullOrEmpty((string)link.Arguments));
    }
    static void CreateShortcut()
    {
        string dir=Path.GetDirectoryName(Shortcut);
        Directory.CreateDirectory(dir);
        string tmp=Path.Combine(dir,"Nyx-"+Guid.NewGuid().ToString("N")+".lnk");
        try {
            dynamic link=Shell().CreateShortcut(tmp);
            link.TargetPath=App;
            link.WorkingDirectory=Root;
            link.Save();
            Put(Shortcut,Read(tmp));
            Require(File.Exists(Shortcut));
            ShortcutCheck();
        } finally { if(File.Exists(tmp)) File.Delete(tmp); }
    }
    static void CheckExisting()
    {
        bool registered=OwnedRegistration();
        ShortcutCheck();
        if(File.Exists(App)) PublicVersion(App);
        if(!File.Exists(Receipt)) {
            // Allow the older public installation with just the verified app.
            Require(!registered && !File.Exists(Setup) && !File.Exists(Previous) && !File.Exists(License));
            return;
        }
        var saved=Unpack("receipt",Read(Receipt),1);
        Require(saved[0].SequenceEqual(Fingerprint()));
        if(File.Exists(Previous)) Unpack("previous",Read(Previous),Preferences.Length+1);
    }
    static void BeginTransaction(bool restoreSettings,bool removing)
    {
        var old=Files.Select(Read).ToList();
        old.Add(new byte[]{(byte)(OwnedRegistration()?1:0),(byte)(removing && OwnsStartup()?1:0),
                           (byte)(restoreSettings?1:0)});
        if(restoreSettings) old.AddRange(Preferences.Select(Read));
        Require(!File.Exists(Journal));
        Put(Journal,Pack(restoreSettings?"rollback":"transaction",old.ToArray()));
    }
    static void Recover()
    {
        var raw=Read(Journal);
        if(raw==null) return;
        byte[][] old;
        try { old=Unpack("transaction",raw,Files.Length+1); }
        catch(CryptographicException) { old=Unpack("rollback",raw,Files.Length+1+Preferences.Length); }
        for(int i=0;i<Files.Length;i++) {
            if(SamePath(Self,Files[i]) && File.Exists(Files[i])) {
                Require(old[i]!=null && Read(Self).SequenceEqual(old[i]));
                continue;
            }
            Put(Files[i],old[i]);
        }
        byte[] flags=old[Files.Length];
        if(flags[2]!=0)
            for(int i=0;i<Preferences.Length;i++) Put(Preferences[i],old[Files.Length+1+i]);
        Register(flags[0]!=0);
        if(flags[1]!=0) RestoreStartup();
        File.Delete(Journal);
    }
    internal static void HandOff(string action)
    {
        Guard(Self);
        string dir=Path.Combine(Path.GetTempPath(),"NyxPulse-"+Guid.NewGuid().ToString("N"));
        Guard(dir);
        Directory.CreateDirectory(dir);
        string copy=Path.Combine(dir,"NyxPulseSetup.exe");
        File.Copy(Self,copy,false);
        Require(Hash(Read(Self))==Hash(Read(copy)));
        var info=new ProcessStartInfo(copy,action) {UseShellExecute=false,WorkingDirectory=dir};
        using(var parent=Process.GetCurrentProcess())
            info.EnvironmentVariables["NYXPULSE_SETUP_PARENT"]=parent.Id.ToString();
        using(var child=Process.Start(info)) Require(child!=null);
    }
    internal static void WaitForParent()
    {
        int id;
        if(!int.TryParse(Environment.GetEnvironmentVariable("NYXPULSE_SETUP_PARENT"),out id)) return;
        Environment.SetEnvironmentVariable("NYXPULSE_SETUP_PARENT",null);
        try {
            using(var parent=Process.GetProcessById(id))
                if(!parent.HasExited && SamePath(parent.MainModule.FileName,Setup))
                    Require(parent.WaitForExit(15000));
        } catch(ArgumentException) {} catch(InvalidOperationException) {}
    }
    // Only these builds share the same encrypted consent and history formats.
    static bool Compatible(string version)
    {
        return new[]{"0.9.0-beta.20","0.9.0-beta.21","0.9.0-beta.22","0.9.0-rc.1"}.Contains(version);
    }

    // A damaged receipt must not authorize replacing an unknown app. Accept only
    // the exact matching setup, executable, license and uninstall registration.
    // Save the old metadata beside the receipt without interpreting or deleting it.
    static void Repair()
    {
        Require(OwnedRegistration() && PublicVersion(App)==BuildStamp.Version &&
            PayloadValid(Read(App)) && Read(Self).SequenceEqual(Read(Setup)) &&
            Read(License).SequenceEqual(Resource("LICENSE")));
        ShortcutCheck();
        string suffix="."+Guid.NewGuid().ToString("N")+".retired";
        foreach(string file in new[]{Journal,Previous,Receipt}) {
            if(!File.Exists(file)) continue;
            Guard(file);
            File.Move(file,file+suffix);
        }
        Put(Receipt,Pack("receipt",Fingerprint()));
        CheckExisting();
    }
    static void Install()
    {
        var payload=Resource("NyxPulse.exe");
        Require(PayloadValid(payload));
        if(File.Exists(App)) {
            int comparison=CompareVersions(BuildStamp.Version,PublicVersion(App));
            Require(comparison>=0);
            if(comparison>0 && Compatible(PublicVersion(App)) && Compatible(BuildStamp.Version)) {
                var backup=new[]{Read(App)}.Concat(Preferences.Select(Read)).ToArray();
                Put(Previous,Pack("previous",backup));
            }
        }
        Put(App,payload);
        Require(PayloadValid(Read(App)) && PublicVersion(App)==BuildStamp.Version);
        if(!SamePath(Self,Setup)) Put(Setup,Read(Self));
        Require(Read(Self).SequenceEqual(Read(Setup)));
        Put(License,Resource("LICENSE"));
        Put(Receipt,Pack("receipt",Fingerprint()));
        CreateShortcut();
        Register(true);
    }
    static Dictionary<string,object> Json(byte[] bytes)
    {
        if(bytes==null) return null;
        try {
            string text=Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF');
            return new JavaScriptSerializer {MaxJsonLength=65536,RecursionLimit=12}
                .DeserializeObject(text) as Dictionary<string,object>;
        } catch(ArgumentException) { return null; }
          catch(InvalidOperationException) { return null; }
    }
    static object Value(Dictionary<string,object> data,string key)
    {
        object result;
        return data!=null && data.TryGetValue(key,out result)?result:null;
    }
    // An older layout cannot silently bring back ping traffic. Check both
    // saved copies against the CURRENT primary file, never its stale backup.
    static byte[] KeepOptOuts(byte[] prior,Dictionary<string,object> current,bool settings,bool sameProfile)
    {
        var restored=Json(prior);
        Require(restored!=null); // Ambiguous saved preferences block rollback.
        bool changed=false;
        if(settings) {
            foreach(string key in new[]{"rememberHistory","rememberTraffic","diskAlerts"})
                if(object.Equals(true,Value(restored,key)) && !object.Equals(true,Value(current,key))) {
                    restored[key]=false;
                    changed=true;
                }
        } else {
            var old=Value(restored,"visible") as object[];
            var now=Value(current,"visible") as object[];
            if(old!=null && old.Contains("internetQuality") &&
                (!sameProfile || now==null || !now.Contains("internetQuality"))) {
                var visible=old.Where(key=>!object.Equals(key,"internetQuality")).ToArray();
                restored["visible"]=visible.Length==0?new object[]{"cpu"}:visible;
                changed=true;
            }
        }
        if(!changed) return prior;
        var bytes=Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(restored));
        Require(bytes.Length<=65536);
        return bytes;
    }
    static void Rollback()
    {
        Require(File.Exists(Receipt) && File.Exists(Previous));
        string old=PublicVersion(App);
        var backup=Unpack("previous",Read(Previous),Preferences.Length+1);
        Require(PublicId(backup[0]));
        Put(App,backup[0]);
        Require(Compatible(old) && Compatible(PublicVersion(App)) && CompareVersions(PublicVersion(App),old)<0);
        // A rollback never restores encrypted service consent or plan history.
        var settings=Json(Read(Preferences[0]));
        string profile=Value(settings,"activeProfile") as string;
        bool same=profile!=null && profile==(Value(Json(backup[1]),"activeProfile") as string);
        for(int i=0;i<Preferences.Length;i+=2) {
            var live=Json(Read(Preferences[i]));
            for(int j=i;j<=i+1;j++) {
                byte[] before=backup[j+1]??Read(Preferences[j]);
                if(before!=null) Put(Preferences[j],KeepOptOuts(before,live,i==0,same));
            }
        }
        Put(Previous,null);
        Put(Receipt,Pack("receipt",Fingerprint()));
        Register(true);
    }
    static void Uninstall()
    {
        Require(File.Exists(Receipt));
        Register(false);
        RemoveStartup();
        foreach(var path in Files) Put(path,null);
    }
    internal static int Apply(string operation)
    {
        bool fresh;
        using(var appLock=new Mutex(true,"Local\\"+Id,out fresh)) {
            if(!fresh) return 3;
            try {
                foreach(var file in Files) Guard(file);
                Guard(Journal);
                if(operation=="--repair") { Repair(); return 0; }
                Recover();
                CheckExisting();
                if(operation=="--uninstall" && !File.Exists(Receipt) && !File.Exists(App)) return 0;
                if(operation=="--install") {
                    Require(PayloadValid(Resource("NyxPulse.exe")));
                    if(Installed) Require(CompareVersions(BuildStamp.Version,PublicVersion(App))>=0);
                } else if(operation=="--rollback") Require(CanRollback && Managed);
                else if(operation=="--uninstall") Require(Managed);
                else throw new ArgumentException();
                BeginTransaction(operation=="--rollback",operation=="--uninstall");
                try {
                    if(operation=="--install") Install();
                    else if(operation=="--rollback") Rollback();
                    else if(operation=="--uninstall") Uninstall();
                    else throw new ArgumentException();
                    File.Delete(Journal);
                } catch {
                    Recover();
                    throw;
                }
                if(operation=="--uninstall")
                    try { Directory.Delete(Root,false); } catch(IOException) {} catch(UnauthorizedAccessException) {}
                return 0;
            } finally { appLock.ReleaseMutex(); }
        }
    }
    internal static bool CanRollback { get { return File.Exists(Previous); } }
    internal static bool Installed { get { return File.Exists(App); } }
    internal static bool Managed { get { return File.Exists(Receipt); } }
}
