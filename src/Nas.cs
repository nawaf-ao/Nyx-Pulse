using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Threading;

// SSH device monitoring over the system OpenSSH client. A user must establish trust and
// configure a default user key independently. This reader never edits SSH files.
internal static class Nas
{
    internal sealed class Connection
    {
        internal readonly string Host, User, Volume1, Volume2, Platform;
        internal readonly int Port;
        internal Connection(string host, string user, int port, string volume1, string volume2)
            : this(host,user,port,volume1,volume2,"linux") {}
        internal Connection(string host, string user, int port, string volume1, string volume2, string platform)
        {
            Platform=platform;
            Host=host ?? "";
            User=user ?? "";
            Port=port;
            Volume1=volume1 ?? "";
            Volume2=volume2 ?? "";
        }
        static bool Mount(string path)
        {
            if (path=="/") return true;
            if (path.Length<2 || path.Length>256 || path[0]!='/') return false;
            foreach (var part in path.Substring(1).Split('/'))
                if (part=="." || part==".." || !Regex.IsMatch(part,@"\A[A-Za-z0-9_.-]+\z")) return false;
            return true;
        }
        static bool Destination(string host)
        {
            if (host.Length<1 || host.Length>253) return false;
            if (host.Contains(":"))
            {
                IPAddress address;
                return Regex.IsMatch(host,@"\A[0-9a-fA-F:.]+\z") && IPAddress.TryParse(host,out address)
                    && address.AddressFamily==AddressFamily.InterNetworkV6;
            }
            if (Regex.IsMatch(host,@"\A[0-9.]+\z"))
            {
                IPAddress address;
                return IPAddress.TryParse(host,out address) && address.ToString()==host;
            }
            foreach (var part in host.Split('.'))
                if (!Regex.IsMatch(part,@"\A[A-Za-z0-9](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?\z")) return false;
            return true;
        }
        bool PathAllowed(string path)
        {
            return Platform=="windows" ? path=="/" || Regex.IsMatch(path,@"\A[A-Za-z]:\z") : Mount(path);
        }
        internal bool Valid()
        {
            return (Platform=="auto" || Platform=="linux" || Platform=="mac" || Platform=="windows") &&
                Port>0 && Port<=65535 && Destination(Host) &&
                Regex.IsMatch(User,@"\A[A-Za-z_][A-Za-z0-9_.-]{0,63}\z") && PathAllowed(Volume1) &&
                (Volume2.Length==0 || (!string.Equals(Volume1,Volume2,
                    Platform=="windows"?StringComparison.OrdinalIgnoreCase:StringComparison.Ordinal) && PathAllowed(Volume2)));
        }
    }


    const string Options = "-F none -T -a -x -o BatchMode=yes -o StrictHostKeyChecking=yes " +
        "-o UpdateHostKeys=no -o PreferredAuthentications=publickey -o IdentitiesOnly=yes " +
        "-o ControlMaster=no -o ControlPath=none -o ProxyCommand=none -o ProxyJump=none -o LogLevel=ERROR " +
        "-o ClearAllForwardings=yes -o ConnectTimeout=4 -o ConnectionAttempts=1 ";
    static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
    const int OutputLimit=16384, BudgetMs=13500;

