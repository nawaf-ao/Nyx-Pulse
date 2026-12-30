using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Globalization;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using IOPath = System.IO.Path;

partial class Pulse
{
    // Both clients use the signed-in CLI. Never persist their output or log response text.
    const int ReplyLimit = 262144;
    static readonly CultureInfo UsageCulture = CultureInfo.InvariantCulture;

    sealed class CodexWindow
    {
        public int? windowDurationMins { get; set; }
        public double? usedPercent { get; set; }
        public long? resetsAt { get; set; }
    }
    sealed class CodexLimits
    {
        public CodexWindow primary { get; set; }
        public CodexWindow secondary { get; set; }
    }
    sealed class CodexResult
    {
        public Dictionary<string,CodexLimits> rateLimitsByLimitId { get; set; }
        public CodexLimits rateLimits { get; set; }
    }
    sealed class ClaudeResult
    {
        public bool? is_error { get; set; }
        public object num_turns { get; set; }
        public string result { get; set; }
    }
    static JavaScriptSerializer ReaderJson()
    {
        return new JavaScriptSerializer { MaxJsonLength=ReplyLimit, RecursionLimit=32 };
    }
    static Quota[] CodexWindows(CodexResult reply)
    {
        if (reply == null) throw new InvalidDataException();
        CodexLimits limits;
        if (reply.rateLimitsByLimitId == null || !reply.rateLimitsByLimitId.TryGetValue("codex",out limits) || limits == null)
            limits=reply.rateLimits;
        if (limits == null) return new Quota[0];
        var result=new List<Quota>();
        foreach (var item in new[] { limits.primary, limits.secondary })
        {
            if (item == null || !item.windowDurationMins.HasValue || !item.usedPercent.HasValue) continue;
            result.Add(new Quota { minutes=item.windowDurationMins.Value, used=item.usedPercent.Value,
                                   reset=item.resetsAt.GetValueOrDefault() });
        }
        return result.ToArray();
    }

