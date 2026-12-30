using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

public static partial class Health
{
    static int LeadingNumber(string text)
    {
        int n;
        return text != null && int.TryParse(new string(text.TakeWhile(char.IsDigit).ToArray()), out n) ? n : -1;
    }
    static bool DiskWarning(Disk d)
    {
        return d.Status == "warning" || d.Status == "unhealthy" || d.Smart == "failure predicted" ||
               (d.Smart != null && d.Smart.StartsWith("warning")) || LeadingNumber(d.Wear) >= 100;
    }
    internal static Pulse.Snapshot DiskSnapshot()
    {
        var disks = ReadPhysical();
        if (disks.Count == 0)
            return new Pulse.Snapshot { status = "Unavailable", failed = true,
                foot = "Physical disk data unavailable", detail = "Windows did not return physical disk data." };
        var warnings = new HashSet<int>(disks.Where(p => DiskWarning(p.Value)).Select(p => p.Key));
        var flags = warnings.OrderBy(n=>n).Select(n=>"Disk "+n).ToArray();
        var heat = disks.Values.Max(d => LeadingNumber(d.Temp));
        var wear = disks.Values.Max(d => LeadingNumber(d.Wear));
        var smart = disks.Values.Count(d => d.Smart != null);
        var coverage = "SMART available on " + smart + " of " + disks.Count + " disks";
        var map = new Dictionary<int, List<string>>();
        Query(Storage, "SELECT DiskNumber,DriveLetter FROM MSFT_Partition", row =>
        {
            int id = Convert.ToInt32(row["DiskNumber"]);
            char letter = Convert.ToChar(row["DriveLetter"]);
            if (!char.IsLetter(letter)) return;
            if (!map.ContainsKey(id)) map[id] = new List<string>();
            map[id].Add(letter + ":");
        });
        var report = new StringBuilder(coverage);
        report.AppendLine().AppendLine("Wear is estimated endurance consumed. A dash means the driver did not report a value.");
        foreach (var pair in disks.OrderByDescending(p => DiskWarning(p.Value)))
        {
            var d = pair.Value;
            string letters = map.ContainsKey(pair.Key) ? "   " + string.Join(" ", map[pair.Key]) : "";
            report.AppendLine().Append("Disk " + pair.Key + letters + "    ·    " + d.Status + "    ·    " + (d.Temp ?? Missing));
            report.AppendLine().AppendLine("SMART  " + (d.Smart ?? Missing) + "       Wear  " + (d.Wear ?? Missing));
        }
        return new Pulse.Snapshot {
            driveTemps = disks.ToDictionary(x=>x.Key,x=>LeadingNumber(x.Value.Temp)), unhealthy = warnings,
            status = flags.Length > 0 ? (flags.Length == 1 ? "1 needs attention" : flags.Length + " need attention") :
                     heat >= 60 ? "High temperature" : disks.Values.All(d => d.Status == "healthy") ? "Windows reports healthy" : "Partial readings",
            warn = flags.Length > 0 || heat >= 60,
            values = new[] { disks.Count.ToString(), heat < 0 ? Missing : heat + Celsius, wear < 0 ? Missing : wear + "%" },
            foot = flags.Length > 0 ? "Check " + string.Join(", ", flags) : coverage + "   ·   Click for details",
            detail = report.ToString().TrimEnd()
        };
    }
}

partial class Pulse
{
    sealed class CapacityPoint
    {
        public DateTime time;
        public long free;
    }
    sealed class VolumeTrend
    {
        public long total;
        public readonly Queue<CapacityPoint> samples = new Queue<CapacityPoint>();
        public void Add(DateTime now, long size, long free)
        {
            if (size != total || (samples.Count > 0 && now < samples.Peek().time))
                samples.Clear();
            total = size;
            samples.Enqueue(new CapacityPoint { time = now, free = free });
            while (samples.Count > 0 && (now - samples.Peek().time).TotalHours > 24)
                samples.Dequeue();
        }
        public double Hours(long free, DateTime now)
        {
            if (samples.Count < 3) return -1;
            var first = samples.Peek();
            double hours = (now - first.time).TotalHours;
            long delta = first.free - free;
            if (hours < 5.0 / 60 || delta < 64L * 1024 * 1024) return -1;
            return hours * free / delta;
        }
    }
    readonly Dictionary<string, VolumeTrend> volumes = new Dictionary<string, VolumeTrend>();
    string capacityHint = "";
    DateTime lastCapacity;
    void SampleCapacity()
    {
        var now = DateTime.UtcNow;
        if (now - lastCapacity < TimeSpan.FromMinutes(1) && now >= lastCapacity)
            return;
        if ((now - lastCapacity).TotalMinutes > 10 || now < lastCapacity)
            volumes.Clear();
        lastCapacity = now;
        foreach (var key in volumes.Keys.Where(k => disks.All(d => d.id != k)).ToArray())
            volumes.Remove(key);
        double first = double.MaxValue;
        capacityHint = "";
        foreach (var disk in disks.Where(x => x.Ready))
        {
            VolumeTrend t;
            if (!volumes.TryGetValue(disk.id, out t))
                volumes[disk.id] = t = new VolumeTrend();
            t.Add(now, disk.total, disk.free);
            var hours = t.Hours(disk.free, now);
            if (hours >= 0 && hours < first && hours < 24 * 30)
            {
                first = hours;
                capacityHint = disk.id + "   May fill in " + UntilFull(hours) + " at the observed rate";
            }
        }
    }
    static string UntilFull(double hours)
    {
        return hours < 1 ? Math.Max(1, Math.Ceiling(hours * 60)) + " min" :
               hours < 48 ? hours.ToString("0.#") + " h" :
               hours > 8760 ? "over a year" : Math.Ceiling(hours / 24) + " days";
    }
    string CapacityDetails()
    {
        var text = new StringBuilder("Estimated time until full  ·  logical volumes\n");
        text.AppendLine("Based on up to 24 hours in this session. Requires at least 5 minutes and 64 MiB of net growth. Transfers and deletions can change these estimates.");
        foreach (var d in disks.Where(x => x.Ready))
        {
            VolumeTrend t;
            if (!volumes.TryGetValue(d.id, out t) || t.samples.Count == 0) continue;
            var last = t.samples.Last();
            double hours = t.Hours(last.free, last.time);
            double minutes = (last.time - t.samples.Peek().time).TotalMinutes;
            text.AppendLine().Append(d.id + "    " + Size(d.free) + " free    ·    " +
                (minutes < 5 ? "Collecting samples" : hours < 0 ? "No sustained estimate" : UntilFull(hours)));
        }
        return text.ToString();
    }

    static void CheckCapacity()
    {
        var t = new VolumeTrend();
        long gb = 1073741824;
        DateTime now = DateTime.UtcNow;
        t.Add(now, 10 * gb, 6 * gb);
        t.Add(now.AddMinutes(2), 10 * gb, 5 * gb);
        if (t.Hours(5 * gb, now.AddMinutes(2)) != -1) throw new Exception("Premature estimate");
        t.Add(now.AddHours(1), 10 * gb, 4 * gb);
        if (t.Hours(4 * gb, now.AddHours(1)) != 2) throw new Exception("Capacity estimate");
        t.Add(now.AddHours(2), 20 * gb, 4 * gb);
        if (t.samples.Count != 1) throw new Exception("Changed disk");
        Console.WriteLine("Capacity estimate and reset passed");
    }
}
