using System;
using System.IO;
using System.Globalization;

partial class Pulse
{
    // Count observed adapter deltas, never reconstruct usage from rounded graph samples.
    sealed class TrafficTotals
    {
        public DateTime day;
        public long todayIn, todayOut, monthIn, monthOut;

        public void Add(DateTime now, long down, long up)
        {
            if (day != now.Date)
            {
                if (day.Year != now.Year || day.Month != now.Month)
                    monthIn = monthOut = 0;
                day = now.Date;
                todayIn = todayOut = 0;
            }
            todayIn += down;
            todayOut += up;
            monthIn += down;
            monthOut += up;
        }
        public string Encode()
        {
            return string.Join(",", day.ToString("yyyyMMdd", CultureInfo.InvariantCulture),
                todayIn, todayOut, monthIn, monthOut);
        }
        public bool Restore(string line, DateTime now)
        {
            var a = line.Split(',');
            DateTime date;
            long[] n = new long[4];
            if (a.Length != 5 || !DateTime.TryParseExact(a[0], "yyyyMMdd", CultureInfo.InvariantCulture,
                                                        DateTimeStyles.None, out date) || date > now.Date)
                return false;
            for (int i = 0; i < n.Length; i++)
                if (!long.TryParse(a[i + 1], out n[i]) || n[i] < 0 || n[i] > long.MaxValue / 2)
                    return false;
            if (n[0] > n[2] || n[1] > n[3])
                return false;
            day = date;
            todayIn = n[0];
            todayOut = n[1];
            monthIn = n[2];
            monthOut = n[3];
            Add(now, 0, 0);
            return true;
        }
    }

    readonly TrafficTotals totals = new TrafficTotals();
    bool rememberTraffic;
    DateTime trafficSaved;
    bool trafficWriteFailed;
    string TrafficStatus()
    {
        if (!rememberTraffic) return "Observed transfers · since launch only";
        return trafficWriteFailed ? "Transfer totals · save failed, retrying" : "Observed totals · saved on this PC";
    }
    string TrafficPath { get { return System.IO.Path.Combine(Home, "traffic.csv"); } }

    void LoadTraffic()
    {
        bool recovered;
        if (ReadTraffic(TrafficPath,totals,DateTime.Now,out recovered) && recovered)
            Log.Write("INFO", "traffic", "Recovered transfer totals from backup");
    }

    static bool ReadTraffic(string file, TrafficTotals target, DateTime now, out bool recovered)
    {
        recovered = false;
        foreach (var path in new[] { file, file + ".bak" })
            try
            {
                if (File.Exists(path) && new FileInfo(path).Length < 256 &&
                    target.Restore(File.ReadAllText(path).Trim(), now))
                {
                    recovered = path != file;
                    return true;
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        return false;
    }

    void SaveTraffic(bool force)
    {
        if (!rememberTraffic || test || (!force && DateTime.UtcNow >= trafficSaved && (DateTime.UtcNow - trafficSaved).TotalSeconds < 60))
            return;
        trafficSaved = DateTime.UtcNow;
        trafficWriteFailed = true;
        try
        {
            Atomic(TrafficPath, new[] { totals.Encode() });
            trafficWriteFailed = false;
            Log.Ok("traffic");
        }
        catch (IOException e) { Log.Fail("traffic", e); }
        catch (UnauthorizedAccessException e) { Log.Fail("traffic", e); }
    }

    void SetTrafficSaving(bool enabled)
    {
        rememberTraffic = enabled;
        if (enabled)
            SaveTraffic(true);
        else if (!test)
            try
            {
                foreach (var suffix in new[] { "", ".bak", ".new" })
                    File.Delete(TrafficPath + suffix);
            }
            catch (Exception) { System.Windows.MessageBox.Show("Could not remove all saved transfer totals."); }
    }

    string TrafficLine(string label, long down, long up)
    {
        return label + "    ↓ " + Transfer(down) + "    ↑ " + Transfer(up);
    }

    static bool ValidInterval(double dt)
    {
        return dt > 0 && dt <= 6;
    }

    static void CheckTraffic()
    {
        var t = new TrafficTotals();
        var d = new DateTime(2026, 12, 30);
        t.Add(d, 21, 40);
        t.Add(d, 3, 7);
        var restored = new TrafficTotals();
        if (!restored.Restore(t.Encode(), d) || restored.todayIn != 24 || restored.monthOut != 47 ||
            restored.Restore("invalid", d) || restored.Restore("20261230,1,9,0,0", d) ||
            ValidInterval(10) || ValidInterval(0) || !ValidInterval(4))
            throw new InvalidDataException("Traffic totals");
        restored.Add(d.AddDays(1), 2, 5);
        if (restored.todayIn != 2 || restored.todayOut != 5 || restored.monthIn != 26 || restored.monthOut != 52)
            throw new InvalidDataException("Day rollover");
        restored.Add(d.AddDays(2), 1, 3);
        if (restored.monthIn != 1 || restored.monthOut != 3)
            throw new InvalidDataException("Year rollover");
        string file = System.IO.Path.Combine(Home,"traffic-check.csv");
        bool recovered;
        Atomic(file,new[] { t.Encode() });
        if (!ReadTraffic(file,restored,d,out recovered) || recovered || restored.Encode()!=t.Encode())
            throw new InvalidDataException("Traffic file round trip");
        Atomic(file,new[] { "invalid" });
        if (!ReadTraffic(file,restored,d,out recovered) || !recovered || restored.Encode()!=t.Encode())
            throw new InvalidDataException("Traffic backup");
        Console.WriteLine("Traffic persistence, backup recovery, gaps and calendar rollover passed");
    }
}
