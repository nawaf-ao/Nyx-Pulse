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

using Microsoft.Win32;
using System.Windows.Interop;
[assembly:System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]
[assembly:System.Reflection.AssemblyTitle("Nyx Pulse")]
[assembly:System.Reflection.AssemblyProduct("Nyx Pulse")]
[assembly:System.Reflection.AssemblyVersion("0.9.0.0")]
[assembly:System.Reflection.AssemblyInformationalVersion("0.9.0-rc.1" + Pulse.BuildSuffix)]
[assembly:DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
partial class Pulse
{
    bool locked, through, magnet = true, motion = true, remember, compact;
    double[] opacity = Enumerable.Repeat(1d, SlotCount).ToArray();
    int tintIndex;
    static string Home = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppId);
    static string OptionsFile = System.IO.Path.Combine(Home, "options.txt"),
                  HistoryFile = System.IO.Path.Combine(Home, "history.csv");
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    static string Exe
    {
        get {
            return System.Reflection.Assembly.GetExecutingAssembly().Location;
        }
    }
    static int Install()
    {
        // Keep the legacy switch explanatory. Never auto-launch a nearby, unverified installer.
        MessageBox.Show("For a per-user installation, exit Pulse and open Nyx Pulse Setup from a verified public release. You can also run the portable app directly.",
                        "Nyx Pulse Setup",MessageBoxButton.OK,MessageBoxImage.Information);
        return 2;
    }
    static void Atomic(string path, string[] data)
    {
        Directory.CreateDirectory(Home);
        File.WriteAllLines(path + ".new", data);
        if (File.Exists(path))
            File.Replace(path + ".new", path, path + ".bak");
        else
            File.Move(path + ".new", path);
    }
    string[] ReadOptions()
    {
        foreach (var path in new[] { OptionsFile, OptionsFile + ".bak" })
            try
            {
                if (!File.Exists(path) || new FileInfo(path).Length > 4096)
                    continue;
                var a = File.ReadAllLines(path);
                if ((a.Length == 10 || a.Length == 11) &&
                    a.Take(6).Concat(a.Skip(8).Take(1)).Concat(a.Skip(10)).All(x => x == "True" || x == "False"))
                    return a;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        return new string[0];
    }

    void LoadOptions()
    {
        if (test && !checkingPrefs)
            return;
        try
        {
            var a = ReadOptions();
            if (a.Length == 10 || a.Length == 11)
            {
                rememberTraffic = a.Length == 11 && a[10] == "True";
                locked = a[0] == "True";
                through = a[1] == "True";
                magnet = a[2] == "True";
                motion = a[3] == "True";
                remember = a[4] == "True";
                compact = a[5] == "True";
                int i;
                if (int.TryParse(a[6], out i) && i >= 0 && i <= 6)
                    tintIndex = i;
                var o = a[7].Split(';');
                for (int j = 0; j < Math.Min(o.Length, SlotCount); j++)
                {
                    double n;
                    if (double.TryParse(o[j], out n) && n >= .45 && n <= 1)
                        opacity[j] = n;
                }
                sensorTile = a[8] == "True";
                if (int.TryParse(a[9], out i) && i >= 0 && i < 4)
                    rank = i;
            }
        }
        catch (Exception)
        {
        }
    }
    DateTime lastWrite;
    int flushing;
    void Persist()
    {
        if (!remember || (test && !checkingPrefs) || flushing != 0 || (DateTime.UtcNow - lastWrite).TotalMinutes < 1)
            return;
        lastWrite = DateTime.UtcNow;
        var copy = archive.ToArray();
        flushing = 1;
        Task.Run(() =>
                 {
                     try
                     {
                         var minutes =
                             copy.GroupBy(f => f.at.Ticks / TimeSpan.TicksPerMinute)
                                 .Select(
                                     g => g.First().at.Ticks + "," +
                                          string.Join(",", Enumerable.Range(0, 7).Select(
                                                               i => g.Select(f => f.data[i])
                                                                        .Where(n => n >= 0)
                                                                        .DefaultIfEmpty(-1)
                                                                        .Average()
                                                                        .ToString("R", CultureInfo.InvariantCulture))))
                                 .ToArray();
                         lock (historyLock)
                         {
                             if (remember)
                                 Atomic(HistoryFile, minutes);
                         }
                     }
                     catch (Exception e) { Log.Fail("history", e); }
                     finally
                     {
                         Interlocked.Exchange(ref flushing, 0);
                     }
                 });
    }
    object historyLock = new object();
    void LoadHistory()
    {
        try
        {
            if (!File.Exists(HistoryFile) || new FileInfo(HistoryFile).Length > 600000)
                return;
            foreach (var row in File.ReadLines(HistoryFile).Take(1441))
            {
                var a = row.Split(',');
                if (a.Length != 8)
                    continue;
                long ticks;
                if (!long.TryParse(a[0], out ticks) || ticks < 0 || ticks > DateTime.MaxValue.Ticks)
                    continue;
                var date = new DateTime(ticks, DateTimeKind.Utc);
                if (date < DateTime.UtcNow.AddDays(-1) || date > DateTime.UtcNow)
                    continue;
                var vals = new double[7];
                if (Enumerable.Range(0, 7).All(i => double.TryParse(a[i + 1], NumberStyles.Float,
                    CultureInfo.InvariantCulture, out vals[i]) && vals[i] >= -1 && vals[i] < 1e15))
                    archive.Enqueue(new Frame { at = date, data = vals });
            }
        }
        catch (Exception)
        {
            archive.Clear();
        }
    }
    void Export(bool import)
    {
        try
        {
            if (import)
            {
                var d = new OpenFileDialog { Filter = "Pulse layout|*.pulse" };
                if (d.ShowDialog() != true)
                    return;
                if (new FileInfo(d.FileName).Length > MaxSettingsBytes) throw new InvalidDataException();
                var text=File.ReadAllText(d.FileName);
                ProfileData incoming;
                if (text.StartsWith("Pulse layout ",StringComparison.Ordinal))
                {
                    var a=File.ReadAllLines(d.FileName);
                    if (!((a.Length==22 && a[0]=="Pulse layout 1") || (a.Length==26 && a[0]=="Pulse layout 2") ||
                          (a.Length==27 && a[0]=="Pulse layout 3") || (a.Length==28 && a[0]=="Pulse layout 4") ||
                          (a.Length==30 && a[0]=="Pulse layout 5"))) throw new InvalidDataException();
                    incoming=LegacyLayout(a.Skip(1).ToArray());
                }
                else incoming=DecodeJson<ProfileData>(text);
                if (incoming==null || !ValidProfile(incoming)) throw new InvalidDataException();
                RestoreProfile(incoming,true);
                Apply();
            }
            else
            {
                Save();
                var d = new SaveFileDialog { Filter = "Pulse layout|*.pulse", FileName = "My layout.pulse" };
                if (d.ShowDialog() != true)
                    return;
                File.WriteAllText(d.FileName,EncodeJson(CaptureProfile(true)));
            }
        }
        catch (Exception)
        {
            MessageBox.Show("Could not read or write the layout.");
        }
    }
    Window settingsWindow;
    static bool StartupMatches(string value, string path)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        string command = Environment.ExpandEnvironmentVariables(value.Trim());
        if (command.StartsWith("\"") && command.EndsWith("\"") && command.Length >= 2)
            command = command.Substring(1, command.Length - 2);
        return string.Equals(path, command, StringComparison.OrdinalIgnoreCase) && File.Exists(path);
    }
    void Settings() { OpenCenter(1); }
    [DllImport("user32.dll")]
    static extern int GetWindowLong(IntPtr h, int k);
    [DllImport("user32.dll")]
    static extern int SetWindowLong(IntPtr h, int k, int style);
    void SetPass(Window w)
    {
        var hwnd = new WindowInteropHelper(w).Handle;
        if (hwnd == IntPtr.Zero)
            return;
        // Skip Alt+Tab for desktop cards only. Dialogs retain normal window behavior.
        int flags = (GetWindowLong(hwnd, -20) | 0x80) & ~0x40000;
        SetWindowLong(hwnd, -20, through ? flags | 32 : flags & ~32);
    }
    bool wallpaperReading, wallpaperAgain, wallpaperDeferred;
    void DesktopPreference(object sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category != UserPreferenceCategory.Desktop && e.Category != UserPreferenceCategory.General &&
            e.Category != UserPreferenceCategory.Accessibility && e.Category != UserPreferenceCategory.Color) return;
        if (!Dispatcher.HasShutdownStarted) Dispatcher.BeginInvoke(new Action(() =>
        {
            QueueScreenChange();
            if(e.Category==UserPreferenceCategory.Accessibility || e.Category==UserPreferenceCategory.Color)
            {
                if(!movingCard) { Layout();ShowLayout(); }
                else wallpaperDeferred=true;
                return;
            }
            ReloadWallpaper();
        }));
    }
    void ReloadWallpaper()
    {
        if (!WallpaperNeeded) { UpdateWallpaperDemand(); return; }
        wallpaperRequested = true;
        if (wallpaperReading) { wallpaperAgain = true; return; }
        wallpaperReading = true;
        Task.Run(() =>
        {
            var picture = ReadWallpaper();
            if (Dispatcher.HasShutdownStarted) return;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                wallpaperReading = false;
                if (wallpaperAgain) { wallpaperAgain = false; ReloadWallpaper(); return; }
                if (movingCard) { wallpaperDeferred = true; return; }
                if (!WallpaperNeeded) { UpdateWallpaperDemand(); return; }
                wall = picture;
                Layout(); ShowLayout();
            }));
        });
    }
    void WatchDesktop()
    {
        if (!test) SystemEvents.UserPreferenceChanged += DesktopPreference;
        SystemEvents.DisplaySettingsChanged += Displays;
        SystemEvents.PowerModeChanged += Power;
    }
    void Displays(object sender, EventArgs e)
    {
        if (!Dispatcher.HasShutdownStarted) Dispatcher.BeginInvoke(new Action(QueueScreenChange));
    }
    void Power(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode==PowerModes.StatusChange || Dispatcher.HasShutdownStarted) return;
        bool suspend=e.Mode==PowerModes.Suspend;
        // Run before normal-priority callbacks queued by pre-sleep workers.
        Dispatcher.BeginInvoke(DispatcherPriority.Send,new Action(() =>
        {
            if (Dispatcher.HasShutdownStarted) return;
            RemotePower(suspend,SensorNow);
            if (suspend) return;
            QueueScreenChange();
            InvalidateProvider(monitors[0],false);
            InvalidateProvider(monitors[1],false);
            foreach(var slot in new[]{networkReads,counterReads,processReads,diskReads,rankReads,engineReads,localReads})
                slot.Invalidate();
            pending=false;
            ClearCounters();
            oldT=0;
            stamp=0;
            gpuGeneration++;
            device=IntPtr.Zero;
            since.Clear();
            diskGeneration++;
            rates=new Dictionary<string, Activity>();
            lastDisk=default(DateTime);
            fallback=watts=-1;
            foreach(var sample in r) sample.ResetHistory();
            Storage();
            Drives();
        }));
    }
    void ShutdownOptions()
    {
        if (!test) SystemEvents.UserPreferenceChanged -= DesktopPreference;
        SystemEvents.DisplaySettingsChanged -= Displays;
        SystemEvents.PowerModeChanged -= Power;
    }
}
