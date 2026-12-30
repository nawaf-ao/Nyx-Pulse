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

partial class Pulse
{

    class Activity
    {
        public double active = -1;
        public long read, write;
        public long[] raw;
    }
    Dictionary<string, Activity> rates = new Dictionary<string, Activity>();
    int diskGeneration;
    DateTime lastDisk;
    string pool = "";
    // A baseline is not a rate. Require an advancing clock, valid span and
    // monotone counters before marking drive activity as recovered.
    static bool HasActivityPair(long[] current, long[] previous)
    {
        if (previous == null || current == null || current.Length != 4 || previous.Length != 4) return false;
        for (int n = 0; n < 4; n++)
            if (previous[n] < 0 || current[n] < previous[n]) return false;
        long elapsed = current[1] - previous[1];
        return elapsed > 0 && elapsed <= TimeSpan.TicksPerSecond * 12;
    }
    void PollDisk()
    {
        diskReads.Expire(SensorNow);
        // Quiet mode already reduces polling to one sample every three ticks.
        if (!quiet && !SampleDue(tick-1,1,powerSaver)) return;
        long token = diskReads.Begin(SensorNow);
        if (token == 0)
        {
            if ((DateTime.UtcNow - lastDisk).TotalSeconds >= 10 && rates.Count > 0)
            {
                rates = new Dictionary<string, Activity>();
                Storage();
                if (grid != null)
                    FillGrid();
            }
            return;
        }
        var prev = rates;
        int generation = diskGeneration;
        bool discover = lastDisk == default(DateTime);
        Task.Run(
            () =>
            {
                var next = new Dictionary<string, Activity>();
                string poolFound = "";
                string error = null;
                bool hasRate = false;
                try
                {
                    using (var q = new System.Management.ManagementObjectSearcher(
                               "SELECT " + "Name,PercentIdleTime,Timestamp_" + "Sys100NS,DiskReadBytesPersec," +
                               "DiskWriteBytesPersec FROM " + "Win32_PerfRawData_PerfDisk_" +
                               "LogicalDisk")) using (var rows = Results(q)) foreach (System.Management.ManagementObject
                                                                                       o in rows) using (o)
                    {
                        string key = (string)o["Name"];
                        if (key.Length != 2 || key[1] != ':')
                            continue;
                        var x = new Activity();
                        var a = new[] { "PercentIdleTime", "Timestamp_Sys100NS", "DiskReadBytesPersec",
                                        "DiskWriteBytesPersec" }
                                    .Select(k => Convert.ToInt64(o[k]))
                                    .ToArray();
                        x.raw = a;
                        next[key] = x;
                        Activity p;
                        if (!prev.TryGetValue(key, out p))
                            continue;
                        var old = p.raw;
                        if (!HasActivityPair(a, old)) continue;
                        double dt = (a[1] - old[1]) / 1e7;
                        x.active = Math.Max(0, Math.Min(100, 100 * (1 - (a[0] - old[0]) / 1e7 / dt)));
                        x.read = (long)((a[2] - old[2]) / dt);
                        x.write = (long)((a[3] - old[3]) / dt);
                        hasRate = true;
                    }
                }
                catch (Exception e)
                {
                    error = Log.Describe(e);
                    next.Clear();
                }
                if (discover)
                    try
                    {
                        using (
                            var q = new System.Management.ManagementObjectSearcher(
                                "root\\Microsoft\\Windows\\Storage",
                                "SELECT Number,FriendlyName FROM MSFT_Disk")) using (var rows =
                                                                                         Results(q)) foreach (System
                                                                                                               .Management
                                                                                                               .ManagementObject o in
                                                                                                                   rows) using (o)
                        {
                            if (Convert.ToString(o["FriendlyName"])
                                    .IndexOf("CoveFs", StringComparison.OrdinalIgnoreCase) < 0)
                                continue;
                            using (var q2 = new System.Management.ManagementObjectSearcher(
                                       "root\\Microsoft\\Windows\\Storage",
                                       "SELECT DriveLetter FROM MSFT_Partition WHERE DiskNumber=" +
                                           Convert.ToUInt32(
                                               o["Number"]))) using (var parts =
                                                                         Results(q2)) foreach (System.Management
                                                                                                .ManagementObject p in
                                                                                                    parts) using (p)
                            {
                                char letter = Convert.ToChar(p["DriveLetter"]);
                                if (char.IsLetter(letter))
                                    poolFound = letter + ":";
                            }
                        }
                    }
                    catch (Exception)
                    {
                    }
                if (Dispatcher.HasShutdownStarted) return;
                Dispatcher.BeginInvoke(new Action(() =>
                                                  {
                                                      if (!diskReads.Finish(token,SensorNow)) return;
                                                      if (generation != diskGeneration)
                                                          return;
                                                      if (error != null) Log.Fail("drives.activity",error);
                                                      else if (hasRate) Log.Ok("drives.activity");
                                                      lastDisk = DateTime.UtcNow;
                                                      rates = next;
                                                      if (discover)
                                                          pool = poolFound;
                                                      Storage();
                                                      if (grid != null)
                                                          FillGrid();
                                                  }));
            });
    }
    Activity Rate(Disk d)
    {
        Activity a;
        return (DateTime.UtcNow - lastDisk).TotalSeconds < 10 && rates.TryGetValue(d.id, out a) ? a : new Activity();
    }
    string Busy(Activity a)
    {
        return a.active < 0 ? "—" : (a.active > 0 && a.active < 1 ? "<1" : a.active.ToString("0")) + "%";
    }
    string Speed(Activity a, bool read)
    {
        return a.active < 0 ? "—" : Transfer(read ? a.read : a.write) + "/s";
    }
    void DiskCard(Canvas c)
    {
        var panel = new Canvas();
        Add(c, panel, 20, Onyx ? 49 : 46);
        var warn = Txt(c, "", Onyx ? 118 : 110, Onyx ? 18 : 20, 12, true);
        warn.Foreground = Onyx ? OnyxRed : theme == 1 ? B("#984100") : B("#FFD292");
        var pg = Txt(c, "", 294, Onyx ? 18 : 20, 12);
        if (Onyx) pg.Foreground = Accent(5);
        pg.TextAlignment = TextAlignment.Right;
        pg.Width = 127;
        var empty = Txt(panel, "", 0, 6, 14);
        var rows = new List<Action<Disk>>();
        for (int index = 0; index < 3; index++)
        {
            var row = new Canvas { Width = 402, Height = 40, Background = Brushes.Transparent };
            Add(panel, row, 0, 43 * index);
            var letter = Txt(row, "", 0, 0, 14, true);
            var used = Txt(row, "", 35, 0, 13, true);
            var activity = Txt(row, "", 123, 0, 13, true);
            activity.Foreground = Accent(2);
            activity.TextAlignment = TextAlignment.Center;
            activity.Width = 100;
            var left = Txt(row, "", 224, 0, 13);
            if (Onyx) left.Foreground = OnyxMuted;
            left.Width = 178;
            left.TextAlignment = TextAlignment.Right;
            Add(row, new Border { Width = 402, Height = 5, Background = Onyx ? OnyxRule : B(theme == 1 ? "#22172036" : "#36FFFFFF"),
                                  CornerRadius = new CornerRadius(3) }, 0, 24);
            var bar = new Border { Height = 5, CornerRadius = new CornerRadius(3) };
            Add(row, bar, 0, 24);
            rows.Add(d =>
            {
                row.Visibility = d == null ? Visibility.Collapsed : Visibility.Visible;
                if (d == null)
                    return;
                var a = Rate(d);
                letter.Text = d.id;
                used.Text = d.Ready ? d.pct.ToString("0.#") + "% used" : "—";
                activity.Text = a.active < 0 ? "—" : Busy(a) + " active";
                left.Text = d.Ready ? Size(d.free) + " free of " + Size(d.total) : "Capacity unavailable";
                bar.Width = d.Ready ? 402 * d.pct / 100 : 0;
                bar.Background = d.pct >= 95 ? (Onyx ? OnyxRed : B("#FF9859")) : Onyx && d.pct >= 90 ? OnyxWarn : Accent(5);
                row.ToolTip = d.id + "    Read " + Speed(a, true) + "    Write " + Speed(a, false) +
                              (d.id == pool ? "    ·    Virtual pool" : "");
            });
        }
        storage = () =>
        {
            warn.Text = Threat();
            pg.Text = disks.Count > 3 ? "Next   " + (page + 1) + " / " + ((disks.Count + 2) / 3) + "  ›" : "";
            empty.Text = disks.Count == 0 ? (pending ? "Reading drives…" : volumeScanFailed ? "Unavailable · retrying" : "No local drives") : "";
            for (int i = 0; i < rows.Count; i++)
            {
                int j = 3 * page + i;
                rows[i](j < disks.Count ? disks[j] : null);
            }
        };
        Storage();
    }
    Window grid;
    StackPanel gridRows;
    bool busiest;
    void FillGrid()
    {
        gridRows.Children.Clear();
        var sorted = busiest ? disks.OrderByDescending(d => Rate(d).active).ToList() : disks;
        foreach (var d in sorted)
        {
            var a = Rate(d);
            var row = new Canvas { Width = 718, Height = 37 };
            gridRows.Children.Add(row);
            Txt(row, d.id + (d.id == pool ? "  Pool" : ""), 0, 6, 14, true);
            Txt(row, d.Ready ? d.pct.ToString("0.#") + "%" : "—", 88, 6, 14);
            Txt(row, d.Ready ? Size(d.free) : "Unavailable", 173, 6, 14);
            Txt(row, Busy(a), 285, 6, 14, true).Foreground = Accent(2);
            Add(row,
                new Border { Width = Math.Max(0, a.active) * .79, Height = 5, Background = Accent(2),
                             CornerRadius = new CornerRadius(3) },
                345, 14);
            Txt(row, Speed(a, true), 452, 6, 14);
            Txt(row, Speed(a, false), 587, 6, 14);
        }
    }
    void AllDrives()
    {
        if (grid != null)
        {
            grid.Activate();
            return;
        }
        var dock = new DockPanel { Margin = new Thickness(22) };
        var w = Panel(794, Math.Min(PointerScreen().height - 30, 820), dock);
        grid = w;
        w.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        var h = new Canvas { Height = 108 };
        DockPanel.SetDock(h, Dock.Top);
        dock.Children.Add(h);
        Txt(h, "Storage", 0, 0, 23, true);
        Txt(h, "Active = time servicing I/O, not space consumed. Pool volumes are virtual.", 0, 43, 13);
        Add(h,
            Btn("Sort by activity / pins",
                () =>
                {
                    busiest = !busiest;
                    FillGrid();
                }),
            450, 0);
        Add(h, Btn("Pin", PinMenu), 610, 0);
        Add(h, Btn("Close", w.Close), 670, 0);
        int j = 0;
        foreach (var t in new[] { "Drive", "Full", "Free", "Active time", "Read", "Write" })
            Txt(h, t, new[] { 0, 88, 173, 285, 452, 587 }[j++], 80, 13, true).Foreground = Accent(0);
        gridRows = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left };
        dock.Children.Add(
            new ScrollViewer { Content = gridRows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        FillGrid();
        w.Closed += (a, e) => grid = null;
        w.Show();
    }
}