    // The login shell only sees a fixed command. Send validated mount paths to
    // /bin/sh on stdin, with LF endings even when Pulse is built from CRLF files.
    static string UnixInput(Connection c,string os)
    {
        if (c==null || !c.Valid() || c.Platform=="windows" || (os!="linux" && os!="mac"))
            throw new ArgumentException("Invalid remote settings.");
        string paths="'"+c.Volume1+"'" + (c.Volume2.Length==0 ? "" : " '"+c.Volume2+"'");
        return "export LC_ALL=C PATH=/usr/bin:/bin:/usr/sbin:/sbin\n"+
            "[ \"$(uname -s)\" = "+(os=="mac"?"Darwin":"Linux")+" ] || exit 1\n"+
            "echo 'PULSE1 "+os+"'\ndf -Pk "+paths+" 2>/dev/null | "+
            "awk 'NR>1 && NF==6 {print \"VOL\",$2,$3,$4,$5,$6}'\n"+
            (os=="mac" ? MacProbe : LinuxProbe).Replace("\r","")+"\necho 'PULSE1 end'\n";
    }
    static string Arguments(Connection c,string os)
    {
        if (c==null || !c.Valid()) throw new ArgumentException("Invalid remote settings.");
        string command=os=="auto"?"uname -s":os=="verify-win"?"cmd.exe /d /c ver":os=="windows" ?
            "powershell.exe -NoLogo -NoProfile -NonInteractive -EncodedCommand "+
            Convert.ToBase64String(Encoding.Unicode.GetBytes(WindowsProbe)) : "/bin/sh -s";
        return Options+"-p "+c.Port.ToString(Inv)+" -l "+c.User+" -- "+c.Host+" "+command;
    }

    // No drive letters, paths or other user-provided text enter the Windows probe.
    const string WindowsProbe=@"$ErrorActionPreference='SilentlyContinue'
$ProgressPreference='SilentlyContinue'
$os=Get-CimInstance Win32_OperatingSystem
if(!$os){exit 1}
'PULSE1 windows'
'SYSTEM '+$os.SystemDrive
'TIME '+[long]((Get-Date)-$os.LastBootUpTime).TotalSeconds
if($os.TotalVisibleMemorySize){'RAM '+[int](100*(1-$os.FreePhysicalMemory/$os.TotalVisibleMemorySize))}
$cpu=Get-CimInstance Win32_PerfFormattedData_PerfOS_Processor -Filter ""Name='_Total'""
if($null -ne $cpu.PercentProcessorTime){'CPU '+$cpu.PercentProcessorTime}
foreach($d in Get-CimInstance Win32_LogicalDisk -Filter 'DriveType=3'){
 if($d.Size -and $null -ne $d.FreeSpace){
  $used=$d.Size-$d.FreeSpace
  'VOL {0} {1} {2} {3}% {4}' -f [long]($d.Size/1KB),[long]($used/1KB),[long]($d.FreeSpace/1KB),[int](100*$used/$d.Size),$d.DeviceID
 }
}
$idx=(Get-NetRoute -DestinationPrefix '0.0.0.0/0' | Sort-Object {$_.RouteMetric+$_.InterfaceMetric} | Select-Object -First 1).InterfaceIndex
if($idx){
 $a=Get-NetAdapter -InterfaceIndex $idx
 if($a){$s=$a | Get-NetAdapterStatistics
 if($null -ne $s.ReceivedBytes -and $null -ne $s.SentBytes){'NET if{0} {1} {2}' -f $idx,$s.ReceivedBytes,$s.SentBytes}}
}
foreach($exe in @(""$env:SystemRoot\System32\nvidia-smi.exe"",""$env:ProgramFiles\NVIDIA Corporation\NVSMI\nvidia-smi.exe"")){
 if(Test-Path -LiteralPath $exe){
  & $exe '--query-gpu=utilization.gpu' '--format=csv,noheader,nounits' | ForEach-Object {'GPU '+$_}
  break
 }
}
'PULSE1 end'
exit 0";

