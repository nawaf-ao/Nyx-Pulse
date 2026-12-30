using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Text;
using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Effects;
using System.Windows.Input;
using System.Windows.Threading;
using F = System.Windows.Forms;
using D = System.Drawing;
using S = System.Windows.Shapes;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;

partial class Pulse : Window
{
    static readonly string VersionLabel = System.Diagnostics.FileVersionInfo.GetVersionInfo(Exe).ProductVersion;
    partial void AddLocalTools();
    [DllImport("kernel32")]
    static extern bool GetSystemTimes(out ulong idle, out ulong kernel, out ulong user);
    [DllImport("kernel32")]
    static extern bool GlobalMemoryStatusEx([In, Out] ulong[] status);
    [DllImport("user32")]
    static extern bool DestroyIcon(IntPtr h);
    [DllImport("user32", CharSet = CharSet.Unicode)]
    static extern bool SystemParametersInfo(int code, int len, StringBuilder s, int flags);
    [DllImport("powrprof")]
    static extern int CallNtPowerInformation(int kind, IntPtr ptr, int count, [Out] uint[] info, int size);
    const string NV = "nvml.dll";
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport(NV)]
    static extern int nvmlInit_v2();
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport(NV)]
    static extern int nvmlDeviceGetHandleByIndex_v2(uint i, out IntPtr dev);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport(NV)]
    static extern int nvmlDeviceGetUtilizationRates(IntPtr dev, [Out] uint[] rates);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport(NV)]
    static extern int nvmlDeviceGetMemoryInfo(IntPtr dev, [Out] ulong[] mem);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport(NV)]
    static extern int nvmlDeviceGetTemperature(IntPtr dev, uint type, out uint temp);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport(NV)]
    static extern int nvmlShutdown();
    static string[] name = { "CPU", "Memory", "Network", "GPU", "VRAM", "Drives", "Upload", "Top processes" };
    static string[] glyph = { "M4 4h16v16H4z M8 8h8v8H8z M9 1v3m6-3v3M9 20v3m6-3v3M1 9h3m-3 6h3m16-6h3m-3 6h3",
                              "M2 5h20v13H2z M6 9v5m4-5v5m4-5v5m4-5v5M6 18v3m6-3v3m6-3v3",
                              "M7 3v18l-5-5m5 5 5-5M17 21V3l5 5m-5-5-5 5",
                              "M2 5h20v13H2z M6 21h8 M15 9h4m-4 4h4 M12 11.5a3.5 3.5 0 1 1 -7 0a3.5 3.5 0 1 1 7 0",
                              "M4 5h16v14H4z M8 9h8v6H8z M7 2v3m5-3v3m5-3v3M7 19v3m5-3v3m5-3v3",
                              "M2 14l3-10h14l3 10v6H2z M2 14h20 M6 17h2m2 0h2",
                              "",
                              "M3 5h18M3 12h13M3 19h8" };
    static string[] colors = { "#9AE3FF", "#D3BCFF", "#91F1CF", "#FFCA98", "#FFAEC7", "#AFCFFF", "#9AE3FF", "#9AE3FF" };
    static string[] pure = { "#1669CF", "#824BD5", "#008363", "#AE5900", "#AB3562", "#3455AA", "#1669CF", "#1669CF" };
    static readonly Dictionary<string, Brush> palette = new Dictionary<string, Brush>();
    static Brush B(string s)
    {
        Brush brush;
        if (!palette.TryGetValue(s, out brush))
        {
            brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(s));
            brush.Freeze();
            palette.Add(s, brush);
        }
        return brush;
    }
    class Reading
    {
        public double val = -1;
        public string text = "—", unit = "", sub = "Waiting for data";
        public List<double> hist = new List<double>();
        // Preserve time slots separately so aggregate labels ignore missing readings.
        public readonly List<double> timeline = new List<double>(61);
        public void ResetHistory() { timeline.Clear(); hist.Clear(); }
        public void Set(double v, string desc)
        {
            val = v;
            sub = desc;
            text = v < 0 ? "—" : v.ToString("0");
            unit = v < 0 ? "" : "%";
            timeline.Add(v);
            if (v >= 0) hist.Add(v);
            if (timeline.Count > 60)
            {
                if (timeline[0] >= 0) hist.RemoveAt(0);
                timeline.RemoveAt(0);
            }
        }
        public void Speed(double v, string desc, bool bits = false)
        {
            Set(v, desc);
            if (v < 0)
                return;
            if (bits)
                v *= 8;
            double k = v >= 1e9 ? 1e9 : v >= 1e6 ? 1e6 : v >= 1000 ? 1000 : 1;
            unit = k == 1e9 ? " GB/s" : k == 1e6 ? " MB/s" : k == 1000 ? " KB/s" : " B/s";
            if (bits)
                unit =
                    unit.Replace("KB/s", "kbps").Replace("MB/s", "Mbps").Replace("GB/s", "Gbps").Replace("B/s", "bps");
            text = (v / k).ToString(k == 1 ? "0" : "0.#");
        }
    }
    Reading[] r = Enumerable.Range(0, 7).Select(x => new Reading()).ToArray();
    class Disk
    {
        public string id;
        public long total, free;
        public bool Ready { get { return total > 0; } }
        public double pct
        {
            get {
                return Ready ? 100.0 * (total - free) / total : -1;
            }
        }
    }
    List<Disk> disks = new List<Disk>();
    bool pending;
    int page;
    static string Size(double bytes)
    {
        return bytes >= 1e12 ? (bytes / 1e12).ToString("0.##") + " TB" : (bytes / 1e9).ToString("0.#") + " GB";
    }
    ulong oldT, oldI;
    // Only one worker touches the native driver. A reset invalidates outstanding results.
    readonly object gpuGate = new object();
    bool nv, gpuBusy, gpuClosing, gpuNativeRunning;
    int gpuGeneration;
    long gpuStarted;
    static void StopGpu()
    {
        try { nvmlShutdown(); } catch (Exception) { }
    }
    void MissingGpu()
    {
        device = IntPtr.Zero;
        gpuUsedGiB = watts = -1;
        r[3].Set(fallback, fallback < 0 ? "Unavailable" : "Busiest GPU engine");
        r[4].Set(-1, "Unavailable");
    }
    void PollGpu()
    {
        if (gpuBusy)
        {
            if (Stopwatch.GetTimestamp() - gpuStarted > Stopwatch.Frequency * 5) MissingGpu();
            return;
        }
        if (noNV || (device == IntPtr.Zero && tick % 10 != 1))
        {
            MissingGpu();
            return;
        }
        var handle = device;
        var generation = gpuGeneration;
        double power = watts;
        bool readPower = handle == IntPtr.Zero || tick % 5 == 1;
        gpuStarted = Stopwatch.GetTimestamp();
        gpuBusy = gpuNativeRunning = true;
        Task.Run(() =>
        {
            var rates = new uint[2];
            var mem = new ulong[3];
            bool load = false, memory = false;
            string desc = "NVIDIA";
            try
            {
                if (!nv) nv = nvmlInit_v2() == 0;
                if (nv && handle == IntPtr.Zero && nvmlDeviceGetHandleByIndex_v2(0, out handle) != 0)
                    handle = IntPtr.Zero;
                if (handle != IntPtr.Zero)
                {
                    uint temp, mw;
                    load = nvmlDeviceGetUtilizationRates(handle, rates) == 0 && rates[0] <= 100;
                    memory = nvmlDeviceGetMemoryInfo(handle, mem) == 0 && mem[0] > 0 && mem[2] <= mem[0];
                    if (load && nvmlDeviceGetTemperature(handle, 0, out temp) == 0) desc = temp + " °C";
                    if (readPower)
                    {
                        try { power = nvmlDeviceGetPowerUsage(handle, out mw) == 0 ? mw / 1000d : -1; }
                        catch (Exception) { power = -1; }
                    }
                }
            }
            catch (DllNotFoundException) { handle = IntPtr.Zero; /* No NVIDIA driver. */ }
            catch (Exception e) { Log.Fail("gpu", e); handle = IntPtr.Zero; }
            lock (gpuGate)
            {
                gpuNativeRunning = false;
                if (gpuClosing) { if (nv) StopGpu(); return; }
                Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
                {
                    gpuBusy = false;
                    if (gpuClosing) return;
                    if (generation != gpuGeneration || handle == IntPtr.Zero || (!load && !memory) ||
                        Stopwatch.GetTimestamp() - gpuStarted > Stopwatch.Frequency * 5)
                    {
                        MissingGpu();
                        return;
                    }
                    device = handle;
                    watts = power;
                    gpuUsedGiB = memory ? mem[2] / 1073741824d : -1;
                    r[3].Set(load ? (double)rates[0] : fallback, load ? desc :
                        fallback >= 0 ? "Busiest GPU engine" : "Unavailable");
                    r[4].Set(memory ? 100.0 * mem[2] / mem[0] : -1, memory ?
                        gpuUsedGiB.ToString("0.0") + " of " + (mem[0] / 1073741824d).ToString("0.#") +
                        " GiB" : "Unavailable");
                    if (load) fallback = -1;
                }));
            }
        });
    }
    IntPtr device;
    int tick;
    string adapter = "Auto", active = "";
    long rx, tx, stamp;
    List<string> adapters = new List<string>();

    // Additional details are collected on demand; no process list is logged.
    [DllImport("kernel32.dll")]
    static extern ulong GetTickCount64();
    string localIp = "—", nicId = "", link = "—";
    long sessionRx, sessionTx;
    bool bits;
    string[] pinned = new string[0];
    string Transfer(long n)
    {
        return n >= 1000000000 ? Size(n)
               : n >= 1000000  ? (n / 1e6).ToString("0.0") + " MB"
               : n >= 1000     ? (n / 1e3).ToString("0.#") + " KB"
                               : n + " B";
    }
    void NetTile(Canvas c, double x, int id)
    {
        var label = Txt(c, id == 2 ? "↓  Download" : "↑  Upload", x, 48, 14, true);
        label.Foreground = Accent(id);
        var number = Txt(c, "—", x, 63, Onyx ? 31 : 33, true);
        var unit = Txt(c, "", x, 81, 16, true);
        if (Onyx) unit.Foreground = OnyxMuted;
        else unit.Opacity = .85;
        var graph = Graph(c, id, x, 114, 188, 51);
        Action draw = () =>
        {
            number.Text = r[id].text;
            unit.Text = r[id].unit;
            number.Measure(new Size(300, 60));
            unit.Measure(new Size(300, 60));
            Canvas.SetLeft(unit, x + number.DesiredSize.Width + 1);
            graph();
        };
        updates.Add(draw);
        draw();
    }
    partial void CustomizeNetworkHeader(Canvas card, TextBlock connection);
    partial void AddNetworkDetails(List<string> lines);
    void NetworkCard(Canvas c)
    {
        NetTile(c, 20, 2);
        NetTile(c, 234, 6);
        var label = Txt(c, "", 160, Onyx ? 18 : 20, 12);
        label.Width = 262;
        label.TextTrimming = TextTrimming.CharacterEllipsis;
        label.TextAlignment = TextAlignment.Right;
        label.Opacity = .8;
        Add(c, new Border { Width = 1, Height = 106, Background = Onyx ? OnyxRule : B(theme == 1 ? "#24000000" : "#30FFFFFF") }, 221, 53);
        Action a = () =>
        {
            label.Text = active == "" ? (adapter == "Auto" ? "Offline" : adapter + "  ·  Offline")
                                      : active + "  ·  " + link;
            c.ToolTip = TrafficLine("Adapter session", sessionRx, sessionTx) + "\n" +
                        TrafficLine("Today", totals.todayIn, totals.todayOut) + "\n" +
                        TrafficLine("This month", totals.monthIn, totals.monthOut) + "\n" + TrafficStatus();
        };
        updates.Add(a);
        a();
        CustomizeNetworkHeader(c, label);
    }
    string Threat()
    {
        var low = disks.Where(z => z.free < 5000000000L && z.pct >= 90).OrderBy(z => z.free).FirstOrDefault();
        return low == null ? "" : low.id + "  " + Size(low.free) + " left";
    }
    void PinMenu()
    {
        var dlg = new Window { Title = "Preferred drives · Nyx Pulse", Width = 320, Height = 430,
                               WindowStartupLocation = WindowStartupLocation.CenterScreen, Topmost = true };
        var box = new StackPanel { Margin = new Thickness(18) };
        var dock = new DockPanel();
        dlg.Content = dock;
        var screen=PointerScreen();
        dlg.Loaded += (a,e)=>PlacePanel(dlg,screen,null);
        var items = new List<CheckBox>();
        var done = Btn("Save preferred drives",
                       () =>
                       {
                           pinned = items.Where(z => z.IsChecked == true).Select(z => (string)z.Tag).ToArray();
                           page = 0;
                           SortDisks();
                           Storage();
                           Save();
                           dlg.Close();
                       });
        DockPanel.SetDock(done, Dock.Bottom);
        dock.Children.Add(done);
        dock.Children.Add(new ScrollViewer { Content = box });
        box.Children.Add(
            new TextBlock { Text = "Show selected drives first", FontSize = 17, Margin = new Thickness(0, 0, 0, 12) });
        foreach (var d in disks.OrderBy(z => z.id))
        {
            var item = new CheckBox { Content = d.id + "     " + (d.Ready ? Size(d.free) + " free" : "Unavailable"), Tag = d.id,
                                      IsChecked = pinned.Contains(d.id), Margin = new Thickness(4) };
            box.Children.Add(item);
            items.Add(item);
        }
        dlg.ShowDialog();
    }
    void SortDisks()
    {
        disks = disks.OrderByDescending(z => pinned.Contains(z.id)).ThenBy(z => z.id).ToList();
    }
    Dictionary<string, double> counters = new Dictionary<string, double>();
    void QueryCounters(int id)
    {
        if (counterReads.Expire(SensorNow)) counters.Clear();
        long token = counterReads.Begin(SensorNow);
        if (token == 0) return;
        int gen = epoch;
        Task.Run(() =>
                 {
                     var fresh = new Dictionary<string, double>();
                     try
                     {
                         string group = id == 0 ? "Processor" : id == 1 ? "Paging File" : "LogicalDisk";
                         string table = id == 0   ? "PerfOS_Processor"
                                        : id == 1 ? "PerfOS_PagingFile"
                                                  : "PerfDisk_LogicalDisk";
                         string[] fields =
                             id == 0   ? new[] { "PercentProcessorTime" }
                             : id == 1 ? new[] { "PercentUsage" }
                                       : new[] { "DiskReadBytesPersec", "DiskWriteBytesPersec", "PercentIdleTime" };
                         string[] labels = id == 0 ? new[] { "% Processor Time" }
                                           : id == 1
                                               ? new[] { "% Usage" }
                                               : new[] { "Disk Read Bytes/sec", "Disk Write Bytes/sec", "% Idle Time" };
                         using (var search = new System.Management.ManagementObjectSearcher(
                                    "SELECT Name," + string.Join(",", fields) + " FROM Win32_PerfFormattedData_" +
                                    table)) using (var rows = Results(search)) foreach (System.Management.ManagementObject
                                                                                         obj in rows) using (obj)
                         {
                             for (int n = 0; n < fields.Length; n++)
                             {
                                 var val = obj[fields[n]];
                                 if (val != null)
                                     fresh[group + labels[n] + obj["Name"]] = Convert.ToDouble(val);
                             }
                         }
                     }
                     catch (Exception e)
                     {
                         Log.Fail("counters", e);
                         fresh.Clear();
                     }
                     Dispatcher.BeginInvoke(new Action(() =>
                                                       {
                                                           if (!counterReads.Finish(token,SensorNow)) return;
                                                           if (gen == epoch)
                                                               counters = fresh;
                                                       }));
                 });
    }
    string Count(string group, string field, string instance, bool speed)
    {
        double n;
        if (!counters.TryGetValue(group + field + instance, out n))
            return counters.Count == 0 && counterReads.Busy ? "…" : "—";
        if (speed)
            return Transfer((long)n) + "/s";
        if (field == "% Idle Time")
            n = 100 - n;
        return Math.Min(100, Math.Max(0, n)).ToString("0") + "%";
    }
    void ClearCounters()
    {
        counters.Clear();
        oldProc.Clear();
        extraLines = "";
    }
    Dictionary<int, double> oldProc = new Dictionary<int, double>();
    long procTime;
    string extraLines = "";
    int epoch;
    void ProcessInfo(int id)
    {
        if (processReads.Expire(SensorNow)) extraLines = "Unavailable";
        long token = processReads.Begin(SensorNow);
        if (token == 0) return;
        int gen = epoch;
        var before = new Dictionary<int, double>(oldProc);
        var when = procTime;
        Task.Run(() =>
                 {
                     var now = Stopwatch.GetTimestamp();
                     var after = new Dictionary<int, double>();
                     var scores = new List<Tuple<string, double>>();
                     string info = "Unavailable";
                     try
                     {
                         foreach (var p in Process.GetProcesses())
                             using (p)
                             {
                                 try
                                 {
                                     if (p.Id == 0)
                                         continue;
                                     double value = p.WorkingSet64;
                                     if (id == 0)
                                     {
                                         double current = p.TotalProcessorTime.TotalSeconds;
                                         after[p.Id] = current;
                                         double old;
                                         if (!before.TryGetValue(p.Id, out old) || current < old || now <= when)
                                             continue;
                                         value = 100 * (current - old) * Stopwatch.Frequency / (now - when) /
                                                 Environment.ProcessorCount;
                                     }
                                     scores.Add(Tuple.Create(p.ProcessName, value));
                                 }
                                 catch (Exception)
                                 {
                                 }
                             }
                         info = string.Join(
                             "\n", scores.OrderByDescending(z => z.Item2)
                                       .Take(5)
                                       .Select(z => z.Item1.Substring(0, Math.Min(22, z.Item1.Length)) + "    " +
                                                    (id == 0 ? z.Item2.ToString("0.0") + "%"
                                                             : (z.Item2 / 1048576).ToString("N0") + " MiB")));
                     }
                     catch (Exception)
                     {
                     }
                     Dispatcher.BeginInvoke(new Action(() =>
                                                       {
                                                           if (!processReads.Finish(token,SensorNow)) return;
                                                           if (gen == epoch)
                                                           {
                                                               oldProc = after;
                                                               procTime = now;
                                                               extraLines = info;
                                                           }
                                                       }));
                 });
    }
    void Details(List<string> lines)
    {
        if (focus == 0 || focus == 1 || focus == 5)
            QueryCounters(focus);
        var up = TimeSpan.FromMilliseconds(GetTickCount64());
        if (focus < 0 || focus == 0)
            lines.Insert(0, DateTime.Now.ToString("ddd, dd MMM  ·  HH:mm") + "   ·   Up " + up.Days + "d " + up.Hours +
                                "h " + up.Minutes + "m");
        if (focus == 0 || focus == 1)
        {
            ProcessInfo(focus);
            lines.Add(focus == 0 ? "\nTop CPU · system share" : "\nTop memory · working set");
            lines.Add(string.IsNullOrEmpty(extraLines) ? "Sampling…" : extraLines);
        }
        if (focus == 0)
        {
            lines.Add("\nLogical processors");
            for (int i = 0; i < Environment.ProcessorCount; i += 3)
                lines.Add(string.Join("     ",
                                      Enumerable.Range(i, Math.Min(3, Environment.ProcessorCount - i))
                                          .Select(n => "T" + n.ToString("00") + "  " +
                                                       Count("Processor", "% Processor Time", n.ToString(), false))));
        }
        if (focus == 1)
            lines.Insert(1, "Page file   " + Count("Paging File", "% Usage", "_Total", false));
        if (focus == 2)
        {
            AddNetworkDetails(lines);
            lines.Add("Local IPv4    " + localIp);
            lines.Add(TrafficLine("Adapter session", sessionRx, sessionTx));
            lines.Add(TrafficLine("Today", totals.todayIn, totals.todayOut));
            lines.Add(TrafficLine("This month", totals.monthIn, totals.monthOut));
            lines.Add(TrafficStatus());
        }
        if (focus == 5)
            foreach (var d in disks)
            {
                lines.Add(d.id + "   " + (d.Ready ? Size(d.total - d.free) + " used  ·  " + Size(d.free) + " free" : "Capacity unavailable"));
                lines.Add("Read " + Count("LogicalDisk", "Disk Read Bytes/sec", d.id, true) + "   Write " +
                          Count("LogicalDisk", "Disk Write Bytes/sec", d.id, true));
                lines.Add("Active   " + Count("LogicalDisk", "% Idle Time", d.id, false) + "\n");
            }
    }
    sealed class NetReading
    {
        public string id, name, link, ip;
        public long received, sent, time;
        public List<string> names = new List<string>();
    }
    [DllImport("iphlpapi.dll")]
    static extern uint GetBestInterface(uint destination, out uint index);

    static NetworkInterface AutoAdapter(List<NetworkInterface> adapters)
    {
        // Ask the Windows routing table for an internet route. This sends no packets.
        uint index;
        if (GetBestInterface(0x01010101, out index) == 0)
            foreach (var nic in adapters)
                try
                {
                    var v4 = nic.GetIPProperties().GetIPv4Properties();
                    if (v4 != null && v4.Index == index) return nic;
                }
                catch (NetworkInformationException) { }
        return adapters.OrderByDescending(a => a.GetIPProperties().GatewayAddresses.Count > 0)
            .ThenByDescending(a => a.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ||
                                   a.NetworkInterfaceType == NetworkInterfaceType.Ethernet).FirstOrDefault();
    }
    static NetReading ReadNetwork(string choice)
    {
        var item = new NetReading();
        try
        {
            var all = NetworkInterface.GetAllNetworkInterfaces()
                .Where(a => a.OperationalStatus == OperationalStatus.Up &&
                    a.NetworkInterfaceType != NetworkInterfaceType.Loopback).ToList();
            item.names = all.Select(a => a.Name).ToList();
            var nic = choice == "Auto" ? AutoAdapter(all) : all.FirstOrDefault(a => a.Name == choice);
            if (nic == null) return item;
            var info = nic.GetIPStatistics();
            item.time = Stopwatch.GetTimestamp();
            item.received = info.BytesReceived;
            item.sent = info.BytesSent;
            long speed = nic.Speed;
            item.link = speed <= 0 ? "—" : speed >= 1000000000 ?
                (speed / 1e9).ToString("0.##",CultureInfo.InvariantCulture)+" Gbps" :
                (speed / 1e6).ToString("0.#",CultureInfo.InvariantCulture)+" Mbps";
            var ip = nic.GetIPProperties().UnicastAddresses.FirstOrDefault(
                a => a.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork);
            item.ip = ip == null ? "—" : ip.Address.ToString();
            item.name = nic.Name;
            item.id = nic.Id;
        }
        catch (Exception e) { Log.Fail("network", e); item.id=null; }
        return item;
    }
    void Network()
    {
        if (networkReads.Expire(SensorNow)) NetworkOffline();
        string choice=adapter;
        if (test) { PublishNetwork(ReadNetwork(choice)); return; }
        long token = networkReads.Begin(SensorNow);
        if (token == 0) return;
        Task.Run(() =>
        {
            var result = ReadNetwork(choice);
            Dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(() =>
            {
                long now = SensorNow;
                if (networkReads.Expire(now)) NetworkOffline();
                if (!networkReads.Finish(token,now)) return;
                if (choice!=adapter)
                {
                    NetworkOffline();
                    return;
                }
                PublishNetwork(result);
            }));
        });
    }
    void PublishNetwork(NetReading n)
    {
        DateTime now=DateTime.Now;
        totals.Add(now,0,0);
        adapters=n.names;
        if (n.id==null) { NetworkOffline(); return; }
        double dt=(n.time-stamp)/(double)Stopwatch.Frequency;
        bool ok=n.id==nicId && n.name==active && stamp!=0 && ValidInterval(dt) && rx<=n.received && tx<=n.sent;
        if(nicId!=n.id || rx>n.received || tx>n.sent)
        {
            if (nicId!=n.id) { r[2].ResetHistory(); r[6].ResetHistory(); }
            sessionRx=sessionTx=0;
            nicId=n.id;
        }
        if(ok)
        {
            totals.Add(now,n.received-rx,n.sent-tx);
            sessionRx+=n.received-rx;
            sessionTx+=n.sent-tx;
        }
        active=n.name;
        link=n.link;
        localIp=n.ip;
        r[2].Speed(ok?(n.received-rx)/dt:-1,active,bits);
        r[6].Speed(ok?(n.sent-tx)/dt:-1,active,bits);
        rx=n.received;
        tx=n.sent;
        stamp=n.time;
    }
    void NetworkOffline()
    {
        active = "";
        stamp = 0;
        localIp = "—";
        r[2].Speed(-1, "Offline");
        r[6].Speed(-1, "Offline");
    }
    void Sample()
    {
        if (test && tick == 0)
            Console.WriteLine("Self-check started");
        ulong i, k, u;
        double cpu = -1;
        if (GetSystemTimes(out i, out k, out u))
        {
            ulong t = k + u;
            if (oldT > 0 && t > oldT && i >= oldI && i - oldI <= t - oldT)
                cpu = 100 * (1 - (i - oldI) / (double)(t - oldT));
            oldT = t;
            oldI = i;
        }
        var hz = new uint[Environment.ProcessorCount * 6];
        string clock = Environment.ProcessorCount + " logical processors";
        if (CallNtPowerInformation(11, IntPtr.Zero, 0, hz, hz.Length * 4) == 0 && hz[2] > 0)
            clock = (hz[2] / 1000.0).ToString("0.00") + " GHz · thread 0";
        r[0].Set(cpu, string.IsNullOrEmpty(cpuTemp) || cpuTemp == "—" ? clock : cpuTemp + " · " + clock.Split('·')[0]);
        var m = new ulong[8];
        m[0] = 64;
        if (GlobalMemoryStatusEx(m) && m[1] > 0)
            r[1].Set(100.0 * (m[1] - m[2]) / m[1], ((m[1] - m[2]) / 1073741824d).ToString("0.0") + " of " +
                                                       (m[1] / 1073741824d).ToString("0.#") + " GiB");
        else
            r[1].Set(-1, "Unavailable");
        Network();
        totals.Add(DateTime.Now,0,0);
        SaveTraffic(false);
        if (SampleDue(tick++,15,powerSaver))
            Drives();
        if (SampleDue(tick-1,1,powerSaver)) PollGpu();
        PortableSensors();
        PollMonitors();
        PollQuality();
        Record();
        if (!quiet && desktop)
            RunUpdates();
        Tray();
        if (quick != null)
            RefreshQuick();
    }
    int boardTheme, drawingSkin=-1, mask = 63, tray = 3;
    int theme { get { return drawingSkin<0?boardTheme:drawingSkin; } set { boardTheme=value; } }
    bool unified, desktop = true, test;
    double zoom = 1;
    BitmapSource wall;
    bool wallpaperRequested;
    Canvas board = new Canvas();
    List<Action> updates = new List<Action>();
    Action storage = () =>
    {};
    void Storage()
    {
        storage();
    }
    Brush ink
    {
        get {
            return theme == 1 ? B("#172136") : Onyx ? B("#F6F7F9") : Brushes.White;
        }
    }
    Brush Accent(int i)
    {
        if (theme>=4 && tintIndex==0) return SkinAccent(theme,i);
        if (Onyx && tintIndex == 0) return i == 6 ? B("#C0CBFA") : OnyxBlue;
        if (i == ClockId) i = 0;
        else if (i == QualityId) i = 2;
        else if (i >= 8)
            i = monitors[MonitorIndex(i)].color;
        return tintIndex == 0 ? (theme == 2 ? ink : B((theme == 1 ? pure : colors)[i]))
                              : B((theme == 1 ? pure : colors)[tintIndex - 1]);
    }
    static void Add(Canvas c, UIElement e, double x, double y)
    {
        Canvas.SetLeft(e, x);
        Canvas.SetTop(e, y);
        c.Children.Add(e);
    }
    TextBlock Txt(Canvas c, string s, double x, double y, double size, bool bold = false)
    {
        var t = new TextBlock { Text = s, FontSize = size,
                                FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, Foreground = ink };
        if (Onyx || faceStyle!=0) t.FontFamily=TileFont;
        if(theme==4 && c.Tag is int && (int)c.Tag>=0 && (int)c.Tag<SlotCount && !SystemParameters.HighContrast &&
           ResolveGlass(glassTransparency,cardTransparency[(int)c.Tag])>=55)
            t.Effect=GlassTypeShadow;
        if (theme>=4) System.Windows.Documents.Typography.SetNumeralAlignment(t,FontNumeralAlignment.Tabular);
        Add(c, t, x, y);
        return t;
    }
    List<Action> glass = new List<Action>();
    partial void ClockClick(Point point, ref bool handled);
    Canvas Card(int i, double x, double y, double w, double h, bool simple=false)
    {
        double radius = TileRadius(theme,h);
        var c = new Canvas { Width = w, Height = h, Background = Brushes.Transparent,
                             Clip = new RectangleGeometry(new Rect(0, 0, w, h), radius, radius) };
        c.Tag = i;
        Add(board, c, x, y);
        AddSurface(c,i,w,h,radius);
        if (!simple) {
        if (i == ClockId)
            DrawClock(c);
        else if (i == QualityId) DrawQuality(c);
        else if (!SmallMeter(i) || meterStyles[i]!=CoreStyle)
        {
            var path = new S.Path { Data = Geometry.Parse(i >= 8 ? monitors[MonitorIndex(i)].icon : glyph[i == 6 ? 0 : i]), Stroke = Accent(i), StrokeThickness = 1.7,
                                    StrokeLineJoin = PenLineJoin.Round, RenderTransform = new ScaleTransform(.75, .75) };
            if (Onyx) OnyxIcon(c, path);
            else Add(c, path, 20, 20);
            var title = Txt(c,
                i >= 8 ? CardTitle(i)
                : i == 6   ? "Sensors"
                : i == 7 ? new[] { "Top CPU", "Top memory", "Top GPU engine", "Top process I/O" }[rank]
                         : name[i],
                Onyx ? 52 : 46, Onyx ? 15 : 19, Onyx ? 15 : 14, true);
            if (i >= 8 && monitors[MonitorIndex(i)].remote >= 0)
            {
                title.Width = 158;
                title.TextTrimming = TextTrimming.CharacterEllipsis;
                title.ToolTip = title.Text;
            }
        }
        }
        BindCardInput(c, origin =>
        {
            int meter=InFocus ? (origin.Y>=81 && expandedMeter>=0 ? expandedMeter : FocusMeter(origin.X)) : i;
            if (Keyboard.Modifiers==ModifierKeys.Alt && ToggleExpansion(meter)) return;
            if (InFocus) { Quick(meter); return; }
            if (!simple && i == 5 && origin.Y < 45 && origin.X > 290 && disks.Count > 3)
            {
                page = (page + 1) % ((disks.Count + 2) / 3);
                Storage();
            }
            else if (i == 5)
                AllDrives();
            else if (i == ClockId)
            {
                bool handled = false;
                ClockClick(origin, ref handled);
                if (!handled) Quick(-1);
            }
            else if (i == QualityId)
                ReportPanel("Internet quality", Links.Quality);
            else if (i >= 8)
                OpenMonitor(MonitorIndex(i));
            else if (i == 6)
                ReportPanel("Hardware & compute", Health.Report);
            else
                Quick(i == 7 ? (rank >= 2 ? 7 : rank) : i);
        });
        c.Opacity = opacity[i];
        return c;
    }
    Action Graph(Canvas c, int i, double x, double y, double w, double h)
    {
        var a = (SolidColorBrush)Accent(i);
        var fill =
            new LinearGradientBrush(a.Color, Color.FromArgb(0, a.Color.R, a.Color.G, a.Color.B), 90) { Opacity = .28 };
        S.Ellipse tip = null;
        if (Onyx && w > 100)
        {
            for (int j = 0; j < 3; j++)
                Add(c, new S.Line { X2 = w, Stroke = OnyxRule, StrokeDashArray = new DoubleCollection { 2, 4 },
                    StrokeThickness = 1, IsHitTestVisible = false }, x, y + (h - 1) * j / 2);
            fill.Opacity = theme==4?.50:.38;
            tip = new S.Ellipse { Fill = a, Stroke = theme==4?Brushes.White:B("#111214"), StrokeThickness = 1.5,
                                  Width = 7, Height = 7, IsHitTestVisible = false };
        }
        var area = new S.Path { Fill = fill };
        var line = new S.Path { Stroke = a, StrokeThickness = 2, StrokeLineJoin = PenLineJoin.Round };
        Add(c, area, x, y);
        Add(c, line, x, y);
        if (tip != null) Add(c, tip, x, y);
        return () =>
        {
            var list = r[i].timeline;
            double max = i == 2 || i == 6 ? Math.Max(1, list.DefaultIfEmpty(1).Max() * 1.08) : 100;
            line.Data = TraceGeometry(list,w,h,max,false);
            area.Data = TraceGeometry(list,w,h,max,true);
            if (tip != null)
            {
                bool visible = list.Count > 0 && list[list.Count-1] >= 0;
                tip.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
                if (visible)
                {
                    Canvas.SetLeft(tip, x + (list.Count==1?0:w) - 3.5);
                    Canvas.SetTop(tip, y + h - 1 - list[list.Count-1] / max * (h-2) - 3.5);
                }
            }
            if (motion && !powerSaver && !quiet && SystemParameters.ClientAreaAnimation && list.Count == 60 && line.IsVisible)
            {
                var shift = new TranslateTransform();
                line.RenderTransform = area.RenderTransform = shift;
                if (tip != null) tip.RenderTransform = shift;
                shift.BeginAnimation(TranslateTransform.XProperty, new System.Windows.Media.Animation.DoubleAnimation(
                    w / (list.Count - 1), 0, TimeSpan.FromMilliseconds(360)) {
                    EasingFunction = new System.Windows.Media.Animation.QuadraticEase {
                        EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut } });
            }
        };
    }
    static StreamGeometry TraceGeometry(List<double> samples, double w, double h, double max, bool fill)
    {
        var shape = new StreamGeometry();
        double dx = w / Math.Max(1, samples.Count-1);
        using (var dc = shape.Open())
        {
            for (int n=0; n<samples.Count; n++)
            {
                if (samples[n]<0) continue;
                var p = new Point(n*dx,h-1-samples[n]/max*(h-2));
                bool start = n==0 || samples[n-1]<0;
                bool end = n+1==samples.Count || samples[n+1]<0;
                if (start)
                {
                    dc.BeginFigure(fill?new Point(p.X,h):p,fill,fill);
                    if (fill) dc.LineTo(p,false,false);
                }
                else dc.LineTo(p,true,true);
                if (start && end && !fill)
                    dc.LineTo(new Point(p.X + (p.X>=w?-1:1),p.Y),true,false);
                if (fill && end) dc.LineTo(new Point(p.X,h),false,false);
            }
        }
        shape.Freeze();
        return shape;
    }
    static void CheckHistoryGaps()
    {
        var sample = new Reading();
        foreach (var value in new[]{10,20,-1,30,40}) sample.Set(value,"");
        var line=TraceGeometry(sample.timeline,80,40,100,false);
        var area=TraceGeometry(sample.timeline,80,40,100,true);
        var pen=new Pen(Brushes.Black,2);
        if (!line.StrokeContains(pen,new Point(10,33.3)) || !line.StrokeContains(pen,new Point(70,25.7)) ||
            line.StrokeContains(pen,new Point(40,29.5)) || !area.FillContains(new Point(10,37)) ||
            !area.FillContains(new Point(70,37)) || area.FillContains(new Point(40,37)))
            throw new InvalidDataException("Disconnected graph segments");
        if (sample.hist.Count!=4 || Recent(sample)!=25) throw new InvalidDataException("Gap averaging");
        for (int i=0;i<60;i++) sample.Set(-1,"");
        if (sample.hist.Count!=0 || sample.timeline.Count!=60) throw new InvalidDataException("Graph window");
        sample.ResetHistory();
        if (sample.timeline.Count!=0) throw new InvalidDataException("History reset");
        Console.WriteLine("Graph gaps, rolling statistics, expiry and reset passed");
    }
    bool movingCard;
    readonly DispatcherTimer layoutSave = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
    void ScheduleLayoutSave()
    {
        layoutSave.Stop();
        layoutSave.Start();
    }
    static bool DragThreshold(double dx, double dy)
    {
        return Math.Abs(dx) >= SystemParameters.MinimumHorizontalDragDistance ||
               Math.Abs(dy) >= SystemParameters.MinimumVerticalDragDistance;
    }
    sealed class CardGesture
    {
        readonly Point start, anchor;
        public bool Dragging { get; private set; }
        public CardGesture(Point start, Point anchor) { this.start = start; this.anchor = anchor; }
        public bool Move(Point cursor, bool locked, out Point target)
        {
            var delta = cursor - start;
            target = anchor + delta;
            if (locked || (!Dragging && !DragThreshold(delta.X, delta.Y))) return false;
            Dragging = true;
            return true;
        }
        public bool IsClick(bool releasedInside) { return releasedInside && !Dragging; }
    }

    // Capture only the card surface. Embedded buttons own their own mouse gestures.
    void BindCardInput(Canvas card, Action<Point> click)
    {
        Window window = null;
        Point origin = new Point();
        Point grab = new Point();
        double startScale = 1;
        bool arranging = false;
        CardGesture gesture = null;
        Func<Point> pointer = () =>
        {
            var cursor = F.Cursor.Position;
            return new Point(cursor.X/startScale,cursor.Y/startScale);
        };
        Action<bool> finish = activate =>
        {
            var owner = window;
            if (owner == null) return;
            var completed = gesture;
            window = null;
            gesture = null;
            if (card.IsMouseCaptured) card.ReleaseMouseCapture();
            if (completed.Dragging)
            {
                if (!arranging && owner.IsVisible) FinishMove(owner,(int)card.Tag);
                if (arranging)
                {
                    int target = dropTarget;
                    ClearDrop();
                    if (activate && target >= 0 && !locked && !free)
                    {
                        cardOrder = InsertCard(cardOrder,(int)card.Tag,target,dropAfter);
                        Dispatcher.BeginInvoke(new Action(Apply));
                    }
                }
                movingCard = false;
                if (screenQueued) RefreshDisplays();
                else if(!arranging && !free && (boardMode==1 || boardMode==2)) Layout();
                if (wallpaperDeferred) { wallpaperDeferred = false; ReloadWallpaper(); }
                Glass();
                ScheduleLayoutSave();
            }
            else if (completed.IsClick(activate) && owner.IsVisible)
                click(origin);
        };
        card.MouseLeftButtonDown += (s, e) =>
        {
            if (e.Handled || window != null || e.ChangedButton != MouseButton.Left) return;
            var owner = Window.GetWindow(card);
            if (owner == null || !owner.IsVisible || !card.CaptureMouse()) return;
            arranging = !free && !locked && (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
            origin = e.GetPosition(card);
            startScale=VisualTreeHelper.GetDpi(owner).DpiScaleX;
            grab=e.GetPosition(owner);
            gesture = new CardGesture(pointer(),new Point());
            window = owner;
            e.Handled = true;
        };
        card.MouseMove += (s,e) =>
        {
            if (window == null) return;
            if (e.LeftButton != MouseButtonState.Pressed) { finish(false); return; }
            Point target;
            if (!gesture.Move(pointer(), locked, out target)) return;
            var owner = window;
            movingCard = true;
            if (arranging) { ShowDropTarget(card, e.GetPosition(board)); return; }
            var cursor=F.Cursor.Position;
            double factor=VisualTreeHelper.GetDpi(owner).DpiScaleX;
            MovePixels(owner,new Point(cursor.X-grab.X*factor,cursor.Y-grab.Y*factor),startScale);
        };
        card.MouseLeftButtonUp += (s,e) =>
        {
            if (window == null) return;
            e.Handled = true;
            if (arranging && gesture.Dragging)
            {
                ShowDropTarget(card, e.GetPosition(board));
                finish(true);
            }
            else finish(new Rect(card.RenderSize).Contains(e.GetPosition(card)));
        };
        card.LostMouseCapture += (s,e) => finish(false);
        card.Unloaded += (s,e) => finish(false);
    }
    partial void ClearLayoutBindings();
    void Layout()
    {
        ClearLayoutBindings();
        DisposeTiles();
        UpdateWallpaperDemand();
        board.Children.Clear();
        glass.Clear();
        updates.Clear();
        meterChanges.Clear();
        storage = () =>
        {};
        ArrangeBoard();
    }
    void BuildTileBody(Canvas c,int i,double w)
    {
        if (i == 5) DiskCard(c);
        else if (i == 2) NetworkCard(c);
        else if (i == 7) TopCard(c);
        else if (i == 6) Sensors(c);
        else if (i < 6) Metric(c,i,20,w-40);
        else if (i != ClockId && i != QualityId) DrawMonitor(c,MonitorIndex(i));
    }
    void Glass()
    {
        if (movingCard) return;
        foreach (var a in glass)
            a();
    }
    F.NotifyIcon[] icons = new F.NotifyIcon[6];
    F.ContextMenuStrip menu = new F.ContextMenuStrip();
    Window quick, gallery;
    int focus;
    TextBlock details;
    Action refreshGraph;
    Canvas quickCanvas;
    void MenuItem(string title, Action action)
    {
        menu.Items.Add(title, null, (s, e) => action());
    }
    void Toggle()
    {
        desktop = !desktop;
        if (!desktop && tray == 0)
            tray = 3;
        Apply();
    }
    void Apply()
    {
        if (through && !unified && tray == 0)
            unified = true;
        if (quick != null)
            quick.Close();
        Layout();
        ShowLayout();
        Tray();
        Save();
    }
    void Tray()
    {
        for (int i = 0; i < 6; i++)
        {
            var item = icons[i];
            bool show = unified ? i == 0 : (tray & (1 << i)) != 0;
            if (!show)
            {
                item.Visible = false;
                continue;
            }
            var d = r[i];
            string text = unified ? "N" : i == 2 ? "↕" : i == 5 ? "D" : d.text;
            string tip = unified  ? "Nyx Pulse · Overview"
                         : i == 2 ? "↓ " + d.text + d.unit + "  ↑ " + r[6].text + r[6].unit
                         : i == 5 ? "Local drives"
                                  : name[i] + "  " + text + d.unit;
            if (tip.Length > 62)
                tip = tip.Substring(0, 62);
            if (item.Text == tip && item.Visible)
                continue;
            item.Text = tip;
            // The network icon never changes shape when only its tooltip changes.
            if (i == 2 && item.Visible && item.Icon != null)
                continue;
            using (var bmp = new D.Bitmap(40, 40)) using (var g = D.Graphics.FromImage(bmp)) using (
                var f = new D.Font("Segoe UI", text.Length > 2 ? 17 : 21, D.FontStyle.Bold,
                                   D.GraphicsUnit.Pixel)) using (var fmt = new D.StringFormat {
                Alignment = D.StringAlignment.Center, LineAlignment = D.StringAlignment.Center
            }) using (var pen = new D.Pen(D.ColorTranslator.FromHtml(colors[i]), 3))
            {
                g.SmoothingMode = D.Drawing2D.SmoothingMode.AntiAlias;
                g.FillEllipse(D.Brushes.MidnightBlue, 0, 0, 39, 39);
                g.DrawArc(pen, 2, 2, 35, 35, -90, unified || i == 2 || i == 5 ? 360f : (float)Math.Max(1, d.val * 3.6));
                g.DrawString(text, f, D.Brushes.White, new D.RectangleF(0, 0, 40, 39), fmt);
                var h = bmp.GetHicon();
                try
                {
                    var old = item.Icon;
                    using (var borrowed = D.Icon.FromHandle(h)) item.Icon = (D.Icon)borrowed.Clone();
                    if (old != null)
                        old.Dispose();
                    item.Visible = true;
                }
                finally
                {
                    DestroyIcon(h);
                }
            }
        }
    }
    Window Panel(double w, double h, UIElement content)
    {
        var pop = new Window { Title = "Nyx Pulse",
                               Width = w,
                               Height = h,
                               WindowStyle = WindowStyle.None,
                               AllowsTransparency = true,
                               Background = Brushes.Transparent,
                               ShowInTaskbar = false,
                               Topmost = true,
                               ResizeMode = ResizeMode.NoResize,
                               Content = new Border { CornerRadius = new CornerRadius(Onyx ? 13 : 22), BorderBrush = Onyx ? OnyxRule : B("#407E99C5"),
                                                      BorderThickness = new Thickness(1),
                                                      Background = B(Onyx ? "#08090B" : theme == 1 ? "#FFFAFAFA" : "#FC162038"),
                                                      Child = content } };
        var panelScreen=PointerScreen();
        pop.Loaded += (s,e) =>
        {
            if (pop!=quick) PlacePanel(pop,panelScreen,null);
        };
        pop.KeyDown += (s, e) =>
        {
            if (e.Key == Key.Escape)
                pop.Close();
        };
        return pop;
    }
    Button Btn(string title, Action f)
    {
        var b = new Button { Content = title,
                             Foreground = B("#14213B"),
                             Background = B(Onyx ? "#F6F7F9" : "#E5EEFF"),
                             BorderThickness = new Thickness(0),
                             Padding = new Thickness(10, 6, 10, 6),
                             Margin = new Thickness(3),
                             Cursor = Cursors.Hand };
        b.Click += (s, e) => f();
        return b;
    }
    void RefreshQuick()
    {
        var lines = new List<string>();
        foreach (int i in new[] { 0, 1, 2, 6, 3, 4 })
            if (focus < 0 || i == focus || focus == 2 && i == 6)
                lines.Add((i == 2   ? "↓ Download"
                           : i == 6 ? "↑ Upload"
                                    : name[i]) +
                          "    " + r[i].text + r[i].unit + "    " + r[i].sub);
        if (focus == 7)
        {
            lines.Add(rank == 2 ? "Busiest GPU engine per process" : "Process I/O includes non-disk traffic");
            lines.Add(string.IsNullOrEmpty(topCPU) ? "Sampling…" : topCPU);
        }
        Details(lines);
        if (focus < 0)
            foreach (var d in disks)
                lines.Add(d.id + "   " + (d.Ready ? Size(d.total - d.free) + " used  ·  " + Size(d.free) + " free" : "Capacity unavailable"));
        details.Text = string.Join("\n", lines);
        if (refreshGraph != null)
            refreshGraph();
    }
    void Quick(int id)
    {
        if (quick != null)
            quick.Close();
        focus = id;
        quickCanvas = new Canvas();
        double h = id == 0 || id == 1 || id == 5 ? 490 : id == 2 ? 454 : id == 7 ? 340 : id < 0 ? 385 : 260;
        var pop = Panel(352, h, quickCanvas);
        quick = pop;
        Txt(quickCanvas, id < 0 ? "System overview" : name[id], 20, 15, 20, true);
        Add(quickCanvas, Btn("×", pop.Close), 297, 9);
        details = new TextBlock { Foreground = ink, FontSize = 14, LineHeight = 26, TextWrapping = TextWrapping.Wrap };
        Add(quickCanvas,
            new ScrollViewer { Content = details, Width = 312,
                               Height = id == 0 || id == 1 ? 296
                                        : id == 5          ? 365
                                        : id == 2          ? 224
                                        : id == 7          ? 220
                                        : id < 0           ? 260
                                                           : 78,
                               VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
            20, 55);
        refreshGraph = null;
        if (id >= 0 && id < 5)
        {
            refreshGraph = Graph(quickCanvas, id, 20, h - 128, id == 2 ? 145 : 310, 55);
            if (id == 2)
            {
                var down = refreshGraph;
                var up = Graph(quickCanvas, 6, 185, h - 128, 145, 55);
                refreshGraph = () =>
                {
                    down();
                    up();
                };
                Txt(quickCanvas, "↓ Download", 20, h - 156, 13, true).Foreground = Accent(2);
                Txt(quickCanvas, "↑ Upload", 185, h - 156, 13, true).Foreground = Accent(6);
            }
            var duration = Txt(quickCanvas, "", 20, h - 53, 12);
            var draw = refreshGraph;
            refreshGraph = () =>
            {
                draw();
                duration.Text = r[id].hist.Count + " samples";
            };
        }
        if (id < 0) Add(quickCanvas, Btn("Why is my PC slow?", Diagnose), 16, h - 50);
        Add(quickCanvas, Btn("Edit widgets", Gallery), 220, h - 50);
        RefreshQuick();
        var pt = F.Cursor.Position;
        var popupScreen=AtPixel(displays,pt.X,pt.Y);
        pop.Loaded += (s,e) => PlacePanel(pop,popupScreen,new Point(pt.X,pt.Y));
        pop.Closed += (s, e) =>
        {
            epoch++;
            ClearCounters();
            quick = null;
        };
        pop.Deactivated += (s, e) =>
        {
            if (pop.IsVisible)
                pop.Close();
        };
        pop.Show();
        pop.Activate();
    }

    partial void SaveCustomSettings();
    void Save()
    {
        layoutSave.Stop();
        if (test && !checkingPrefs) return;
        try
        {
            WriteJson(LayoutPath,CaptureProfile(false));
            WriteJson(SettingsPath,CapturePreferences());
            meterStyleChanged = false;
            if (!test) SaveCustomSettings();
        }
        catch (Exception e) { Log.Fail("settings.save",e); }
    }

    DispatcherTimer timer = new DispatcherTimer();
    Pulse(bool testing)
    {
        test = testing;
        if (test)
        {
            Home = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "NyxPulse-" + Guid.NewGuid().ToString("N"));
            OptionsFile = System.IO.Path.Combine(Home, "options.txt");
            HistoryFile = System.IO.Path.Combine(Home, "history.csv");
        }
        Title = "Nyx Pulse" + Edition;
        FontFamily = new FontFamily("Segoe UI Variable, Segoe UI");
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.NoResize;
        Content = board;
        ReadDisplays();
        Loaded += (s,e)=>{ if (boardAnchor!=null) MoveTo(this,previewAnchor??boardAnchor); };
        DpiChanged += (s,e)=>QueueScreenChange();
        ConfigureMonitors();
        InitializeSettings();
        canNotify = CanNotify;
        notifier = ShowAlert;

        LocationChanged += (s, e) => Glass();
        MouseRightButtonUp += (s, e) => menu.Show(F.Cursor.Position);
        MenuItem("Control center…", Settings);
        MenuItem("Edit widgets…", Gallery);
        MainMenu();
        MenuItem("Check a downloaded release…",CheckReleaseFile);
        MonitorMenu();
        MeterMenu();
        MenuItem("Quick View", () => Quick(-1));
        MenuItem("Drive activity", () => Quick(5));
        MenuItem("Preferred drives…", PinMenu);
        MenuItem("Switch network units · B/s ↔ bps", () =>
                                                     {
                                                         bits = !bits;
                                                         Save();
                                                     });
        MenuItem("Show / hide desktop", Toggle);
        MenuItem("Next drives", () =>
                                {
                                    page = (page + 1) % Math.Max(1, (disks.Count + 2) / 3);
                                    Storage();
                                });
        menu.Items.Add(new F.ToolStripSeparator());
        var allThemes=new F.ToolStripMenuItem("Theme for all widgets");
        foreach (string n in ThemeNames)
        {
            int skin=Array.IndexOf(ThemeNames,n);
            allThemes.DropDownItems.Add(n,null,(s,e)=>{ SetGroupTheme(skin); Apply(); });
        }
        allThemes.DropDownOpening+=(s,e)=>{
            for(int j=0;j<ThemeNames.Length;j++)
                ((F.ToolStripMenuItem)allThemes.DropDownItems[j]).Checked=j==boardTheme && cardThemes.All(k=>k<0);
        };
        menu.Items.Add(allThemes);
        MenuItem("Match all themes to board",()=>{ SetGroupTheme(boardTheme); Apply(); });
        MenuItem("Open error log", () => Process.Start(System.IO.Path.Combine(Environment.SystemDirectory, "notepad.exe"), "\"" + Log.FilePath + "\""));
        MenuItem("Exit Nyx Pulse" + Edition, Close);
        for (int i = 0; i < 6; i++)
        {
            int idx = i;
            icons[i] = new F.NotifyIcon { ContextMenuStrip = menu };
            icons[i].MouseClick += (s, e) =>
            {
                if (e.Button == F.MouseButtons.Left)
                    Quick(unified ? -1 : idx);
            };
        }
        Closed += (s, e) =>
        {
            timer.Stop();
            if (layoutSave.IsEnabled) Save();
            SaveTraffic(true);
            ShutdownOptions();
            DisposeTiles();
            foreach (var icon in icons)
            {
                var old = icon.Icon;
                icon.Dispose();
                if (old != null)
                    old.Dispose();
            }
            menu.Dispose();
            lock (gpuGate)
            {
                gpuClosing = true;
                if (!gpuNativeRunning && nv) Task.Run((Action)StopGpu);
            }
            Application.Current.Shutdown();
        };
        layoutSave.Tick += (s, e) => { layoutSave.Stop(); Save(); };
        WatchDesktop();
        Layout();
        MigrateSettings();
        Sample();
        timer.Interval = TimeSpan.FromSeconds(1);
        timer.Tick += (s, e) =>
        {
            Sample();
            if (test)
                CheckBuild();
        };
        timer.Start();
    }
    static string regionalTime = CultureInfo.CurrentCulture.DateTimeFormat.ShortTimePattern;
    [STAThread]
    static int Main(string[] args)
    {
        regionalTime = CultureInfo.CurrentCulture.DateTimeFormat.ShortTimePattern;
        Thread.CurrentThread.CurrentCulture = CultureInfo.InvariantCulture;
        if (args.Length == 1 && args[0] == "--sample-local") return ProbeMain();
        if (args.Length == 1 && args[0] == "--sample-disks") return DiskProbeMain();
        if (args.Length == 1 && args[0] == "--check-core")
        {
            Home = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "NyxPulse-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(Home);
                CheckWallpaper();
                CheckProbes();
                CheckReliability();
                OfflineRelease.Check();
                Nas.Check();
                CheckUsagePipe();
                CheckMonitorRetry();
                CheckScreens();
                CheckOrder();
                CheckQuality();
                CheckTraffic();
                CheckCapacity();
                CheckLog();
                return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
            finally { if (Directory.Exists(Home)) Directory.Delete(Home,true); }
        }
        if (args.Contains("--install"))
            return Install();
        bool check = args.Contains("--check"), restarted = args.Contains("--restarted");
        bool first;
        using (var guard = new Mutex(true, "Local\\" + AppId + (check ? "Check" : ""), out first))
        {
            // The copy being replaced can take a moment to leave.
            if (!first && restarted)
                try { first = guard.WaitOne(15000); }
                catch (AbandonedMutexException) { first = true; }
            if (!first)
                return check ? 2 : 0;
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            if (!check)
            {
                Log.On = true;
                Log.Write("INFO", "app", "Started " + VersionLabel + (restarted ? " after errors" : ""));
                Recover(app, restarted);
            }
            var w = new Pulse(check);
            w.ShowLayout();
            if (!check) UiHeartbeat.Start(app.Dispatcher);
            app.Run();
            Log.Write("INFO", "app", "Closed");
            return Environment.ExitCode;
        }
    }
}