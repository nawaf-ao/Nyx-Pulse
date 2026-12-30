using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using F = System.Windows.Forms;

partial class Pulse
{
    // Slots 8–11 are reserved for monitors in existing profiles.
    const int ClockId = 12, ClockMask = 64, SlotCount = QualityId + DeviceCount;
    static int MonitorIndex(int id) { return id>=14?id-10:id-8; }
    static int MonitorId(int index) { return index>=4?index+10:index+8; }
    int monitorMask;
    readonly List<Monitor> monitors = new List<Monitor>();

    [System.Runtime.Serialization.DataContract]
    internal sealed class Snapshot
    {
        public string[] storageValues;
        [System.Runtime.Serialization.DataMember(IsRequired=true)] public string status = "Waiting", detail = "", foot = "";
        [System.Runtime.Serialization.DataMember(IsRequired=true)] public string[] values = { "—", "—", "—" };
        [System.Runtime.Serialization.DataMember(IsRequired=true)] public bool warn, failed;
        [System.Runtime.Serialization.DataMember(IsRequired=true)] public Dictionary<int,int> driveTemps;
        [System.Runtime.Serialization.DataMember(IsRequired=true)] public HashSet<int> unhealthy;
    }
    sealed class Monitor
    {
        public string title, hint, icon;
        public int remote=-1;
        public F.ToolStripItem link;
        public string LogKey { get { return "card."+(remote<0?title:"remote"+(remote+1)); } }
        public double height = 164;
        public Action<Canvas> drawCard = null;
        public Action<Canvas> drawHistory = null;
        public Canvas history;
        public Action<bool> updateCard = null;
        public string cadence = null;
        public Func<int> waitSeconds = null;
        public string[] labels;
        public int color, interval, sampledInterval;
        public Func<Snapshot> read;
        public Action<Snapshot> finish;
        public Func<string> extra;
        public Snapshot data;
        public bool busy;
        public volatile int generation;
        public ReadSlot deadline;
        public readonly RetrySchedule retries = new RetrySchedule();
        public DateTime next, updated;
        public Window window;
        public TextBlock text;
        public Button refresh;
    }

    partial void ConfigureLocalMonitors();
    partial void ModelSummary(Snapshot snapshot, Dictionary<string, double> rates);
    void ConfigureMonitors()
    {
        monitors.Add(new Monitor {
            title = "Disk health", hint = "Health, wear & space", color = 2, interval = 120,
            icon = "M3 13h4l3-8 4 14 3-8 2 2h3 M4 5v-2h16v2 M4 18v3h16v-3",
            labels = new[] { "Physical disks", "Highest temp", "Highest wear" },
            read = ProbeDisks, extra = CapacityDetails, finish = AssessDisks
        });
        monitors.Add(new Monitor {
            title = "GPU compute", hint = "Apps, VRAM & power", color = 1, interval = 8,
            icon = "M3 12h5l4-9 4 9h5l-9 9z M8 12l4 9 4-9 M3 12l9-9 9 9",
            labels = new[] { "Compute apps", "GPU memory", "Board power" },
            read = ComputeSnapshot, finish = DeviceSummary, deadline = new ReadSlot(14 * Stopwatch.Frequency)
        });
        ConfigureLocalMonitors();
    }
    void MonitorMenu()
    {
        var group = new F.ToolStripMenuItem("Live monitors");
        foreach (var item in monitors)
        {
            var m = item;
            m.link=group.DropDownItems.Add(m.title.Replace("&","&&") + "…", null, (sender, args) => OpenMonitor(monitors.IndexOf(m)));
            m.link.Available=DeviceConfigured(monitors.IndexOf(m));
        }
        group.DropDownItems.Add("Choose cards…", null, (sender, args) => Gallery());
        menu.Items.Insert(2, group);
    }
    int ReadMonitorMask(string[] z)
    {
        int n;
        return (z.Length == 25 || z.Length == 26 || z.Length == 27 || z.Length == 29) && int.TryParse(z[z.Length-1], out n) && n >= 0 && n <= 15
            ? n & ((1 << monitors.Count) - 1) : 0;
    }
    bool MonitorEnabled(int i) { return (monitorMask & (1 << i)) != 0; }
    string CardTitle(int id) { return id == QualityId ? "Internet quality" : id == ClockId ? "Clock" : id >= 8 ? monitors[MonitorIndex(id)].title : id == 6 ? "Sensors" : name[id]; }