    const string LinuxProbe=@"awk '{print ""TIME"",$1}' /proc/uptime
awk '{print $1,$2,$3}' /proc/loadavg
awk '/^MemTotal:/ {t=$2} /^MemAvailable:/ {a=$2; ok=1} /^MemFree:|^Buffers:|^Cached:/ {f+=$2}
     END {if(t>0) printf ""RAM %.0f\n"",100*(1-(ok?a:f)/t)}' /proc/meminfo
awk 'NR==FNR {if($2==""00000000"" && !dev) dev=$1; next}
     $1==dev"":"" {print ""NET"",dev,$2,$10}' /proc/net/route /proc/net/dev
for d in /sys/class/hwmon/hwmon*; do
  if grep -Eq '^(coretemp|k10temp|cpu_thermal|cpu-thermal)$' ""$d/name"" 2>/dev/null; then cat ""$d""/temp*_input 2>/dev/null; fi
done | sort -nr | head -1 | awk '{print ""TEMP"",$1}'
for d in /sys/class/thermal/thermal_zone*; do
  if grep -Eiq '^(cpu[-_]?thermal|cpu[-_]?therm|x86_pkg_temp|soc[-_]?thermal)$' ""$d/type"" 2>/dev/null; then cat ""$d/temp"" 2>/dev/null; fi
done | sort -nr | head -1 | awk '{print ""TEMP"",$1}'
if [ -x /usr/bin/nvidia-smi ]; then
  /usr/bin/nvidia-smi --query-gpu=utilization.gpu --format=csv,noheader,nounits 2>/dev/null | sort -nr | head -1 | awk '{print ""GPU"",$1}'
fi
{ head -1 /proc/stat; sleep 1; head -1 /proc/stat; } |
  awk '/^cpu / {t=$2+$3+$4+$5+$6+$7+$8+$9; i=$5+$6
    if(NR==2 && t>pt) printf ""CPU %.0f\n"",100*(1-(i-pi)/(t-pt))
    pt=t; pi=i}'";

    const string MacProbe=@"sysctl -n kern.boottime | awk -v now=""$(date +%s)"" '{if($4+0>0) printf ""TIME %.0f\n"",now-($4+0)}'
vm_stat | awk -v t=""$(sysctl -n hw.memsize)"" '/page size of/ {size=$(NF-1)}
     /^Pages free:|^Pages inactive:/ {f+=$NF; ok=1}
     END {if(t>0 && size>0 && ok) printf ""RAM %.0f\n"",100*(1-(f*size)/t)}'
