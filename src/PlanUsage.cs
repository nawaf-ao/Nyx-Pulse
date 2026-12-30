using System;
using System.Collections.Generic;
using System.IO;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Threading;
using System.Threading.Tasks;
using F = System.Windows.Forms;
using IOPath = System.IO.Path;

partial class Pulse
{
    public sealed class Quota
    {
        public int minutes { get; set; }
        public double used { get; set; }
        public long reset { get; set; }
        public long read;
        public bool held;
        public bool Expired { get { return reset > 0 && reset <= UnixNow(); } }
        public string WindowName
        {
            get { return minutes == 10080 ? "Weekly" : minutes % 60 == 0 ? minutes / 60 + " hours" : minutes + " min"; }
        }
    }
    sealed class Account
    {
        public readonly string key, title;
        // Windows this plan always has. They keep their dial even without a reading.
        public readonly int[] expected;
        public Account(string key, string title, params int[] expected) { this.key = key; this.title = title; this.expected = expected; }
        public Quota[] data = new Quota[0];
        public DateTime last, next, attempted;
        public bool busy, failed;
        public bool Old { get { return failed || (DateTime.UtcNow - last).TotalMinutes > 15; } }
    }
    static long UnixNow() { return DateTimeOffset.UtcNow.ToUnixTimeSeconds(); }
    readonly Account[] providers = { new Account("codex", "ChatGPT"), new Account("claude","Claude",300,10080) };
    IEnumerable<Account> EnabledProviders
    {
        get { return providers.Where(a=>UsageEnabled(a.key)); }
    }
    static readonly string[] gaugeNames = { "Speedometer", "Ring", "Segments" };
    const int UsageWidth = 442, UsageHeight = 286;
    Func<string, Quota[]> readLimits;
    TextBlock refreshLabel;
    bool styleChanged;
    Monitor plan;
    Canvas meterCanvas;
    int dialStyle;
    bool usageDirty = true, meterEnding;
    int paintedTheme = -1;
    long paintedMinute = -1;
    string MeterPath { get { return IOPath.Combine(Home,"usage-layout.txt"); } }

    // A reply without an expected window must not erase a reading that is still valid.
    static Quota[] MergeLimits(Account a, Quota[] fresh)
    {
        foreach (var q in fresh) q.read = UnixNow();
        var kept = a.data.Where(q => !q.Expired && q.reset > 0 && a.expected.Contains(q.minutes) &&
            !fresh.Any(f => f.minutes == q.minutes)).ToArray();
        foreach (var q in kept) q.held = true;
        return fresh.Concat(kept).OrderBy(q => q.minutes).ToArray();
    }
    static bool Cached(Account a, Quota q) { return a.Old || q.held; }
    static string ReadTime(Account a, Quota q)
    {
        return (q.read > 0 ? DateTimeOffset.FromUnixTimeSeconds(q.read).LocalDateTime : a.last.ToLocalTime()).ToString("h:mm tt");
    }