    // Only one current worker per provider. A blocked compute reader has one bounded retry.
    static int MonitorDelay(Monitor m, int interval, bool failed)
    {
        if (!failed)
        {
            m.retries.Reset();
            return interval;
        }
        // Keep long-running safety checks on their normal cadence. For
        // short-interval providers leave room for the next outage check.
        return interval >= 60 ? interval : m.retries.Next(60, 150);
    }
    static void ExpireMonitor(Monitor m, long now)
    {
        if (m.deadline == null || !m.deadline.Expire(now)) return;
        m.busy = false;
        m.updated = DateTime.UtcNow;
        m.next = m.updated.AddSeconds(m.retries.Next(m.interval,Math.Max(60,m.interval)));
        if (m.title != null) Log.Fail(m.LogKey, "Reading timed out");
        m.data = new Snapshot { failed = true, status = "Timed out", foot = "Waiting for a fresh reading." };
    }
    // Disk alerts can request samples while the card is hidden.
    void PollMonitors()
    {
        if (test)
            return;
        for (int n = 0; n < monitors.Count; n++)
        {
            var m = monitors[n];
            ExpireMonitor(m,SensorNow);
            if (m.window == null && !(n==0 && diskAlerts) && (quiet || InFocus || !desktop || !MonitorEnabled(n)))
                continue;
            if (m.updateCard != null)
                m.updateCard(false);
            else if (DateTime.UtcNow >= m.next || m.updated > DateTime.UtcNow)
                StartReading(m);
            if (m.window != null)
                RenderDetails(m);
        }
    }
    static bool ReadingStale(DateTime updated,DateTime now,int interval,int sampledInterval)
    {
        return now<updated || (now-updated).TotalSeconds>Math.Max(interval,sampledInterval)+15d;
    }
    static bool Stale(Monitor m)
    {
        // Keep an explicit error visible until a successful retry supplies new data.
        return m.data != null && !m.data.failed && ReadingStale(m.updated,DateTime.UtcNow,m.interval,m.sampledInterval);
    }
    static void CheckMonitorRetry()
    {
        var m = new Monitor { interval = 30, data = new Snapshot { failed = true }, updated = DateTime.UtcNow.AddSeconds(-55) };
        if (Stale(m)) throw new InvalidOperationException("Lost failure during retry delay");
        m.data.failed = false;
        if (!Stale(m)) throw new InvalidOperationException("Missed stale reading");
        if (MonitorDelay(m,30,true) != 60 || MonitorDelay(m,30,true) < 110 ||
            MonitorDelay(m,30,true) > 150 || MonitorDelay(m,30,false) != 30 ||
            MonitorDelay(m,30,true) != 60 || MonitorDelay(m,120,true) != 120)
            throw new InvalidOperationException("Monitor backoff and recovery");
        Console.WriteLine("Failed readings stay visible during retry, old successes become stale");
    }
    static bool AcceptReading(Monitor m,int generation,long token,Snapshot result,long now)
    {
        if(generation==m.generation && result!=null) return true;
        if(m.deadline!=null) m.deadline.Finish(token,now);
        m.busy=m.deadline!=null && m.deadline.Busy;
        return false;
    }
    void StartReading(Monitor m)
    {
        if (m.busy || test || Dispatcher.HasShutdownStarted ||
            (m.remote>=0 && (!devices[m.remote].Enabled || !RemoteReady(powerChangedAt,SensorNow,m.remote,powerSuspended))))
            return;
        if (m.updateCard != null)
        {
            m.updateCard(true);
            return;
        }
        long token = m.deadline == null ? 1 : m.deadline.Begin(SensorNow);
        if (token == 0) return;
        m.busy = true;
        int generation=m.generation;
        var read=m.read;
        Task.Run(() =>
        {
            Snapshot result;
            string error = null;
            try
            {
                result = read();
                if (result.failed) error = "Reading unavailable";
            }
            catch (OperationCanceledException)
            {
                // Cancellation only occurs on shutdown or when a generation has been invalidated.
                result = null;
            }
            catch (Exception e)
            {
                error = m.remote>=0 ? "Reading unavailable" : Log.Describe(e);
                result = new Snapshot { failed = true, status = "Unavailable", foot = "Could not read this source." };
            }
            if (Dispatcher.HasShutdownStarted) return;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if(Dispatcher.HasShutdownStarted) return;
                if(!AcceptReading(m,generation,token,result,SensorNow)) return;
                long now = SensorNow;
                ExpireMonitor(m,now);
                if (m.deadline != null && !m.deadline.Finish(token,now)) return;
                if (error != null) Log.Fail(m.LogKey, error);
                else Log.Ok(m.LogKey);
                m.busy = false;
                m.updated = DateTime.UtcNow;
                int interval = powerSaver && m.deadline != null ? 3 * m.interval : m.interval;
                m.sampledInterval = interval;
                m.next = m.updated.AddSeconds(MonitorDelay(m,interval,result.failed));
                if (m.finish != null)
                    m.finish(result);
                m.data = result;
                if (m.window != null)
                    RenderDetails(m);
            }));
        });
    }
    void DrawMonitor(Canvas c, int index)
    {
        var m = monitors[index];
        if (m.drawCard != null)
        {
            m.drawCard(c);
            return;
        }
        var accent = Accent(MonitorId(index));
        var flag = CardStatus(c, 219, 20, 202);
        var vals = new TextBlock[3];
        for (int j = 0; j < 3; j++)
        {
            double x = 20 + 138 * j;
            if (j > 0)
                Add(c, new Border { Background = ink, Opacity = .14, Width = 1, Height = 48 }, x - 13, 55);
            var label = Txt(c, m.labels[j], x, 51, 12);
            if (Onyx) label.Foreground = OnyxMuted;
            else label.Opacity = .78;
            vals[j] = Txt(c, "—", x - 1, 71, 24, true);
            vals[j].Width = 124;
            vals[j].TextTrimming = TextTrimming.CharacterEllipsis;
        }
        Add(c, new Border { Background = ink, Opacity = .12, Width = 402, Height = 1 }, 20, 116);
        var footer = Txt(c, "", 20, 128, 12);
        if (Onyx) footer.Foreground = OnyxMuted;
        footer.Width = 381;
        footer.TextTrimming = TextTrimming.CharacterEllipsis;
        Txt(c, "›", 410, 122, 20, true).Foreground = accent;
        Action draw = () =>
        {
            if(m.remote>=0 && !devices[m.remote].Enabled && m.data==null)
            {
                flag(devices[m.remote].Host==""?"Not set up":"Paused",accent);
                footer.Text="Open Integrations to connect this device";
                c.ToolTip="Click to set up this device";
                return;
            }
            var d = m.data;
            bool stale = Stale(m);
            bool warning = stale || (d != null && (d.warn || d.failed));
            var color = Onyx ? (d != null && d.failed ? OnyxRed : OnyxWarn) : B(theme == 1 ? "#A34300" : "#FFD292");
            flag(stale ? "Stale" : d == null ? "Checking…" : d.status, warning ? color : accent);
            for (int j = 0; j < vals.Length; j++)
            {
                var v = d == null || stale ? "—" : d.values[j];
                vals[j].Text = v;
                vals[j].FontSize = v.Length > 9 ? 16 : v.Length > 6 ? 20 : 24;
            }
            footer.Text = stale ? "Waiting for a fresh reading" : d == null ? "Collecting the first sample…" :
                index == 0 && !d.failed && !d.warn && capacityHint != "" ? capacityHint : d.foot;
            if (d != null && d.failed && !m.busy && m.next > DateTime.UtcNow)
                footer.Text = "Retry in " + Math.Ceiling((m.next - DateTime.UtcNow).TotalSeconds) + "s   ·   " + d.foot;
            c.ToolTip = footer.Text + (d == null ? "" : "\nLast check  " + m.updated.ToLocalTime().ToString("HH:mm:ss")) +
                        "\nClick for details";
        };
        updates.Add(draw);
        draw();
    }
    void RenderDetails(Monitor m)
    {
        var d = m.data;
        int wait = m.waitSeconds == null ? 0 : m.waitSeconds();
        if(m.remote>=0 && !RemoteReady(powerChangedAt,SensorNow,m.remote,powerSuspended))
        {
            m.refresh.IsEnabled=false;
            m.refresh.Content="Waiting…";
            m.text.Text="Waiting for the network after sleep…";
            return;
        }
        m.refresh.IsEnabled = !m.busy && wait == 0;
        m.refresh.Content = m.busy ? "Checking…" : wait > 0 ? "Wait " + wait + "s" : "Refresh";
        m.text.Text = d == null ? "Collecting readings…" :
            (Stale(m) ? "Stale reading" : d.status) + "    ·    " + m.updated.ToLocalTime().ToString("HH:mm:ss") +
            "\n\n" + d.detail + (m.extra == null ? "" : "\n\n" + m.extra());
    }
    partial void CheckMonitorAccess(int index,ref bool blocked);
    void OpenMonitor(int index)
    {
        int slot=RemoteSlot(index);
        if(!test && ((slot>=0 && !devices[slot].Enabled) || (index==3 && !codexOn && !claudeOn)))
        {
            if(slot>=0) { remoteSelection=slot; if(selectRemote!=null) selectRemote(slot); }
            OpenCenter(5);
            return;
        }
        bool blocked=false;
        CheckMonitorAccess(index,ref blocked);
        if (blocked) return;
        var m = monitors[index];
        if (m.window != null) { m.window.Activate(); return; }
        var c = new Canvas();
        var w = Panel(570, Math.Min(627, PointerScreen().height - 30), c);
        m.window = w;
        w.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Txt(c, m.title, 22, 17, 22, true);
        Add(c, Btn("Close", w.Close), 475, 14);
        m.text = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 14, LineHeight = 23, Foreground = ink };
        var content = new StackPanel();
        if (m.drawHistory != null)
        {
            m.history = new Canvas { Width=493, HorizontalAlignment=HorizontalAlignment.Left };
            content.Children.Add(m.history);
            m.drawHistory(m.history);
        }
        content.Children.Add(m.text);
        Add(c, new ScrollViewer { Content = content, Width = 519, Height = w.Height - 140,
                                  VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, 22, 66);
        m.refresh = Btn("Refresh", () => { StartReading(m); RenderDetails(m); });
        Add(c, m.refresh, 19, w.Height - 59);
        Txt(c, m.cadence ?? ("Updates every " + m.interval + " seconds while visible"), 142, w.Height - 48, 12).Opacity = .8;
        w.Closed += (s, e) => { m.history = null; m.window = null; m.text = null; m.refresh = null; };
        if (m.updateCard != null)
            m.updateCard(false);
        else if (m.data == null || DateTime.UtcNow >= m.next)
            StartReading(m);
        RenderDetails(m);
        w.Show();
    }

    Snapshot ComputeSnapshot()
    {
        var d = new Snapshot();
        var apps = new List<string>();
        Dictionary<string, double> rates = null;
        try
        {
            rates = EngineRates();
            var engines = rates.Where(p => p.Value > 0 && p.Key.StartsWith("pid_") &&
                (p.Key.IndexOf("engtype_Compute", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 p.Key.IndexOf("engtype_Cuda", StringComparison.OrdinalIgnoreCase) >= 0))
                .GroupBy(p => int.Parse(p.Key.Split('_')[1]))
                .Select(g => new { id = g.Key, load = g.Max(p => p.Value) }).OrderByDescending(p => p.load);
            foreach (var app in engines.Take(20))
            {
                try
                {
                    using (var p = Process.GetProcessById(app.id))
                        apps.Add(p.ProcessName + "   " + app.load.ToString("0.#") + "%");
                }
                catch (Exception) { }
            }
            d.values[0] = apps.Count == 20 ? "20+" : apps.Count.ToString();
            d.status = apps.Count == 0 ? "No compute detected" : "Compute active";
            d.foot = apps.Count == 0 ? "No active CUDA or compute engine reported" : string.Join("    ·    ", apps.Take(3));
            d.detail = "Active GPU compute engines\n" +
                (apps.Count == 0 ? "None reported" : string.Join("\n", apps)) +
                "\n\nPeak engine by process. Graphics, CPU inference and some drivers may not appear here.";
        }
        catch (Exception)
        {
            d.status = "Engine data unavailable";
            d.detail = d.foot = "Windows did not provide GPU process counters.";
        }
        ModelSummary(d, rates);
        return d;
    }
    double gpuUsedGiB = -1;
    void DeviceSummary(Snapshot d)
    {
        d.values[1] = gpuUsedGiB < 0 ? "—" : gpuUsedGiB.ToString("0.0") + " GiB";
        d.values[2] = watts < 0 ? "—" : watts.ToString("0") + " W";
        d.detail += "\n\nGPU totals  ·  all workloads\nVRAM  " + d.values[1] + "    ·    Board power  " + d.values[2];
    }
}
