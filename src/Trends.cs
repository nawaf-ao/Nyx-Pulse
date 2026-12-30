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

    [DllImport("shell32.dll")]
    static extern int SHQueryUserNotificationState(out int state);
    class Frame
    {
        public DateTime at;
        public double[] data;
    }
    Queue<Frame> archive = new Queue<Frame>();
    Window trends;
    Action renderTrend;
    string cpuTemp = "—";
    List<string> notes = new List<string>();
    Dictionary<string, DateTime> since = new Dictionary<string, DateTime>();
    HashSet<string> sent = new HashSet<string>();
    sealed class HeldAlert
    {
        public string message;
        public DateTime started;
    }
    readonly List<HeldAlert> held = new List<HeldAlert>();
    DateTime lastAlert;
    Func<bool> canNotify;
    Action<string, string> notifier;

    void Observe(string message, bool condition, int seconds) { Observe(message, condition, seconds, DateTime.UtcNow); }
    void Observe(string message, bool condition, int seconds, DateTime now)
    {
        if (!condition)
        {
            since.Remove(message);
            sent.Remove(message);
            return;
        }
        if (!since.ContainsKey(message))
            since[message] = now;
        if ((now - since[message]).TotalSeconds < seconds || !sent.Add(message))
            return;
        Note(message);
        if (!held.Any(h => h.message == message))
            held.Add(new HeldAlert { message = message, started = since[message] });
    }
    void Note(string message)
    {
        notes.Insert(0, DateTime.Now.ToString("HH:mm") + "    " + message);
        if (notes.Count > 40)
            notes.RemoveAt(40);
    }

    bool CanNotify()
    {
        // 1 locked or away, 2 and 3 full screen, 4 presenting. Windows would hide the alert.
        int state;
        return !test && !quiet && (SHQueryUserNotificationState(out state) != 0 || state < 1 || state > 4);
    }
    // Leaves time to read the previous alert.
    bool AlertReady(DateTime now)
    {
        return CanSend(now.Ticks,lastAlert.Ticks,rules.snoozeUntil,rules.spacing) && canNotify();
    }
    void SendAlert(string title, string text, DateTime now)
    {
        lastAlert = now;
        notifier(title, text);
    }
    // Alerts raised while Windows would hide them are kept, even if the problem ends first.
    void DeliverAlerts(DateTime now)
    {
        if (held.Count == 0 || !AlertReady(now)) return;
        var ready = held.ToArray();
        held.Clear();
        if (ready.Length == 1)
        {
            var at = ready[0].started.ToLocalTime();
            SendAlert(ready[0].message, "Started " + (at.Date == DateTime.Today ? "at " : at.ToString("ddd 'at' ")) + at.ToString("h:mm tt") +
                (since.ContainsKey(ready[0].message) ? "." : ". It has ended."), now);
            return;
        }
        var lines = ready.Take(3).Select(h => h.message + (since.ContainsKey(h.message) ? "" : " (ended)")).ToList();
        if (ready.Length > 3) lines.Add((ready.Length - 3) + " more in History & insights");
        SendAlert(ready.Length + " alerts", string.Join("\n", lines), now);
    }
    void ShowAlert(string title, string text)
    {
        Log.Write("INFO", "alert", title);
        if (title.Length > 63) title = title.Substring(0, 62) + "…";
        if (text.Length > 250) text = text.Substring(0, 249) + "…";
        var icon = icons.FirstOrDefault(x => x.Visible);
        if (icon != null)
        {
            icon.ShowBalloonTip(10000, title, text, F.ToolTipIcon.Info);
            return;
        }
        // Tray indicators are off. Windows needs an icon to own the alert, so show one briefly.
        var brief = new F.NotifyIcon { Icon = D.SystemIcons.Information, Text = "Nyx Pulse", Visible = true };
        brief.ShowBalloonTip(10000, title, text, F.ToolTipIcon.Info);
        var end = new DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
        EventHandler remove = null;
        remove = (s, e) => { end.Stop(); end.Tick -= remove; Closed -= remove; brief.Dispose(); };
        end.Tick += remove;
        Closed += remove;
        end.Start();
    }

    void CheckAlerts()
    {
        var shown = new List<string>();
        bool ready = true;
        var clock = DateTime.UtcNow;
        var priorReady = canNotify;
        var priorNotifier = notifier;
        var priorNotes = notes.ToArray();
        held.Clear();
        canNotify = () => ready;
        notifier = (title, text) => shown.Add(title + " | " + text);
        Action<int, string[]> run = (seconds, active) =>
        {
            for (int n = 0; n < seconds; n++)
            {
                clock = clock.AddSeconds(1);
                foreach (var name in new[] { "check A", "check B", "check C", "check D" })
                    Observe(name, active.Contains(name), 30, clock);
                DeliverAlerts(clock);
            }
        };
        Action<string, string[]> expect = (reason, parts) =>
        {
            if (shown.Count != (parts.Length == 0 ? 0 : 1) || parts.Any(x => !shown[0].Contains(x)))
                throw new InvalidOperationException("Alerts, " + reason + ": " + string.Join(" / ", shown));
            shown.Clear();
        };
        var none = new string[0];
        run(20, new[] { "check A" });
        run(5, none);
        expect("short problem", none);
        run(90, new[] { "check A" });
        expect("single alert", new[] { "check A | Started at " });
        ready = false;
        run(5, none);
        run(40, new[] { "check A" });
        run(5, none);
        run(40, new[] { "check A" });
        run(5, none);
        expect("full screen", none);
        ready = true;
        run(30, none);
        expect("ended during full screen", new[] { "check A | ", "It has ended." });
        ready = false;
        run(40, new[] { "check A", "check B", "check C", "check D" });
        ready = true;
        run(30, new[] { "check B" });
        expect("several", new[] { "4 alerts | ", "check A (ended)\ncheck B\n", "1 more" });
        run(5, none);
        lastAlert = clock;
        held.Add(new HeldAlert { message = "check B", started = clock });
        run(8, none);
        expect("spacing", none);
        run(4, none);
        expect("after spacing", new[] { "check B | " });
        canNotify = priorReady;
        notifier = priorNotifier;
        held.Clear();
        lastAlert = DateTime.MinValue;
        notes = priorNotes.ToList();
        Console.WriteLine("Alerts: short, single, held in full screen, ended, combined and spaced passed");
    }
    void Record()
    {
        var now = DateTime.UtcNow;
        var frame = new Frame { at = now, data = r.Select(d => d.val).ToArray() };
        archive.Enqueue(frame);
        Persist();
        while (archive.Count > 0 && (now - archive.Peek().at).TotalDays >= 1)
            archive.Dequeue();
        if (renderTrend != null && tick % 3 == 0)
            renderTrend();
        ObserveLoad("CPU",r[0].val,rules.cpu);
        ObserveLoad("Memory",r[1].val,rules.ram);
        ObserveLoad("Video memory",r[4].val,rules.vram);
        Observe("Network adapter offline", rules.network && active == "", 30);
        foreach (var d in disks.Where(x => x.Ready))
            Observe(d.id + " has under 5 GB free and is over 90% full", rules.storage && d.pct > 90 && d.free < 5000000000L, 60);
        DeliverAlerts(now);
        int state;
        bool silent = autoGame && !test && SHQueryUserNotificationState(out state) == 0 && state == 3;
        if (silent != quiet)
        {
            quiet = silent;
            timer.Interval = TimeSpan.FromSeconds(quiet ? 4 : 1);
            ShowLayout();
        }
        if (!quiet || tick % 3 == 0)
            PollDisk();
    }
    void History()
    {
        if (trends != null)
        {
            trends.Activate();
            return;
        }
        var canvas = new Canvas();
        var w = Panel(570, 595, canvas);
        w.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        trends = w;
        Txt(canvas, "History & insights", 22, 18, 22, true);
        Add(canvas, Btn("Close", w.Close), 475, 16);
        var metric = new ComboBox { ItemsSource = new[] { "CPU", "Memory", "Download", "GPU", "VRAM", "Upload" },
                                    SelectedIndex = 0, Width = 180, Padding = new Thickness(5) };
        var span = new ComboBox { ItemsSource = new[] { "1 minute", "15 minutes", "1 hour", "24 hours" },
                                  SelectedIndex = 0, Width = 160, Padding = new Thickness(5) };
        Add(canvas, metric, 22, 65);
        Add(canvas, span, 218, 65);
        var graph = new Canvas { Width = 520, Height = 164, Background = B(theme == 1 ? "#11000000" : "#0EFFFFFF") };
        Add(canvas, graph, 22, 147);
        var summary = Txt(canvas, "", 22, 109, 14, true);
        var hint = Txt(canvas, "", 22, 320, 12);
        Txt(canvas, "Insights", 22, 360, 17, true);
        var alerts = new TextBlock { TextWrapping = TextWrapping.Wrap, LineHeight = 24, Foreground = ink };
        Add(canvas,
            new ScrollViewer { Content = alerts, Width = 520, Height = 160,
                               VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
            22, 397);
        renderTrend = () =>
        {
            int id = new[] { 0, 1, 2, 3, 4, 6 }[metric.SelectedIndex];
            double range = new[] { 60, 900, 3600, 86400 }[span.SelectedIndex];
            var at = DateTime.UtcNow;
            var values = archive.Where(f => (at - f.at).TotalSeconds <= range && f.data[id] >= 0).ToList();
            graph.Children.Clear();
            if (values.Count > 0)
            {
                var brush = Accent(id);
                double peak = values.Max(f => f.data[id]), max = id == 2 || id == 6 ? Math.Max(1, peak) : 100;
                Func<double, string> fmt = n => id == 2 || id == 6 ? Transfer((long)n) + "/s" : n.ToString("0.#") + "%";
                summary.Text = "Average  " + fmt(values.Average(f => f.data[id])) + "     ·     Peak  " + fmt(peak);
                hint.Text = "History   ·   " + values.Count + " readings since " +
                            values[0].at.ToLocalTime().ToString("HH:mm:ss") + "   ·   Empty areas have no data";
                foreach (var chunk in values.GroupBy(f => (int)((at - f.at).TotalSeconds * 259 / range)))
                {
                    double y = chunk.Max(f => f.data[id]);
                    Add(graph,
                        new Border { Background = brush, Width = Math.Max(2, 510 / range), Height = 1 + 159 * y / max },
                        516 - 2 * chunk.Key, 162 - 159 * y / max);
                }
            }
            else
            {
                summary.Text = "Waiting for readings";
                hint.Text = "";
            }
            alerts.Text = string.Join("\n", new[] { Threat() }
                                                .Where(z => z != "")
                                                .Concat(notes)
                                                .DefaultIfEmpty("No sustained alerts this session."));
        };
        metric.SelectionChanged += (a, e) => renderTrend();
        span.SelectionChanged += (a, e) => renderTrend();
        w.Closed += (a, e) =>
        {
            trends = null;
            renderTrend = null;
        };
        renderTrend();
        w.Show();
    }
    void ReportPanel(string title, Func<string> get, bool apps = false)
    {
        var c = new Canvas();
        var w = Panel(530, Math.Min(580, PointerScreen().height - 30), c);
        w.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Txt(c, title, 20, 20, 21, true);
        Add(c, Btn("Close", w.Close), 431, 16);
        var t = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 14, LineHeight = 25, Foreground = ink };
        Add(c,
            new ScrollViewer { Content = t, Width = 479, Height = w.Height - 139,
                               VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
            20, 65);
        bool busy = false;
        Action refresh = () =>
        {
            if (busy)
                return;
            busy = true;
            t.Text = "Checking…";
            Task.Run(() =>
                     {
                         string result;
                         try
                         {
                             result = get();
                         }
                         catch (Exception)
                         {
                             result = "Source not available.";
                         }
                         Dispatcher.BeginInvoke(new Action(() =>
                                                           {
                                                               busy = false;
                                                               t.Text = result;
                                                           }));
                     });
        };
        Add(c, Btn("Refresh", refresh), 20, w.Height - 60);
        if (apps)
            Add(c,
                Btn("Open Resource Monitor",
                    () => Process.Start(System.IO.Path.Combine(Environment.SystemDirectory, "resmon.exe"))),
                132, w.Height - 60);
        w.Show();
        refresh();
    }
    void MainMenu()
    {
        MenuItem("All drives · activity & space", AllDrives);
        MenuItem("History & insights", History);
        MenuItem("Why is my PC slow?", Diagnose);
        MenuItem("Separate / group widgets", () =>
                                             {
                                                 free = !free;
                                                 Apply();
                                             });
        var layouts = new F.ToolStripMenuItem("Profiles");
        for (int i = 0; i < modes.Length; i++)
        {
            int n = i;
            layouts.DropDownItems.Add(modes[n], null, (a, e) => SwitchProfile(n));
        }
        menu.Items.Add(layouts);
        OptionalTools();
    }
}