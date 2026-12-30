using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

partial class Pulse
{
    // A native driver or WMI provider can ignore cancellation. Run one short-lived
    // copy of this executable per sweep, with no windows, profiles or connectors.
    static string ReadVolume(string root)
    {
        var drive = new DriveInfo(root);
        var kind = drive.DriveType;
        if (kind != DriveType.Fixed && kind != DriveType.Removable) return "";
        if (!drive.IsReady && kind == DriveType.Removable) return "";
        long total = drive.TotalSize, free = drive.TotalFreeSpace;
        if (total <= 0 || free < 0 || free > total) throw new IOException();
        return root.Substring(0,2) + "|" + total + "|" + free;
    }
    static string[] CollectProbes(string[] roots, Func<string,string> readVolume, Func<string> readHeat, int budget)
    {
        var values = new string[roots.Length + 1];
        var workers = new List<Thread>();
        var clock = Stopwatch.StartNew();
        for (int i = 0; i < values.Length; i++)
        {
            int slot = i;
            // A blocked volume cannot consume the thread pool used by other volumes.
            var worker = new Thread(() =>
            {
                Thread.CurrentThread.CurrentCulture = CultureInfo.InvariantCulture;
                try { values[slot] = slot == roots.Length ? readHeat() : readVolume(roots[slot]); }
                catch (Exception) { /* missing sample, reported below */ }
            }) { IsBackground = true };
            workers.Add(worker);
            worker.Start();
        }
        var lines = new List<string>();
        for (int i = 0; i < workers.Count; i++)
        {
            bool finished = workers[i].Join(Math.Max(0, budget - (int)clock.ElapsedMilliseconds));
            string value = finished ? values[i] : null;
            if (value == null) value = i == roots.Length ? "T|missing" : roots[i].Substring(0,2) + "|missing";
            if (value != "") lines.Add(value);
        }
        return lines.ToArray();
    }
    static int ProbeMain()
    {
        try
        {
            var lines = CollectProbes(Environment.GetLogicalDrives(), ReadVolume, Thermal, 4500);
            using (var output = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)))
                foreach (var line in lines) output.WriteLine(line);
            return 0;
        }
        catch (Exception) { return 1; }
    }
    static string[] ProbeLines()
    {
        // Standalone test harnesses have a different entry point.
        if (System.Reflection.Assembly.GetExecutingAssembly().EntryPoint.DeclaringType != typeof(Pulse))
            return CollectProbes(Environment.GetLogicalDrives(), ReadVolume, Thermal, 4500);
        string response = RunProbe(false);
        if (response.Length > 4096) throw new InvalidDataException();
        return response.Split(new[] {'\r','\n'}, StringSplitOptions.RemoveEmptyEntries);
    }

    bool volumeScanFailed;
    void ApplyProbes(string[] lines)
    {
        var list = new List<Disk>();
        cpuTemp = cpuPower = fan = "—";
        bool gotHeat = false;
        foreach (var line in lines)
        {
            var parts = line.Split('|');
            if (parts.Length == 4 && parts[0] == "T")
            {
                cpuTemp = parts[1]; cpuPower = parts[2]; fan = parts[3];
                gotHeat = true;
            }
            if (parts[0].Length != 2 || parts[0][1] != ':') continue;
            long total, free;
            var volume = new Disk { id = parts[0] };
            if (parts.Length == 3 && long.TryParse(parts[1], out total) && long.TryParse(parts[2], out free) &&
                total > 0 && free >= 0 && free <= total)
            {
                volume.total = total;
                volume.free = free;
            }
            list.Add(volume);
        }
        volumeScanFailed = lines.Length == 0;
        if (volumeScanFailed)
            list = disks.Select(d => new Disk { id = d.id }).ToList();
        // An absent worker reply says nothing about the individual sensors.
        // Keep their outstanding errors open until a real sweep validates them.
        if (!volumeScanFailed)
        {
            if (gotHeat) Log.Ok("sensors.thermal");
            else Log.Fail("sensors.thermal", "No response within sampling window");
            if (list.All(d => d.Ready)) Log.Ok("drives.capacity");
            else Log.Fail("drives.capacity", "One or more volumes unavailable");
        }
        disks = list;
        SampleCapacity();
        SortDisks();
        page = Math.Min(page, Math.Max(0, (list.Count - 1) / 3));
        Storage();
        if (grid != null) FillGrid();
    }
    readonly ReadSlot localReads = new ReadSlot(10 * Stopwatch.Frequency);
    int sweepGeneration;
    void ExpireSweep(long now)
    {
        if (!localReads.Expire(now)) return;
        pending = false;
        if (sweepGeneration != diskGeneration) return;
        Log.Fail("sensors.probe","Worker deadline exceeded");
        ApplyProbes(new string[0]);
    }
    void Drives()
    {
        // A stuck process launch, pipe or teardown cannot permanently block
        // the sampler. Permit only one replacement, just like native reads.
        long startTime = SensorNow;
        ExpireSweep(startTime);
        long token = localReads.Begin(startTime);
        if (token == 0) return;
        pending = true;
        int generation = diskGeneration;
        sweepGeneration = generation;
        Task.Run(() =>
        {
            string[] lines;
            string error = null;
            try { lines = ProbeLines(); }
            catch (Exception ex) { error = Log.Describe(ex); lines = new string[0]; }
            if (Dispatcher.HasShutdownStarted) return;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                long now = SensorNow;
                ExpireSweep(now);
                if (!localReads.Finish(token,now)) return;
                pending = false;
                if (generation != diskGeneration) { Drives(); return; }
                if (lines.Length > 0) Log.Ok("sensors.probe");
                else Log.Fail("sensors.probe", error ?? "Empty worker reply");
                ApplyProbes(lines);
            }));
        });
    }

    static void CheckProbes()
    {
        long[] prior = { 2, 3, 4, 5 }, same = { 2, 3, 5, 6 }, valid = { 2, 10000003, 5, 6 };
        if (!HasActivityPair(valid,prior) || HasActivityPair(valid,null) || HasActivityPair(same,prior) ||
            HasActivityPair(new long[]{ 2, 10000003, 3, 6 },prior) ||
            HasActivityPair(new long[]{ 2, 130000003, 5, 6 },prior))
            throw new InvalidDataException("Invalid activity recovery");
        var sample = CollectProbes(new[]{"X:\\","Y:\\"}, path =>
        {
            if (path[0] == 'X') Thread.Sleep(1500);
            return path.Substring(0,2) + "|100|60";
        }, () => { Thread.Sleep(1500); return "T|50|1|2"; }, 350);
        if (!sample.SequenceEqual(new[]{"X:|missing","Y:|100|60","T|missing"}))
            throw new InvalidDataException("Late probe changed another reading");
        Console.WriteLine("Stalled drive and temperature isolated from healthy volumes");
    }
}