    void ReadUsage(Account a, bool force)
    {
        var now = DateTime.UtcNow;
        if (!test && a.key=="claude" && string.IsNullOrEmpty(approvedClaudeBuild)) return;
        if (hideUsage || !UsageEnabled(a.key) || readLimits == null || a.busy || meterEnding ||
            (now >= a.attempted && (now-a.attempted).TotalSeconds < 30)) return;
        if (!force && now < a.next && now >= a.attempted) return;
        int generation=usageGeneration;
        var reader=readLimits;
        var token=usageReads.Token;
        a.attempted = now;
        a.busy = true;
        usageDirty = true;
        Task.Run(() =>
        {
            bool revoke=false;
            Quota[] fresh = null;
            try { if (!token.IsCancellationRequested) fresh = reader(a.key); }
            catch (UsageApprovalException) { revoke=true; }
            catch (Exception e) { if(!token.IsCancellationRequested) Log.Fail("usage." + a.key, e); }
            if (Dispatcher.HasShutdownStarted) return;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                a.busy = false;
                if (meterEnding) return;
                if(revoke && a.key=="claude") { RevokeClaudeApproval(); return; }
                if (hideUsage || !UsageEnabled(a.key) || generation!=usageGeneration)
                {
                    usageDirty=true;
                    RedrawUsage();
                    return;
                }
                a.failed = fresh == null || fresh.Length == 0;
                if (fresh != null)
                {
                    var missing = fresh.Length == 0 ? "any limits" : string.Join(" or ", a.expected
                        .Where(m => !fresh.Any(q => q.minutes == m)).Select(m => new Quota { minutes = m }.WindowName));
                    if (missing != "") Log.Fail("usage." + a.key, "Reply without " + missing);
                    else Log.Ok("usage." + a.key);
                }
                if (!a.failed)
                {
                    a.data = MergeLimits(a, fresh);
                    RecordLimits(a,fresh);
                    a.last = DateTime.UtcNow;
                }
                bool incomplete = a.failed || a.expected.Any(m => !fresh.Any(q => q.minutes == m));
                a.next = DateTime.UtcNow.AddMinutes(incomplete ? 2 : a.key == "codex" ? 5 : 10);
                foreach (var q in a.data.Where(q => !q.Expired && q.reset > 0))
                {
                    var afterReset = DateTimeOffset.FromUnixTimeSeconds(q.reset).UtcDateTime.AddSeconds(4);
                    if (afterReset < a.next) a.next = afterReset;
                }
                usageDirty = true;
                RedrawUsage();
            }));
        });
    }
    void RefreshUsage()
    {
        UpdateUsage(true);
    }

    void SelectGaugeStyle(int index)
    {
        if (dialStyle == index) return;
        dialStyle = index;
        styleChanged = true;
        usageDirty = true;
        RedrawUsage();
        ScheduleLayoutSave();
    }

    void InitUsage()
    {
        BindLimitReader();
        limitStates.RemoveAll(s=>!UsageEnabled(s.key));
        LoadLimitHistory();
        plan = new Monitor {
            title = "Plan usage", hint = "ChatGPT & Claude", color = 2, interval = 600,
            height = UsageHeight, cadence = "ChatGPT every 5 min    ·    Claude every 10 min",
            icon = "M2 17A10 10 0 1 1 22 17 M12 14L17 8 M4 13h2 M12 4v2 M18 13h2",
            drawHistory = DrawLimitHistory, updateCard = UpdateUsage, drawCard = BindGauges, waitSeconds = UsageWait
        };
        monitors.Add(plan);
        RefreshPlanLabel();
        Closed += (s,e) => { meterEnding=true; usageReads.Cancel(); usageReads.Dispose(); };
    }

    void RefreshPlanLabel()
    {
        var enabled=EnabledProviders.ToArray();
        plan.hint=enabled.Length==0?"Set up in Integrations":string.Join(" & ",enabled.Select(a=>a.title));
        plan.cadence=string.Join("    ·    ",enabled.Select(a=>a.title+(a.key=="codex"?" every 5 min":" every 10 min")));
    }

    partial void ClearLayoutBindings() { meterCanvas=null; refreshLabel=null; }
    void BindGauges(Canvas card)
    {
        meterCanvas = new Canvas { Width = UsageWidth, Height = UsageHeight };
        Add(card,meterCanvas,0,0);
        usageDirty = true;
        if (hideUsage)
        {
            refreshLabel=null;
            MeterText(meterCanvas,"Usage hidden",0,110,UsageWidth,20,ink,true);
            MeterText(meterCanvas,"Resume in Control Center  /  Privacy",0,148,UsageWidth,13,ink);
            return;
        }
        RedrawUsage();
    }

    int UsageWait()
    {
        var now = DateTime.UtcNow;
        return EnabledProviders.Select(a => now < a.attempted ? 0 :
            (int)Math.Ceiling(Math.Max(0, 30 - (now-a.attempted).TotalSeconds))).DefaultIfEmpty(0).Min();
    }
    void UpdateUsage(bool force)
    {
        if (meterEnding || hideUsage) return;
        foreach (var a in EnabledProviders) ReadUsage(a, force);
        RedrawUsage();
    }

    void RedrawUsage()
    {
        int prior=drawingSkin,index=monitors.IndexOf(plan);
        if(index<0) return;
        try {drawingSkin=SkinFor(8+index); RedrawUsageWithSkin();}
        finally {drawingSkin=prior;}
    }
    void RedrawUsageWithSkin()
    {
        if (meterEnding || hideUsage) return;
        if (refreshLabel != null && !EnabledProviders.Any(a => a.busy))
        {
            int wait = UsageWait();
            refreshLabel.Text = wait > 0 ? "Wait " + wait + "s" : "↻  Refresh";
        }
        long minute=UnixNow()/60;
        if (!usageDirty && minute==paintedMinute && theme==paintedTheme) return;
        usageDirty=false;
        paintedMinute=minute;
        paintedTheme=theme;
        if (meterCanvas != null && MonitorEnabled(monitors.IndexOf(plan)))
            RenderMeters(meterCanvas,dialStyle,true);
        var enabled=EnabledProviders.ToArray();
        plan.busy = enabled.Any(a => a.busy);
        plan.updated = enabled.Select(a=>a.last).DefaultIfEmpty(DateTime.MinValue).Max();
        if (plan.updated == DateTime.MinValue) plan.updated = DateTime.UtcNow;
        if (enabled.Length==0)
        {
            plan.data=new Snapshot {status="Not connected", detail="Connect a usage provider in Integrations."};
            return;
        }
        var lines = new List<string>();
        foreach (var a in enabled)
        {
            lines.Add(a.key=="codex"?"ChatGPT / Codex":"Claude");
            var valid = a.data.Where(q => !q.Expired).ToArray();
            if (valid.Length==0) lines.Add(a.busy?"Checking…":"No current reading");
            else foreach (int m in a.expected.Where(m => !valid.Any(q => q.minutes == m)))
                lines.Add(new Quota { minutes = m }.WindowName+"   ·   "+(a.busy?"Checking…":"No current reading"));
            foreach(var q in valid)
            {
                lines.Add(q.WindowName+"   ·   "+q.used.ToString("0.#")+"% used   ·   "+(100-q.used).ToString("0.#")+"% left"+(q.held?"   ·   cached "+ReadTime(a,q):""));
                if(q.reset>0) lines.Add("Resets "+DateTimeOffset.FromUnixTimeSeconds(q.reset).LocalDateTime.ToString("ddd, MMM d  ·  h:mm tt"));
            }
            if(a.last!=DateTime.MinValue) lines.Add((a.Old?"Cached":"Last read")+"  "+a.last.ToLocalTime().ToString("h:mm tt"));
            lines.Add("");
        }
        plan.data = new Snapshot { status = plan.busy ? "Updating" : "Plan limits", detail = string.Join("\n",lines) +
            "\nManual refresh is limited to once every 30 seconds." };
        if (plan.history != null) DrawLimitHistory(plan.history);
        if(plan.window != null) RenderDetails(plan);
    }
}