dev=$(route -n get default 2>/dev/null | awk '/interface:/ {print $2; exit}')
netstat -ibn | awk -v dev=""$dev"" '$1==dev && $3~/^<Link/ {print ""NET"",dev,$7,$10; exit}'
top -l 2 -n 0 | awk '/^CPU usage:/ {idle=$(NF-1); ok=1}
     END {if(ok) printf ""CPU %.0f\n"",100-idle}'";

    static int Remaining(Stopwatch elapsed) { return Math.Max(0,BudgetMs-(int)elapsed.ElapsedMilliseconds); }
    static void Stop(Process p)
    {
        try { if(!p.HasExited) p.Kill(); }
        catch (Win32Exception) {}
        catch (InvalidOperationException) {}
    }
    static async Task SendInput(Stream stream,byte[] bytes)
    {
        using(stream) { if(bytes.Length>0) await stream.WriteAsync(bytes,0,bytes.Length).ConfigureAwait(false); }
    }

    // An unsupported 'uname' is the only nonzero exit that merits a Windows
    // version check. Transport/authentication errors are never retried in this sample.
    static string Read(Connection c,string os,CancellationToken token,Stopwatch elapsed,out string error)
    {
        string ssh=Path.Combine(Environment.SystemDirectory,@"OpenSSH\ssh.exe");
        error="Windows OpenSSH client unavailable.";
        if (!File.Exists(ssh)) return null;
        var bytes=Encoding.ASCII.GetBytes(os=="linux" || os=="mac" ? UnixInput(c,os) : "");
        try
        {
            using (var p=new Process())
            {
                p.StartInfo=new ProcessStartInfo(ssh,Arguments(c,os)) {
                    UseShellExecute=false, CreateNoWindow=true, WorkingDirectory=Environment.SystemDirectory,
                    RedirectStandardOutput=true, RedirectStandardError=true, RedirectStandardInput=true,
                    StandardOutputEncoding=Encoding.UTF8
                };
                token.ThrowIfCancellationRequested();
                error="Remote check timed out.";
                if(Remaining(elapsed)==0) return null;
                p.Start();
                using(token.Register(()=>Stop(p)))
                try
                {
                    var output=new char[OutputLimit+1];
                    var errors=new char[OutputLimit+1];
                    var data=p.StandardOutput.ReadBlockAsync(output,0,output.Length);
                    var diagnostics=p.StandardError.ReadBlockAsync(errors,0,errors.Length);
                    var input=SendInput(p.StandardInput.BaseStream,bytes);
                    if (!p.WaitForExit(Remaining(elapsed)) ||
                        !Task.WaitAll(new Task[]{data,diagnostics,input},Remaining(elapsed))) return null;
                    error="SSH failed. Check connection, trusted host and default key.";
                    if (data.Result>OutputLimit || diagnostics.Result>OutputLimit || p.ExitCode==255 ||
                        (p.ExitCode!=0 && os!="auto")) return null;
                    error=null;
                    return p.ExitCode==0 ? new string(output,0,data.Result) : "";
                }
                finally { Stop(p); }
            }
        }
        catch (Win32Exception) { error="Windows could not run SSH."; }
        catch (InvalidOperationException) { error="SSH process unavailable."; }
        catch (IOException) { error="SSH output unavailable."; }
        catch (AggregateException) { error="SSH output unavailable."; }
        finally { token.ThrowIfCancellationRequested(); }
        return null;
    }

    internal static string Report(Connection connection) { return new Reader().Sample(connection).detail; }
    static string Format(string text) { return new Reader().Parse(text).detail; }


    internal sealed class Reader
    {
        string lastDevice,detected;
        double lastTime;
        long lastIn,lastOut;
        Connection previous;
        static string Speed(double bytes)
        {
            return bytes>=1e9 ? (bytes/1e9).ToString("0.0",Inv)+" GB/s" :
                   bytes>=1e6 ? (bytes/1e6).ToString("0.#",Inv)+" MB/s" :
                   bytes>=1000 ? (bytes/1000).ToString("0.#",Inv)+" KB/s" : bytes.ToString("0",Inv)+" B/s";
        }
        static string Size(long kib)
        {
            return kib>=1073741824 ? (kib/1073741824d).ToString("0.##",Inv)+" TiB" :
                   kib>=1048576 ? (kib/1048576d).ToString("0.##",Inv)+" GiB" :
                   kib>=1024 ? (kib/1024d).ToString("0.#",Inv)+" MiB" : kib.ToString(Inv)+" KiB";
        }
        internal static string Identify(string raw)
        {
            switch(raw.Trim())
            {
                case "Linux": return "linux";
                case "Darwin": return "mac";
                case "": return null;
                default: return null;
            }
        }
        internal static bool IsWindowsVersion(string line)
        {
            return Regex.IsMatch(line.Trim(),@"\AMicrosoft Windows \[[^\r\n\]]{0,80}[0-9]+\.[0-9]+\.[0-9.]+\]\z",
                RegexOptions.CultureInvariant|RegexOptions.IgnoreCase);
        }
        internal Pulse.Snapshot Sample(Connection c,CancellationToken token=default(CancellationToken))
        {
            token.ThrowIfCancellationRequested();
            if(c==null || !c.Valid()) return Failure("Check remote device settings.");
            if(previous!=c)
            {
                previous=c;
                lastDevice=detected=null;
            }
            var elapsed=Stopwatch.StartNew();
            string error;
            string os=c.Platform=="auto"?detected:c.Platform;
            if(os==null)
            {
                string name=Read(c,"auto",token,elapsed,out error);
                if(error!=null) return Failure(error);
                os=Identify(name);
                // Never treat a restricted Unix shell or an empty reply as Windows.
                if(os==null && name.Length==0)
                {
                    string version=Read(c,"verify-win",token,elapsed,out error);
                    if(error==null && IsWindowsVersion(version)) os="windows";
                }
                if(os==null) return Failure("Unknown system. Choose the device operating system in Integrations.");
            }
            if(os=="windows" && c.Platform=="auto" && (c.Volume1!="/" || c.Volume2.Length!=0))
                return Failure("Choose Windows and specify a drive letter, or use / for the system drive.");
            string raw=Read(c,os,token,elapsed,out error);
            token.ThrowIfCancellationRequested();
            if(error!=null) return Failure(error);
            var result=DecodeRemote(raw,os,c.Volume1,c.Volume2);
            if(!result.failed) detected=os;
            return result;
        }
        internal Pulse.Snapshot Parse(string raw) { return Decode(raw,"/volume1","/volume2"); }
        Pulse.Snapshot Failure(string message)
        {
            lastDevice=null;
            return new Pulse.Snapshot {failed=true,status="Unreachable",foot="No response from device",detail=message};
        }
        static bool Quantity(string text)
        {
            return Regex.IsMatch(text,@"\A[0-9]{1,16}(?:\.[0-9]{1,3})?[KMGTPEZY]?(?:i?B)?\z");
        }
        static bool Counter(string text,out long value)
        {
            return long.TryParse(text,NumberStyles.None,Inv,out value) && value>=0;
        }
        static string Uptime(double seconds)
        {
            var t=TimeSpan.FromSeconds(seconds);
            return t.Days>0 ? string.Format(Inv,"{0}d {1}h {2}m",t.Days,t.Hours,t.Minutes) :
                string.Format(Inv,"{0}h {1}m",t.Hours,t.Minutes);
        }
        internal Pulse.Snapshot Decode(string raw,string first,string second)
        {
            return Metrics(raw,null,first,second);
        }
        internal Pulse.Snapshot DecodeRemote(string raw,string os,string first,string second)
        {
            if(string.IsNullOrEmpty(raw) || raw.Length>OutputLimit) return Failure("Missing device response.");
            raw=raw.Replace("\r\n","\n").Trim();
            if(!raw.StartsWith("PULSE1 "+os+"\n",StringComparison.Ordinal) ||
                !raw.EndsWith("\nPULSE1 end",StringComparison.Ordinal))
                return Failure("Incomplete response. Check the device operating system.");
            if(os=="windows")
            {
                var match=Regex.Match(raw,@"(?m)^SYSTEM ([a-zA-Z]:)$");
                if(!match.Success) return Failure("Missing system drive.");
                first=first=="/"?match.Groups[1].Value:first;
                second=second=="/"?match.Groups[1].Value:second;
                if(string.Equals(first,second,StringComparison.OrdinalIgnoreCase))
                    return Failure("Select two different drives.");
            }
            return Metrics(raw,os,first,second);
        }
        Pulse.Snapshot Metrics(string raw,string os,string first,string second)
        {
            if (string.IsNullOrWhiteSpace(raw) || raw.Length>OutputLimit) return Failure("No usable response.");
            string device=null,one=null,two=null,uptime=null,load=null;
            string cpu="—",ram="—";
            int gpu=-1,peak=0;
            var volumes=new[]{"—","—","—"};
            bool almostFull=false;
            long rx=0,tx=0;
            double now=0;
            var comparison=os=="windows"?StringComparison.OrdinalIgnoreCase:StringComparison.Ordinal;
            foreach (string row in raw.Split('\n'))
            {
                string line=row.Trim();
                string[] a=line.Split((char[])null,StringSplitOptions.RemoveEmptyEntries);
                if (a.Length==6 && (os==null || a[0]=="VOL") &&
                    (string.Equals(a[5],first,comparison) || string.Equals(a[5],second,comparison)))
                {
                    if (!Regex.IsMatch(a[4],@"\A(?:100|[0-9]{1,2})%\z") ||
                        !Quantity(a[1]) || !Quantity(a[2]) || !Quantity(a[3]))
                        return Failure("Invalid capacity reply.");
                    if(os!=null)
                    {
                        long total,used,available;
                        if(!Counter(a[1],out total) || !Counter(a[2],out used) || !Counter(a[3],out available) ||
                            total==0 || used>total || available>total) return Failure("Invalid disk counters.");
                        a[1]=Size(total); a[2]=Size(used); a[3]=Size(available);
                    }
                    almostFull |= int.Parse(a[4].TrimEnd('%'),Inv)>=95;
                    string summary=a[2]+" / "+a[1]+" used ("+a[4]+"), "+a[3]+" available";
                    if(string.Equals(a[5],first,comparison)) { volumes[0]=a[4]; one=summary; }
                    else { volumes[1]=a[4]; two=summary; }
                }
                else if (os==null && Regex.IsMatch(line,@"\Aup [0-9A-Za-z, ]{1,120}\z")) uptime=line.Substring(3);
                else if (Regex.IsMatch(line,@"\A[0-9]{1,8}\.[0-9]{1,4}( [0-9]{1,8}\.[0-9]{1,4}){2}\z")) load=line;
                else if (a.Length==4 && a[0]=="NET" && Regex.IsMatch(a[1],@"\A[A-Za-z0-9._-]{1,32}\z"))
                {
                    long incoming,outgoing;
                    if(Counter(a[2],out incoming) && Counter(a[3],out outgoing))
                    { device=a[1]; rx=incoming; tx=outgoing; }
                }
                else if (a.Length==2 && a[0]=="TIME" && Regex.IsMatch(a[1],@"\A[0-9]{1,10}(?:\.[0-9]{1,6})?\z"))
                    double.TryParse(a[1],NumberStyles.AllowDecimalPoint,Inv,out now);
                else if (a.Length==2)
                {
                    int number;
                    if(!int.TryParse(a[1],NumberStyles.None,Inv,out number) || number<0) continue;
                    if(a[0]=="TEMP" && number<150000) peak=Math.Max(peak,number);
                    if(number>100) continue;
                    if(a[0]=="CPU") cpu=number.ToString(Inv)+"%";
                    if(a[0]=="RAM") ram=number.ToString(Inv)+"%";
                    if(a[0]=="GPU") gpu=Math.Max(gpu,number);
                }
            }
            if (one==null && two==null && uptime==null && load==null && now==0 && cpu=="—" && ram=="—")
                return Failure("No recognizable metrics. Check the device and volume paths.");
            if(now>0) uptime=Uptime(now);
            if(peak>0) volumes[2]=(peak/1000d).ToString("0",Inv)+" °C";
            string speed=device==null || now==0 ? "Network counters unavailable" : "Measuring transfer rates…";
            double dt=now-lastTime;
            if (device!=null && device==lastDevice && lastTime>0 && dt>=1 && dt<=90 && rx>=lastIn && tx>=lastOut)
                speed="↓  "+Speed((rx-lastIn)/dt)+"       ↑  "+Speed((tx-lastOut)/dt);
            lastDevice=device; lastTime=now; lastIn=rx; lastOut=tx;
            bool partial=one==null || (second.Length>0 && two==null);
            string title=os=="windows"?"Windows":os=="mac"?"macOS":os=="linux"?"Linux":"NAS";
            var detail=new StringBuilder(title+" online"+(partial?" (capacity incomplete)":""));
            if(os!=null)
            {
                detail.Append("\nCPU   ").Append(cpu).Append("       Memory   ").Append(ram);
                if(gpu>=0) detail.Append("\nNVIDIA GPU (peak)   ").Append(gpu.ToString(Inv)).Append("%");
            }
            detail.AppendLine().Append(first).Append("   ").Append(one ?? "unavailable");
            if (second.Length>0) detail.AppendLine().Append(second).Append("   ").Append(two ?? "unavailable");
            if (uptime!=null) detail.AppendLine().Append("Uptime   ").Append(uptime);
            if (load!=null) detail.AppendLine().Append("Load (1/5/15 min)   ").Append(load);
            if (peak>0) detail.Append("\nPeak CPU sensor   ").Append(volumes[2]);
            detail.Append("\n\nDefault interface   ").Append(device ?? "—")
                .AppendLine().Append(speed).Append("\n\nDown is received and up is sent by the device.");
            return new Pulse.Snapshot {status=almostFull?"Storage ≥ 95%":partial?"Online · partial":"Online",
                warn=almostFull || partial,values=os==null?volumes:new[]{cpu,ram,volumes[0]},storageValues=volumes,
                foot=speed,detail=detail.ToString()};
        }
    }

    internal static void Check()
    {
        var c=new Connection("storage.example","reader",2222,"/mnt/archive","");
        if (!c.Valid() || !Arguments(c,"linux").Contains("StrictHostKeyChecking=yes") ||
            !Arguments(c,"linux").EndsWith(" -l reader -- storage.example /bin/sh -s") ||
            !UnixInput(c,"linux").Contains("df -Pk '/mnt/archive' ") || UnixInput(c,"linux").Contains("\r") ||
            new Connection("box","reader",0,"/",null).Valid() || new Connection("box","reader",65536,"/",null).Valid() ||
            new Connection("box","reader",22,"/data","/data").Valid())
            throw new InvalidDataException("NAS settings");
        foreach (var value in new[]{"-F","a b","a\n","a;id","a'","a\"","a$HOME","a|b","a@b","a/../x"})
            if (new Connection(value,c.User,22,"/",null).Valid() || new Connection(c.Host,value,22,"/",null).Valid() ||
                (value!="-F" && new Connection(c.Host,c.User,22,"/mnt/"+value,null).Valid()))
                throw new InvalidDataException("NAS input rejected incorrectly");
        var reader=new Reader();
        var good=reader.Decode("/dev/a 4T 1T 3T 25% /mnt/archive",c.Volume1,c.Volume2);
        var root=reader.Decode("/dev/a 4T 1T 3T 25% /\nTIME 100",c.Volume1,c.Volume2);
        if (good.failed || good.warn || good.values[0]!="25%" || !root.warn || root.values[0]!="—" ||
            !reader.Parse("unrecognized").failed || !reader.Parse(new string('x',OutputLimit+1)).failed)
            throw new InvalidDataException("NAS response validation");
        var sample="/dev/a 4T 1T 3T {0} /volume1\n/dev/b 4T 1T 3T 25% /volume2";
        if(!reader.Parse(string.Format(sample,"95%")).warn || reader.Parse(string.Format(sample,"94%")).warn ||
           !reader.Parse(string.Format(sample,"101%")).failed || !reader.Parse(string.Format(sample,"abc")).failed)
            throw new InvalidDataException("NAS capacity bounds");
        CheckRemote();
        Console.WriteLine("NAS argument, mount and capacity validation passed");
    }

    static void CheckRemote()
    {
        var c=new Connection("host.invalid","reader",22,"/","D:","windows");
        if (!c.Valid() || !Arguments(c,"windows").Contains("-NoProfile -NonInteractive -EncodedCommand ") ||
            Arguments(c,"windows").Length>8100 || !Arguments(c,"auto").EndsWith("-- host.invalid uname -s") ||
            new Connection(c.Host,c.User,22,"C:","c:","windows").Valid() ||
            new Connection(c.Host,c.User,22,"C:;echo","D:","windows").Valid() ||
            new Connection(c.Host,c.User,22,"C:","","linux").Valid() ||
            new Connection(c.Host,c.User,22,"/","","other").Valid())
            throw new InvalidDataException("Remote connection validation");
        if(Reader.Identify("")!=null || Reader.Identify("Linux\n")!="linux" || Reader.Identify("Darwin")!="mac" ||
           Reader.IsWindowsVersion("restricted") || Reader.IsWindowsVersion("Microsoft Windows [Version 10.0.1]\nextra") ||
           !Reader.IsWindowsVersion("\r\nMicrosoft Windows [Version 10.0.19045.1000]\r\n") ||
           !Arguments(c,"verify-win").EndsWith(" cmd.exe /d /c ver") ||
           !UnixInput(new Connection("host.invalid","reader",22,"/","","mac"),"mac").Contains("= Darwin ] || exit 1"))
            throw new InvalidDataException("Remote platform detection");
        var r=new Reader();
        try {
            r.Sample(null,new CancellationToken(true));
            throw new InvalidDataException("Cancelled check not discarded");
        } catch(OperationCanceledException) {}
        string win="PULSE1 windows\r\nSYSTEM C:\r\nCPU 30\r\nRAM 41\r\nVOL 2048 1024 1024 50% C:\r\n"+
            "VOL 2048 1536 512 75% D:\r\nGPU 10\r\nGPU 60\r\nTIME 90000\r\nPULSE1 end\r\n";
        var w=r.DecodeRemote(win,"windows","/","d:");
        if(w.failed || w.warn || w.values[0]!="30%" || w.values[1]!="41%" || w.values[2]!="50%" ||
            w.storageValues[1]!="75%" || !w.detail.Contains("1d 1h") || !w.detail.Contains("60%") ||
            !r.DecodeRemote(win,"mac","/","").failed ||
            !r.DecodeRemote(win.Replace("PULSE1 end",""),"windows","/","").failed ||
            !r.DecodeRemote(win.Replace("2048","-2048"),"windows","/","").failed ||
            !r.DecodeRemote(win.Replace("2048","200"),"windows","/","").failed)
            throw new InvalidDataException("Windows SSH metrics");
        string sample="PULSE1 linux\nCPU 17\nRAM 52\nVOL 4096 2048 2048 50% /\nTEMP 41000\nTEMP 43200\n"+
            "TIME 3600.5\nNET eth0 1000 2000\nPULSE1 end";
        var a=r.DecodeRemote(sample,"linux","/","");
        var other=new Reader();
        var mac=other.DecodeRemote(sample.Replace("linux","mac").Replace("eth0","en0"),"mac","/","");
        var b=r.DecodeRemote(sample.Replace("3600","3610").Replace("1000 2000","11000 22000"),"linux","/","");
        if(a.failed || a.warn || a.storageValues[2]!="43 °C" || a.foot.Contains("KB/s") ||
            !b.foot.Contains("1 KB/s") || !b.foot.Contains("2 KB/s") || mac.failed || !mac.detail.Contains("macOS") ||
            mac.foot.Contains("KB/s") || r.DecodeRemote(sample.Replace("3600","3620"),"linux","/","").foot.Contains("B/s") ||
            r.DecodeRemote(sample,"linux","/","").foot.Contains("B/s") ||
            !r.DecodeRemote(sample,"linux","/archive","").warn)
            throw new InvalidDataException("Remote rates, device isolation, wrap and reboot");
        string malformed="PULSE1 linux\nCPU 101\nRAM NaN\nNET {secret} 1 2\nTEMP 999999\nup leaked\nTIME 11\nPULSE1 end";
        var bad=r.DecodeRemote(malformed,"linux","/","");
        if(bad.detail.Contains("secret") || bad.detail.Contains("leaked") || bad.values[0]!="—" ||
            bad.values[1]!="—" || bad.storageValues[2]!="—" || !r.Parse("/dev/a 4T -1T 3T 25% /volume1").failed)
            throw new InvalidDataException("Malformed remote metrics");
        Console.WriteLine("Remote SSH system, cancellation, isolation, disk and rate checks passed");
    }
}