    static long ResetAt(string label, int minutes, DateTime now)
    {
        var text=Regex.Replace(label.Split('(','·')[0].Replace(',',' ').Trim(),@"\s+"," ");
        text=Regex.Replace(text,@"\s+at\s+"," ",RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (text.Length>48) return 0;
        foreach (string prefix in new[] { "MMM d yyyy ", "MMM d ", "" })
        {
            foreach (string format in new[] { "h:mmtt","htt","H:mm" })
            {
                DateTime parsed;
                if (!DateTime.TryParseExact(text,prefix+format,UsageCulture,DateTimeStyles.AllowWhiteSpaces,out parsed)) continue;
                try
                {
                    if (prefix=="")
                    {
                        parsed=now.Date.Add(parsed.TimeOfDay);
                        if (parsed<=now) parsed=parsed.AddDays(1);
                    }
                    else if (!prefix.Contains("yyyy"))
                    {
                        parsed=new DateTime(now.Year,parsed.Month,parsed.Day).Add(parsed.TimeOfDay);
                        if (parsed<now.AddDays(-180)) parsed=parsed.AddYears(1);
                    }
                    if (parsed>now && (parsed-now).TotalMinutes<=minutes+2)
                        return new DateTimeOffset(DateTime.SpecifyKind(parsed,DateTimeKind.Local)).ToUnixTimeSeconds();
                }
                catch (ArgumentOutOfRangeException) { }
            }
        }
        return 0;
    }
    static Quota[] ClaudeWindows(string text, DateTime now)
    {
        if (string.IsNullOrEmpty(text)) throw new InvalidDataException();
        string normalized=text.ToLowerInvariant().Replace('’','\'');
        if (normalized.Contains("couldn't refresh") || normalized.Contains("showing last-known usage") ||
            normalized.Contains("partial usage data")) throw new InvalidDataException();
        var result=new List<Quota>();
        foreach (string line in normalized.Split('\n'))
        {
            int colon=line.IndexOf(':');
            if (colon<0) continue;
            string title=Regex.Replace(line.Substring(0,colon).Trim(),@"\s+"," ");
            int minutes=title=="current session"?300:title=="current week" || title=="current week (all models)"?10080:0;
            if (minutes==0 || result.Any(q=>q.minutes==minutes)) continue;
            var body=line.Substring(colon+1);
            var match=Regex.Match(body,@"(?<![\d.\-])(\d{1,3}(?:\.\d+)?)\s*%\s*used\b");
            double used;
            if (!match.Success || !double.TryParse(match.Groups[1].Value,NumberStyles.AllowDecimalPoint,UsageCulture,out used) ||
                used<0 || used>100) throw new InvalidDataException();
            var until=Regex.Match(body,@"\bresets\s+(.+)");
            result.Add(new Quota { minutes=minutes, used=used, reset=until.Success?ResetAt(until.Groups[1].Value,minutes,now):0 });
        }
        return result.OrderBy(q=>q.minutes).ToArray();
    }

    // Never use PATH, a shell shim, the download directory or a path from a
    // layout. Only native executables in known local installation locations.
    static string InstalledClient(Environment.SpecialFolder folder,string relative)
    {
        string root=Environment.GetFolderPath(folder);
        if (string.IsNullOrEmpty(root) || !Regex.IsMatch(root,@"^[a-zA-Z]:\\") ||
            new DriveInfo(IOPath.GetPathRoot(root)).DriveType!=DriveType.Fixed) return null;
        var path=IOPath.Combine(root,relative);
        if (!File.Exists(path)) return null;
        for (string item=path;item!=null && item.Length>3;item=IOPath.GetDirectoryName(item))
            if ((File.GetAttributes(item)&FileAttributes.ReparsePoint)!=0) return null;
        return path;
    }
    static string CodexClient()
    {
        foreach (string sub in new[] { @"codex\node_modules\@openai\codex-win32-x64","codex-win32-x64","codex" })
        foreach (string bin in new[] { "bin","codex" })
        {
            var path=InstalledClient(Environment.SpecialFolder.ApplicationData,
                IOPath.Combine(@"npm\node_modules\@openai",sub,@"vendor\x86_64-pc-windows-msvc",bin,"codex.exe"));
            if (path!=null) return path;
        }
        throw new FileNotFoundException();
    }
    static string ClaudeClient()
    {
        var path=InstalledClient(Environment.SpecialFolder.UserProfile,@".local\bin\claude.exe") ??
            InstalledClient(Environment.SpecialFolder.ApplicationData,@"npm\node_modules\@anthropic-ai\claude-code\claude.exe");
        if (path==null) throw new FileNotFoundException();
        return path;
    }
    // Bound reads before allocation. A broken client can emit an unending
    // line, hold its pipe open or leave a descendant attached to the pipe.
    sealed class UsagePipe
    {
        readonly StreamReader stream;
        readonly char[] chars=new char[4096];
        int at,length,total;
        public UsagePipe(StreamReader stream) { this.stream=stream; }
        public string Read(int timeout,bool line)
        {
            var timer=Stopwatch.StartNew();
            var text=new StringBuilder();
            for (;;)
            {
                if (at==length)
                {
                    int left=timeout-(int)timer.ElapsedMilliseconds;
                    if (left<=0) throw new TimeoutException();
                    var read=stream.ReadAsync(chars,0,chars.Length);
                    if (!read.Wait(left)) throw new TimeoutException();
                    length=read.Result;
                    at=0;
                    if (length==0)
                    {
                        if (line && text.Length==0) throw new InvalidDataException();
                        return text.ToString();
                    }
                    total+=length;
                    if (total>ReplyLimit) throw new InvalidDataException();
                }
                int end=line?Array.IndexOf(chars,'\n',at,length-at):-1;
                int count=(end<0?length:end)-at;
                text.Append(chars,at,count);
                at+=count;
                if (end>=0) { at++; return text.ToString(); }
            }
        }
    }
    static void WriteRpc(Process client,string line)
    {
        byte[] bytes=Encoding.UTF8.GetBytes(line+"\n");
        var pipe=client.StandardInput.BaseStream;
        pipe.Write(bytes,0,bytes.Length);
        pipe.Flush();
    }
    static object ReadRpc(UsagePipe pipe, int id)
    {
        var timer=Stopwatch.StartNew();
        for (int n=0;n<64;n++)
        {
            var line=pipe.Read(9000-(int)timer.ElapsedMilliseconds,true);
            var message=ReaderJson().Deserialize<Dictionary<string,object>>(line);
            object key, result;
            if (message==null || !message.TryGetValue("id",out key) || !object.Equals(key,id)) continue;
            if (message.ContainsKey("error") || !message.TryGetValue("result",out result)) throw new InvalidDataException();
            return result;
        }
        throw new InvalidDataException();
    }
    static Quota[] QueryCodex(Process client)
    {
        var pipe=new UsagePipe(client.StandardOutput);
        WriteRpc(client,@"{""id"":1,""method"":""initialize"",""params"":{""clientInfo"":{""name"":""nyx_pulse"",""version"":""1.0""}}}");
        ReadRpc(pipe,1);
        WriteRpc(client,@"{""method"":""initialized"",""params"":{}}");
        WriteRpc(client,@"{""id"":2,""method"":""account/rateLimits/read"",""params"":{}}");
        return CodexWindows(ReaderJson().ConvertToType<CodexResult>(ReadRpc(pipe,2)));
    }
    sealed class UsageApprovalException : Exception {}
    static string UsageSuspension { get { return IOPath.Combine(Home,"usage.suspended"); } }
    // Write a denial from the worker before posting to WPF. Shutdown may
    // discard the callback, so the next process must also respect this marker.
    static void SuspendUsageOnDisk()
    {
        try { File.WriteAllText(UsageSuspension,"1"); }
        catch(Exception e) { Log.Fail("usage.suspend",e); }
    }
    static string ClaudeBuild()
    {
        try {
            var file=new FileInfo(ClaudeClient());
            var version=FileVersionInfo.GetVersionInfo(file.FullName);
            if(string.IsNullOrWhiteSpace(version.FileVersion) || version.ProductName!="Claude Code") return null;
            // Native executable metadata, never a PATH lookup or a shell launcher.
            return version.FileVersion+"|"+file.Length+"|"+file.LastWriteTimeUtc.Ticks;
        } catch(Exception) { return null; }
    }
    static Quota[] ParseClaudeReply(string text)
    {
        var reply=ReaderJson().Deserialize<ClaudeResult>(text);
        if (reply==null || !(reply.num_turns is int) || (int)reply.num_turns!=0) throw new UsageApprovalException();
        if (reply.is_error==true) throw new InvalidDataException();
        return ClaudeWindows(reply.result,DateTime.Now);
    }
    static Quota[] QueryClaude(Process client)
    {
        client.StandardInput.Close();
        var text=new UsagePipe(client.StandardOutput).Read(22000,false);
        if (!client.WaitForExit(1000)) throw new TimeoutException();
        if (client.ExitCode!=0) throw new InvalidDataException();
        try { return ParseClaudeReply(text); }
        catch(UsageApprovalException) { SuspendUsageOnDisk(); throw; }
    }
    static bool ProbeUsage(string key,string build)
    {
        try { return FetchLimits(key,CancellationToken.None,build).Length!=0; }
        catch (UsageApprovalException) { throw; }
        catch (Exception) { return false; }
    }
    static void CheckUsagePipe()
    {
        var batch="{\"id\":1,\"result\":{}}\n{\"id\":2,\"result\":{\"rateLimits\":{\"primary\":{\"windowDurationMins\":300,\"usedPercent\":42}}}}\n";
        using (var input=new StreamReader(new MemoryStream(Encoding.UTF8.GetBytes(batch))))
        {
            var pipe=new UsagePipe(input);
            ReadRpc(pipe,1);
            var windows=CodexWindows(ReaderJson().ConvertToType<CodexResult>(ReadRpc(pipe,2)));
            if (windows.Length!=1 || windows[0].used!=42 || windows[0].minutes!=300)
                throw new InvalidDataException("Coalesced usage responses");
        }
        foreach (bool line in new[]{true,false})
        using (var input=new StreamReader(new MemoryStream(new byte[ReplyLimit+1])))
        {
            bool rejected=false;
            try { new UsagePipe(input).Read(10000,line); }
            catch (InvalidDataException) { rejected=true; }
            if (!rejected) throw new InvalidDataException("Usage response bound");
        }
        foreach(var text in new[]{@"{""num_turns"":""0"",""result"":""Current session: 42% used""}",@"{""result"":""Current session: 42% used""}",@"{""num_turns"":1,""result"":""Current session: 42% used""}"})
        {
            bool rejected=false;
            try { ParseClaudeReply(text); } catch(UsageApprovalException) { rejected=true; }
            if(!rejected) throw new InvalidDataException("Unexpected usage reply accepted");
        }
        if(ParseClaudeReply(@"{""num_turns"":0,""result"":""Current session: 42% used""}").Length!=1)
            throw new InvalidDataException("Valid usage reply rejected");
        Console.WriteLine("Usage reply framing, zero-turn gating and size bounds passed");
    }
    static Quota[] FetchLimits(string key,CancellationToken token=default(CancellationToken),string approvedBuild=null)
    {
        bool codex=key=="codex";
        if (!codex && key!="claude") throw new ArgumentException("Unknown provider");
        token.ThrowIfCancellationRequested();
        using (var identity=System.Security.Principal.WindowsIdentity.GetCurrent())
            if (new System.Security.Principal.WindowsPrincipal(identity).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator))
                throw new UnauthorizedAccessException();
        if(!codex && (string.IsNullOrEmpty(approvedBuild) || approvedBuild!=ClaudeBuild()))
            throw new UsageApprovalException();
        var start=new ProcessStartInfo {
            FileName=codex?CodexClient():ClaudeClient(),
            Arguments=codex?"app-server --stdio":@"--safe-mode --strict-mcp-config --tools """" --no-session-persistence --output-format json -p /usage",
            WorkingDirectory=Environment.SystemDirectory,
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,
            RedirectStandardOutput=true,StandardOutputEncoding=Encoding.UTF8,RedirectStandardError=true
        };
        // A local usage check must not become a paid API request via a key
        // inherited from an unrelated development shell.
        foreach (var name in new[]{"OPENAI_API_KEY","CODEX_API_KEY","ANTHROPIC_API_KEY","ANTHROPIC_AUTH_TOKEN"})
            start.EnvironmentVariables.Remove(name);
        token.ThrowIfCancellationRequested();
        using (var client=Process.Start(start))
        using (token.Register(()=>{
            try { if (!client.HasExited) client.Kill(); } catch (Exception) { }
        }))
        {
            try
            {
                client.StandardError.BaseStream.CopyToAsync(Stream.Null);
                var windows=codex?QueryCodex(client):QueryClaude(client);
                return windows.Where(q=>q.minutes>0 && q.minutes<1000000 && q.used>=0 && q.used<=100 &&
                    q.reset>=0 && q.reset<253402300799L && !q.Expired).OrderBy(q=>q.minutes).Take(2).ToArray();
            }
            finally
            {
                if (codex)
                    try { client.StandardInput.Close(); } catch (IOException) { }
                if (!client.WaitForExit(1500))
                    try { client.Kill(); client.WaitForExit(1000); } catch (InvalidOperationException) { }
            }
        }
    }
}