partial class Pulse
{
    bool hideUsage;
    int usageGeneration;
    CheckBox centerUsagePause;
    CancellationTokenSource usageReads=new CancellationTokenSource();
    void BindLimitReader()
    {
        if (test) return; // Offline checks supply only simulated readers.
        var token=usageReads.Token;
        var approved=approvedClaudeBuild;
        readLimits=key=>FetchLimits(key,token,approved);
    }
    partial void CheckMonitorAccess(int index,ref bool blocked)
    {
        if (index==monitors.IndexOf(plan) && (hideUsage || !EnabledProviders.Any())) blocked=true;
    }
    void StopUsageReads()
    {
        usageGeneration++;
        usageReads.Cancel();
        usageReads.Dispose();
        usageReads=new CancellationTokenSource();
        BindLimitReader();
        if (plan.window!=null) plan.window.Close();
        plan.data=null;
        plan.busy=false;
        usageDirty=styleChanged=true;
    }
    // Suspend polling without destroying saved history. Only a fresh explicit
    // Test and Save can bind this client again.
    void RevokeClaudeApproval()
    {
        if(!claudeOn || approvedClaudeBuild==null) return;
        approvedClaudeBuild=null;
        StopUsageReads();
        var account=providers.Single(p=>p.key=="claude");
        account.data=new Quota[0];
        account.failed=true;
        if(!test) try { PersistPersonal(); }
        catch(Exception e) { Log.Fail("usage.suspend",e); }
        RedrawUsage();
    }
    void UsageConsentChanged()
    {
        StopUsageReads();
        foreach (var a in providers.Where(p=>!UsageEnabled(p.key)))
        {
            a.data=new Quota[0];
            a.last=a.next=a.attempted=DateTime.MinValue;
            a.failed=false;
        }
        limitStates.RemoveAll(s=>!UsageEnabled(s.key));
        ForgetDisabledHistory();
        RefreshPlanLabel();
        RedrawUsage();
    }
    void SetUsagePrivacy(bool hide)
    {
        if (hideUsage==hide) return;
        hideUsage=hide;
        StopUsageReads();
    }
    partial void AddLocalPrivacy(StackPanel panel,List<Action> save)
    {
        CenterGroup(panel,"Plan usage");
        var hidden=CenterToggle(panel,"Hide plan usage and pause its updates",hideUsage);
        centerUsagePause=hidden;
        CenterNote(panel,"Hides plan gauges and details and pauses limit alerts. Saved history and past notifications are retained.");
        save.Add(()=>SetUsagePrivacy(hidden.IsChecked==true));
    }
    partial void AddLocalAlerts(StackPanel panel,List<Action> save)
    {
        CenterGroup(panel,"Plan usage");
        int priorMode=limitMode;
        var mode=CenterChoice(panel,"Plan limit alerts",new[]{"Off","80%, 95% and 100%","95% and 100%"},limitMode);
        CenterNote(panel,"Alerts may refresh limits with the board hidden. Privacy pause takes priority.");
        save.Add(()=>{
            if(mode.SelectedIndex>=0 && mode.SelectedIndex!=priorMode && mode.SelectedIndex!=limitMode)
            {
                limitMode=mode.SelectedIndex;
                MarkLimitMode();
                styleChanged=true;
            }
        });
    }
}
