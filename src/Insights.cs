using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Diagnostics;
using System.Threading;

partial class Pulse
{
    static double Recent(Reading item)
    {
        return item.timeline.Skip(Math.Max(0,item.timeline.Count-10)).Where(v=>v>=0).DefaultIfEmpty(-1).Average();
    }
    static string Diagnosis(double cpu,double ram,double gpu,double vram,double disk)
    {
        var clues = new List<string>();
        if (ram >= 90) clues.Add("Memory is nearly full. Check the largest working set and close unused apps.");
        if (cpu >= 85) clues.Add("High CPU load. Check the top CPU user below.");
        if (disk >= 90) clues.Add("A volume is busy. Check Disk in Resource Monitor for active transfers.");
        if (gpu >= 90) clues.Add("GPU load is high. Check the compute card for active workloads.");
        if (vram >= 93) clues.Add("Video memory is nearly full. Lower graphics settings or unload unused models.");
        if (clues.Count == 0) return cpu<0 && ram<0 && gpu<0 && disk<0 ? "Waiting for system readings." :
            "No clear bottleneck in the available readings. Refresh while the slowdown is happening.";
        return string.Join("\n",clues);
    }
    static string Percentage(double value) { return value < 0 ? "—" : value.ToString("0")+"%"; }
    string SystemPressure()
    {
        var busiest = rates.Where(x=>x.Value.active>=0).OrderByDescending(x=>x.Value.active).FirstOrDefault();
        bool fresh = (DateTime.UtcNow-lastDisk).TotalSeconds < 10 && busiest.Value != null;
        double disk = fresh ? busiest.Value.active : -1;
        double cpu = Recent(r[0]), ram = Recent(r[1]), gpu = Recent(r[3]), vram = Recent(r[4]);
        string volume = fresh ? busiest.Key+"   "+Percentage(disk)+" active   ·   Read "+Speed(busiest.Value,true)+
            "   Write "+Speed(busiest.Value,false) : "No recent disk activity data";
        return Diagnosis(cpu,ram,gpu,vram,disk) + "\n\nRecent load   ·   up to 10 samples\nCPU   "+Percentage(cpu)+
            "      RAM   "+Percentage(ram)+"      GPU   "+Percentage(gpu)+"      VRAM   "+Percentage(vram)+
            "\n\nBusiest logical drive   ·   latest sample\n"+volume;
    }
    static string ProcessLeaders()
    {
        var start = new Dictionary<int,Tuple<long,double>>();
        var timer = Stopwatch.StartNew();
        double highest = 0;
        long largest = 0;
        string activeName = null, memoryName = null;
        for (int step=0; step<2; step++)
        {
            if (step==1) Thread.Sleep(1000);
            foreach (var proc in Process.GetProcesses())
                using (proc)
                {
                    if (proc.Id==0) continue;
                    try
                    {
                        if (step==1 && proc.WorkingSet64>largest)
                        {
                            memoryName=proc.ProcessName;
                            largest=proc.WorkingSet64;
                        }
                        long ticks=proc.TotalProcessorTime.Ticks;
                        double seconds=timer.Elapsed.TotalSeconds;
                        if (step==0) { start[proc.Id]=Tuple.Create(ticks,seconds); continue; }
                        Tuple<long,double> before;
                        if (!start.TryGetValue(proc.Id,out before) || seconds<=before.Item2) continue;
                        double load=100*(ticks-before.Item1)/(TimeSpan.TicksPerSecond*(seconds-before.Item2)*Environment.ProcessorCount);
                        if (load>highest && load<=105)
                        {
                            activeName=proc.ProcessName;
                            highest=Math.Min(100,load);
                        }
                    }
                    catch (Exception) { /* protected or already exited */ }
                }
        }
        return "Top processes   ·   one-second sample\nCPU    "+(activeName==null?"No measurable activity":activeName+"    "+highest.ToString("0.0")+"%")+
            "\nMemory    "+(memoryName==null?"Unavailable":memoryName+"    "+(largest/1048576d).ToString("N0")+" MiB working set")+
            "\n\nCPU is a share of the whole system. Protected processes may be missing.";
    }
    void Diagnose()
    {
        ReportPanel("Why is my PC slow?", () =>
        {
            string leaders = ProcessLeaders();
            string load = Dispatcher.Invoke(new Func<string>(SystemPressure));
            return load + "\n\n" + leaders;
        }, true);
    }

