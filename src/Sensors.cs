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
    bool sensorTile;
    int rank;
    bool noNV = Environment.GetEnvironmentVariable("NYXPULSE_GENERIC") == "1";
    double fallback = -1, watts = -1;
    string cpuPower = "—", fan = "—";
    [DllImport(NV)]
    static extern int nvmlDeviceGetPowerUsage(IntPtr dev, out uint mw);
    void OptionalTools()
    {
        AddLocalTools();
        MenuItem("Hardware health & local compute", () => ReportPanel("Hardware & compute", Health.Report));
        MenuItem("Network by application", () => ReportPanel("Application traffic", Links.Report, true));
        MenuItem("Test connection · gateway + 1.1.1.1", () => ReportPanel("Connection quality", Links.Quality));
    }
    static string Thermal()
    {
        string temp = Health.CpuTemp(), power = "—", rpm = "—";
        foreach (var ns in new[] { @"root\LibreHardwareMonitor", @"root\OpenHardwareMonitor" })
            try
            {
                using (var q = new System.Management.ManagementObjectSearcher(
                           ns, "SELECT Name,Value,Identifier,SensorType FROM Sensor WHERE SensorType='Power' OR " +
                                   "SensorType='Fan'")) using (var rows =
                                                                   Results(q)) foreach (System.Management.ManagementObject
                                                                                         obj in rows) using (obj)
                {
                    string id = Convert.ToString(obj["Identifier"]).ToLowerInvariant(),
                           label = Convert.ToString(obj["Name"]).ToLowerInvariant();
                    if (obj["Value"] == null)
                        continue;
                    double val = Convert.ToDouble(obj["Value"]);
                    if (val < 0)
                        continue;
                    if (id.Contains("cpu") && label.Contains("package") &&
                        Convert.ToString(obj["SensorType"]) == "Power")
                        power = val.ToString("0.#") + " W";
                    if (label.Contains("cpu") && Convert.ToString(obj["SensorType"]) == "Fan")
                        rpm = val.ToString("0") + " rpm";
                }
            }
            catch (Exception)
            {
            }
        return "T|" + temp + "|" + power + "|" + rpm;
    }
    void Sensors(Canvas c)
    {
        var cpu = Txt(c, "", 20, 54, 15, true);
        var gpu = Txt(c, "", 20, 88, 15, true);
        var fans = Txt(c, "", 20, 122, 14);
        Txt(c, "—   Sensor unavailable", 20, 151, 12).Opacity = .75;
        Action a = () =>
        {
            cpu.Text = "CPU      " + cpuTemp + "     ·     Package  " + cpuPower;
            gpu.Text = "GPU      " + (r[3].sub.Contains("°") ? r[3].sub : "—") + "     ·     Board  " +
                       (watts < 0 ? "—" : watts.ToString("0") + " W");
            fans.Text = "CPU fan     " + fan;
        };
        updates.Add(a);
        a();
    }
    static Dictionary<string, double> EngineRates()
    {
        var groups = new Dictionary<string, double>();
        using (var search = new System.Management.ManagementObjectSearcher(
                   "SELECT Name,UtilizationPercentage FROM " + "Win32_PerfFormattedData_" +
                   "GPUPerformanceCounters_GPUEngine")) using (var rows =
                                                                   Results(search)) foreach (System.Management
                                                                                              .ManagementObject item in
                                                                                                  rows) using (item)
        {
            string key = Convert.ToString(item["Name"]);
            if (item["UtilizationPercentage"] == null)
                continue;
            groups[key] = Math.Min(100, Convert.ToDouble(item["UtilizationPercentage"]));
        }
        return groups;
    }
    void PortableSensors()
    {
        if (device == IntPtr.Zero)
        {
            watts = -1;
            if (engineReads.Expire(SensorNow)) fallback = -1;
            if (SampleDue(tick-1,3,powerSaver))
            {
                long token = engineReads.Begin(SensorNow);
                if (token == 0) return;
                Task.Run(() =>
                         {
                             double load = -1;
                             try
                             {
                                 var items = EngineRates();
                                 load = items
                                            .GroupBy(p => System.Text.RegularExpressions.Regex.Replace(
                                                         p.Key, "^pid_[0-9]+_", ""))
                                            .Select(g => Math.Min(100, g.Sum(x => x.Value)))
                                            .DefaultIfEmpty(-1)
                                            .Max();
                             }
                             catch (Exception)
                             {
                             }
                             Dispatcher.BeginInvoke(new Action(() =>
                                                               {
                                                                   if (engineReads.Finish(token,SensorNow))
                                                                       fallback = load;
                                                               }));
                         });
            }
        }
    }
    void Rankings()
    {
        if (rankReads.Expire(SensorNow)) topCPU = "Unavailable";
        if (quiet || !SampleDue(tick-1,3,powerSaver) || !desktop) return;
        long token = rankReads.Begin(SensorNow);
        if (token == 0) return;
        int k = rank;
        Task.Run(
            () =>
            {
                string display = "Unavailable";
                try
                {
                    if (k == 2)
                    {
                        var names = EngineRates()
                                        .Where(x => x.Key.StartsWith("pid_"))
                                        .GroupBy(x => int.Parse(x.Key.Split('_')[1]))
                                        .Select(g => new { pid = g.Key, load = g.Max(i => i.Value) })
                                        .Where(x => x.load > 0)
                                        .OrderByDescending(x => x.load)
                                        .Take(5);
                        var items = new List<string>();
                        foreach (var x in names)
                            try
                            {
                                using (var p = Process.GetProcessById(x.pid))
                                    items.Add(p.ProcessName + "    " + x.load + "%");
                            }
                            catch (Exception)
                            {
                            }
                        display = items.Count > 0 ? string.Join("\n", items) : "No active GPU engine reported";
                    }
                    else
                    {
                        string field = new[] { "PercentProcessorTime", "WorkingSet", "", "IODataBytesPersec" }[k];
                        var results = new List<Tuple<string, double>>();
                        using (var q = new System.Management.ManagementObjectSearcher(
                                   "SELECT Name,IDProcess," + field +
                                   (" FROM " + "Win32_PerfFormattedData_PerfProc_" +
                                    "Process"))) using (var rows = Results(q)) foreach (System.Management.ManagementObject
                                                                                         obj in rows) using (obj)
                        {
                            if (Convert.ToInt32(obj["IDProcess"]) == 0 || obj[field] == null)
                                continue;
                            results.Add(Tuple.Create(Convert.ToString(obj["Name"]), Convert.ToDouble(obj[field])));
                        }
                        display = string.Join(
                            "\n",
                            results.OrderByDescending(x => x.Item2)
                                .Take(5)
                                .Select(x => x.Item1.Substring(0, Math.Min(x.Item1.Length, 22)) + "    " +
                                             (k == 0 ? (x.Item2 / Environment.ProcessorCount).ToString("0.#") + "%"
                                                     : Transfer((long)x.Item2) + (k == 3 ? "/s" : ""))));
                    }
                }
                catch (Exception)
                {
                }
                Dispatcher.BeginInvoke(new Action(() =>
                                                  {
                                                      if (rankReads.Finish(token,SensorNow) && rank == k)
                                                          topCPU = display;
                                                  }));
            });
    }
    bool checkingPrefs, checkedSettings;
    void CheckBuild()
    {
        if (tick == 2)
        {
            Point target;
            var gesture = new CardGesture(new Point(10, 20), new Point(200, 100));
            if (gesture.Move(new Point(10, 20), false, out target) || !gesture.IsClick(true) || gesture.IsClick(false) ||
                gesture.Move(new Point(110, 170), true, out target) ||
                !gesture.Move(new Point(110, 170), false, out target) || target != new Point(300, 250) ||
                !gesture.Move(new Point(10, 20), false, out target) || gesture.IsClick(true))
                throw new InvalidOperationException("Click, cancel, locked or drag input");
            for (int n = 0; n < designs.Length; n++)
            {
                meterChoices[AllMeters].DropDownItems[n].PerformClick();
                if (meterStyles.Values.Any(x => x != n) || meterChanges.Count != 4)
                    throw new InvalidOperationException("All meter styles");
            }
            SelectMeterMenu(0);
            cardDesign.DropDownItems[1].PerformClick();
            cardDesign.Available = false;
            meterChoices[1].DropDownItems[0].PerformClick();
            meterChoices[3].DropDownItems[2].PerformClick();
            meterChoices[4].DropDownItems[3].PerformClick();
            var mixed = new[] { 1, 0, 2, 3 };
            if (!meterIds.Select(id => meterStyles[id]).SequenceEqual(mixed) ||
                meterChoices[AllMeters].DropDownItems.Cast<F.ToolStripMenuItem>().Any(x => x.Checked) ||
                meterIds.Any(id => !((F.ToolStripMenuItem)meterChoices[id].DropDownItems[meterStyles[id]]).Checked))
                throw new InvalidOperationException("Independent meter styles");
            Atomic(MeterFile, new[] { "2" });
            if (ReadMeterStyles().Values.Any(x => x != 2)) throw new InvalidDataException("Legacy meter format");
            Atomic(MeterFile,meterIds.Select(id=>meterStyles[id].ToString()).ToArray());
            var saved = ReadMeterStyles();
            if (!meterIds.Select(id => saved[id]).SequenceEqual(mixed))
                throw new InvalidDataException("Mixed meter styles");
            Atomic(MeterFile, new[] { "0", "bad", "9", "1" });
            saved = ReadMeterStyles();
            if (!meterIds.Select(id => saved[id]).SequenceEqual(mixed))
                throw new InvalidDataException("Meter backup");
            meterStyleChanged = true;
            Atomic(MeterFile,meterIds.Select(id=>meterStyles[id].ToString()).ToArray());
            Console.WriteLine("Click, cancel, drag, lock, independent and shared styles, migration and recovery passed");
            if (!StartupMatches("\"" + Exe + "\"", Exe) || StartupMatches(Exe + ".old", Exe))
                throw new InvalidDataException("Startup path");
            CheckProbes();
            CheckMonitorRetry();
            Nas.Check();
            CheckUsagePipe();
            CheckIntegrationPage();
            CheckConnectionPrivacy();
            CheckScreens();
            CheckVisualModes();
            CheckLayouts();
            CheckGlass();
            CheckPreferences();
            CheckOrder();
            CheckQuality();
            CheckTraffic();
            CheckCapacity();
            CheckLog();
            CheckAlerts();
            CheckInsights();
            checkingPrefs = true;
            try
            {
                theme = 1;
                Save();
                theme = 2;
                Save();
                File.WriteAllText(LayoutPath,"broken");
                File.WriteAllText(SettingsPath,"broken");
                var priorSettings=ReadJson<Preferences>(SettingsPath,ValidPreferences);
                if (priorSettings==null || priorSettings.meters["cpu"]!=designs[mixed[0]])
                    throw new InvalidDataException("Settings backup");
                RestorePreferences(priorSettings);
                positions[0]=new Anchor { x=900 };
                if (!LoadPrefs() || positions[0]!=null || theme!=1)
                    throw new InvalidDataException("Profile backup");
                string prior = adapter;
                adapter = "Nyx Pulse unavailable adapter " + Guid.NewGuid().ToString("N");
                Network();
                if (active != "" || r[2].val >= 0 || r[6].val >= 0)
                    throw new InvalidDataException("Disconnected adapter");
                adapter = prior;
                Console.WriteLine("Options, layout reset and adapter selection passed");
                theme = 0;
                LoadPrefs();
                if (theme != 1)
                    throw new InvalidDataException("Backup");
                theme = 0;
                File.WriteAllLines(HistoryFile,
                                   new[] { "invalid,20,40,0,-1,-1,-1,0", DateTime.UtcNow.AddMinutes(-2).Ticks + (",20,40,0,-1,-1,-1," + "0") });
                int before = archive.Count;
                LoadHistory();
                if (archive.Count != before + 1)
                    throw new InvalidDataException("History");
                archive.Clear();
                checkedSettings = true;
                Console.WriteLine("Settings recovery + history reload passed");
            }
            finally
            {
                checkingPrefs = false;
            }
        }
        if (tick == 3)
        {
            mask |= ClockMask | QualityMask;
            monitorMask = (1 << monitors.Count) - 1;
            sensorTile = true;
            top = true;
            free = true;
            Apply();
        }
        if (tick == 5)
        {
            if (tiles.Count != 10 + monitors.Count || !tiles.ContainsKey(ClockId))
                throw new InvalidOperationException("Detached layout");
            SelectMeterMenu(1);
            cardDesign.DropDownItems[2].PerformClick();
            cardDesign.Available = false;
            if (meterStyles[0] != 1 || meterStyles[1] != 2 ||
                !((Canvas)tiles[1].Content).Children.OfType<PercentDial>().Any())
                throw new InvalidOperationException("Detached RAM design");
            meterChoices[1].DropDownItems[0].PerformClick();
            if (((Canvas)tiles[1].Content).Children.OfType<PercentDial>().Any())
                throw new InvalidOperationException("Detached RAM graph");
            locked = true;
            through = true;
            SetPass(tiles[0]);
            through = false;
            free = false;
            compact = true;
            Apply();
        }
        if (tick == 7)
        {
            CheckOnyx();
            CheckHiddenGallery();
            theme = 1;
            Layout();
            Settings();
            var originalSettings = settingsWindow;
            Settings();
            if (settingsWindow == null || originalSettings != settingsWindow)
                throw new InvalidOperationException("Duplicate settings");
        }
        if (tick == 9)
        {
            foreach (Window x in Application.Current.Windows.Cast<Window>().Where(x => x != this).ToList())
                x.Close();
            theme = 2;
            Layout();
        }
        if (tick == 10)
        {
            if (ReadMonitorMask(new string[21]) != 0 || monitors.Any(m => m.read != null && m.data != null))
                throw new InvalidOperationException("Unexpected monitor data");
            var before = CaptureProfile(false);
            var cards = board.Children.OfType<Canvas>().ToArray();
            var firstCard = cards.First(c=>(int)c.Tag==ClockId);
            var target = cards.First(c=>(int)c.Tag==QualityId);
            ShowDropTarget(firstCard,new Point(100,Canvas.GetTop(target)+120));
            if (dropTarget!=QualityId || !dropAfter) throw new InvalidDataException("Zoomed drop");
            ClearDrop();
            cardOrder = InsertCard(cardOrder,ClockId,QualityId,true);
            var moved = DecodeJson<ProfileData>(EncodeJson(CaptureProfile(false)));
            cardOrder=DefaultOrder;
            RestoreProfile(moved,false);
            if (Array.IndexOf(cardOrder,ClockId)!=Array.IndexOf(cardOrder,QualityId)+1)
                throw new InvalidDataException("Order restore");
            foreach (int length in new[]{21,25,26,27,29})
            {
                var lines=Enumerable.Repeat("NaN|0|1",length).ToArray();
                var basic=new[]{"0","63","3","False","True","150","20","Auto","False","C:","False","False","True"};
                Array.Copy(basic,lines,basic.Length);
                if (length>=25) lines[length-1]="3";
                if (length==29)
                {
                    lines[1]="255";
                    lines[27]=string.Join("|",InsertCard(DefaultOrder,10,ClockId,false).Take(14));
                }
                var old=LegacyLayout(lines);
                if (!ValidProfile(old) || !old.visible.Contains("cpu") ||
                    (length==29 && (old.order[0]!=keys[10] || old.order.Length!=SlotCount)) ||
                    old.visible.Contains("internetQuality")!=(length==29) || old.visible.Contains("compute")!=(length>=25))
                    throw new InvalidDataException("Legacy layout "+length);
            }
            RestoreProfile(before,false);
            Gallery();
        }
        if (tick == 11)
        {
            if (gallery != null) gallery.Close();
            Quick(2);
        }
        if (tick == 12 && quick != null)
            quick.Close();
        if (tick == 12)
            Quick(7);
        if (tick == 13)
        {
            if (quick != null) quick.Close();
            OpenMonitor(0);
            monitors[0].window.Close();
            Console.WriteLine("Monitor visibility, gallery and profile round-trip passed");
        }
        if (tick == 14)
        {
            bool ok =
                checkedSettings && r[0].val >= 0 && r[1].val >= 0 && board.Children.Count == 10 + monitors.Count && archive.Count >= 10;
            Console.WriteLine("Layout, sensors and history: " + ok);
            Console.WriteLine("GPU provider: " +
                              (device != IntPtr.Zero ? "NVML"
                               : fallback >= 0       ? "Windows"
                                                     : "Unavailable") +
                              "; power sensor: " + (watts >= 0) + "; CPU temperature sensor: " + (cpuTemp != "—"));
            Environment.ExitCode = ok ? 0 : 1;
            try
            {
                Directory.Delete(Home, true);
            }
            catch (IOException)
            {
            }
            Close();
        }
    }
}