    bool diskAlerts = true;
    readonly HashSet<string> diskMessages = new HashSet<string>();
    static string HealthTitle(int id) { return "Disk "+id+" needs a health check"; }
    static string HeatTitle(int id) { return "Disk "+id+" reached 60 °C"; }
    void ReadAlertChoice()
    {
        if (test) return;
        foreach (string suffix in new[] {"",".bak"})
        {
            try
            {
                string path = System.IO.Path.Combine(Home,"disk-alerts.txt"+suffix);
                bool enabled;
                if (File.Exists(path) && new FileInfo(path).Length<32 && bool.TryParse(File.ReadAllText(path).Trim(),out enabled))
                { diskAlerts=enabled; return; }
            }
            catch (Exception e) { Log.Fail("disk.alerts",e); }
        }
    }
    void ChooseDiskAlerts(bool enabled)
    {
        if (diskAlerts==enabled) return;
        diskAlerts=enabled;
        if (enabled) monitors[0].next=DateTime.MinValue;
        else
        {
            foreach (string title in diskMessages) Observe(title,false,0);
            held.RemoveAll(x=>diskMessages.Contains(x.message));
            diskMessages.Clear();
        }
    }
    void AssessDisks(Snapshot report)
    {
        if (!diskAlerts || report.failed || report.driveTemps==null || report.unhealthy==null) return;
        foreach (var pair in report.driveTemps)
        {
            string health=HealthTitle(pair.Key), heat=HeatTitle(pair.Key);
            diskMessages.Add(health);
            diskMessages.Add(heat);
            Observe(health,report.unhealthy.Contains(pair.Key),0);
            // A missing sensor is not evidence that a disk has cooled down.
            if (pair.Value>0)
                Observe(heat,pair.Value>=60 || (pair.Value>=55 && sent.Contains(heat)),0);
        }
    }
    void CheckInsights()
    {
        if (!Diagnosis(96,93,30,40,99).Contains("CPU") || !Diagnosis(5,94,10,50,3).Contains("Memory") ||
            !Diagnosis(0,0,0,0,91).Contains("volume") || !Diagnosis(-1,-1,-1,-1,-1).Contains("Waiting"))
            throw new InvalidDataException("Diagnosis");
        var prior=notes.ToList();
        var report=new Snapshot { unhealthy=new HashSet<int>{1},driveTemps=new Dictionary<int,int>{{1,60},{2,40}} };
        AssessDisks(report);
        report.driveTemps[1]=58;
        AssessDisks(report);
        AssessDisks(new Snapshot { failed=true });
        if (held.Count!=2 || !sent.Contains(HeatTitle(1))) throw new InvalidDataException("Disk duplicate or hysteresis");
        report.driveTemps[1]=-1;
        report.driveTemps[2]=62;
        AssessDisks(report);
        if (held.Count!=3 || !sent.Contains(HeatTitle(1))) throw new InvalidDataException("Different device or missing sensor");
        report.driveTemps[1]=54;
        report.driveTemps[2]=50;
        report.unhealthy.Clear();
        AssessDisks(report);
        if (sent.Contains(HeatTitle(1)) || sent.Contains(HealthTitle(1))) throw new InvalidDataException("Disk recovery");
        held.Clear();
        notes=prior;
        Console.WriteLine("Slowdown clues and disk health, heat and recovery alerts passed");
    }
}
