using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

partial class Pulse
{
    // UI-thread state. A timed-out background call may still be in a driver.
    // Permit one replacement, never an accumulating sequence of stranded jobs.
    sealed class ReadSlot
    {
        readonly long timeout;
        readonly HashSet<long> outstanding = new HashSet<long>();
        long sequence, active, started;
        internal ReadSlot(long timeout)
        {
            if (timeout <= 0) throw new ArgumentOutOfRangeException("timeout");
            this.timeout = timeout;
        }
        internal bool Busy { get { return active != 0; } }
        // Retire a generation on wake without losing the outstanding-worker bound.
        internal void Invalidate() { active=0; }
        internal bool Expire(long now)
        {
            if (!Busy || (now >= started && now - started < timeout)) return false;
            active = 0;
            return true;
        }
        internal long Begin(long now)
        {
            Expire(now);
            if (Busy || outstanding.Count >= 2) return 0;
            started = now;
            active = ++sequence;
            outstanding.Add(active);
            return active;
        }
        internal bool Finish(long token, long now)
        {
            if (!outstanding.Remove(token) || token != active || Expire(now)) return false;
            active = 0;
            return true;
        }
    }
    static long SensorNow { get { return Stopwatch.GetTimestamp(); } }
    // Dispatcher-owned. Keep the first retry predictable; spread subsequent
    // attempts so providers that failed together don't all wake at once.
    sealed class RetrySchedule
    {
        int failures;
        internal int Next(int first, int ceiling)
        {
            if (first < 1 || ceiling < first) throw new ArgumentOutOfRangeException();
            int delay = (int)Math.Min(ceiling, (long)first << failures);
            if (failures < 10) failures++;
            if (failures == 1) return first;
            int spread = Math.Max(1, delay / 12);
            return Math.Max(first, delay - (int)((SensorNow & 0xffff) % (spread + 1)));
        }
        internal void Reset() { failures = 0; }
    }
    readonly ReadSlot networkReads = new ReadSlot(6 * Stopwatch.Frequency),
        counterReads = new ReadSlot(8 * Stopwatch.Frequency),
        processReads = new ReadSlot(8 * Stopwatch.Frequency),
        diskReads = new ReadSlot(10 * Stopwatch.Frequency),
        rankReads = new ReadSlot(8 * Stopwatch.Frequency),
        engineReads = new ReadSlot(8 * Stopwatch.Frequency);

    internal static bool SampleDue(int tick, int normalInterval, bool saver)
    {
        return tick % (normalInterval * (saver ? 3L : 1L)) == 0;
    }
    static ManagementObjectCollection Results(ManagementObjectSearcher query)
    {
        query.Options.Timeout = TimeSpan.FromSeconds(3);
        query.Options.ReturnImmediately = true;
        return query.Get();
    }

    // Child receives only a fixed operation, never a path, endpoint or profile.
    const int MaxProbeBytes = 65536;
    static byte[] ReadReply(Stream stream)
    {
        byte[] bytes = new byte[MaxProbeBytes+1];
        int length = 0, count;
        while ((count = stream.Read(bytes,length,bytes.Length-length)) > 0)
        {
            length += count;
            if (length > MaxProbeBytes) throw new InvalidDataException("Probe output too large");
        }
        Array.Resize(ref bytes,length);
        return bytes;
    }
    static readonly SemaphoreSlim diskPipes = new SemaphoreSlim(2,2), localPipes = new SemaphoreSlim(2,2);
    static string RunProbe(bool disksOnly)
    {
        if (System.Reflection.Assembly.GetExecutingAssembly().EntryPoint.DeclaringType != typeof(Pulse))
            throw new InvalidOperationException("Probes require a production executable");
        int budget = disksOnly ? 14000 : 7000;
        var watch = Stopwatch.StartNew();
        var start = new ProcessStartInfo(Exe,disksOnly ? "--sample-disks" : "--sample-local") {
            UseShellExecute=false, CreateNoWindow=true, RedirectStandardOutput=true,
            StandardOutputEncoding=Encoding.UTF8, WorkingDirectory=Path.GetDirectoryName(Exe)
        };
        var pipes = disksOnly ? diskPipes : localPipes;
        if (!pipes.Wait(0)) throw new TimeoutException("Previous probes have not closed");
        bool readerOwnsPermit=false;
        try
        {
        using (var child = Process.Start(start))
        {
            try
            {
                Stream stream = child.StandardOutput.BaseStream;
                var output = Task.Run(() =>
                {
                    try { return ReadReply(stream); }
                    finally { pipes.Release(); }
                });
                readerOwnsPermit=true;
                if (!output.Wait(Math.Max(0,budget-(int)watch.ElapsedMilliseconds)) ||
                    !child.WaitForExit(Math.Max(0,budget-(int)watch.ElapsedMilliseconds)))
                    throw new TimeoutException("Sensor probe timed out");
                if (child.ExitCode != 0) throw new InvalidDataException("Probe exit");
                return new UTF8Encoding(false,true).GetString(output.Result);
            }
            finally
            {
                // Neither worker creates descendants. Never wait indefinitely for a driver.
                try { if (!child.HasExited) child.Kill(); }
                catch (InvalidOperationException) { }
                catch (System.ComponentModel.Win32Exception) { if (!child.HasExited) throw; }
            }
        }
        }
        finally { if(!readerOwnsPermit) pipes.Release(); }
    }
    static int DiskProbeMain()
    {
        try
        {
            byte[] bytes = Encoding.UTF8.GetBytes(EncodeJson(Health.DiskSnapshot()));
            if (bytes.Length > MaxProbeBytes) return 1;
            using (var output = Console.OpenStandardOutput()) output.Write(bytes,0,bytes.Length);
            return 0;
        }
        catch (Exception) { return 1; }
    }
    static Snapshot DecodeDiskReply(string json)
    {
        var d = DecodeJson<Snapshot>(json);
        if (d == null || string.IsNullOrEmpty(d.status) || d.status.Length > 120 ||
            d.foot == null || d.foot.Length > 4096 || d.detail == null ||
            d.values == null || d.values.Length != 3 || d.values.Any(s => s == null || s.Length > 48) ||
            (!d.failed && (d.driveTemps == null || d.driveTemps.Count == 0 || d.unhealthy == null)) ||
            (d.driveTemps != null && (d.driveTemps.Count > 256 ||
                d.driveTemps.Any(x => x.Key < 0 || x.Value < -1 || x.Value > 150))) ||
            (d.unhealthy != null && (d.driveTemps == null || d.unhealthy.Any(n => !d.driveTemps.ContainsKey(n)))))
            throw new InvalidDataException("Invalid disk result");
        return d;
    }
    internal static Snapshot ProbeDisks()
    {
        return DecodeDiskReply(RunProbe(true));
    }
    static void CheckWakeTiming()
    {
        var when=new DateTime(2026,1,1,0,0,0,DateTimeKind.Utc);
        if(!ReadingStale(when,when.AddSeconds(-1),15,30) ||
           ReadingStale(when,when.AddSeconds(45),15,30) ||
           !ReadingStale(when,when.AddSeconds(46),30,15))
            throw new InvalidDataException("Wall-clock change or stale interval");
        var slot=new ReadSlot(100);
        long clock=1;
        for(int i=0;i<10000;i++)
        {
            long old=slot.Begin(clock);
            slot.Invalidate();
            long next=slot.Begin(clock+1);
            if(old==0 || next==0 || slot.Finish(old,clock+2) || !slot.Busy ||
               !slot.Finish(next,clock+3) || slot.Finish(next,clock+4))
                throw new InvalidDataException("Stale read on wake");
            clock+=1000;
        }
        long one=slot.Begin(clock);
        slot.Invalidate();
        long two=slot.Begin(clock+1);
        slot.Invalidate();
        if(slot.Begin(clock+2)!=0 || slot.Finish(two,clock+3) || slot.Finish(one,clock+4) ||
           !slot.Finish(slot.Begin(clock+5),clock+6))
            throw new InvalidDataException("Repeated wake bypassed worker limit");
        if(!RemoteReady(0,1,0,false)) throw new InvalidDataException("Startup delayed");
        for(int i=0;i<DeviceCount;i++)
        {
            long tick=Stopwatch.Frequency;
            long due=clock+(4+i)*tick;
            if(RemoteReady(clock,due-1,i,false) || !RemoteReady(clock,due,i,false) ||
               RemoteReady(clock,due,i,true) || !RemoteReady(clock,due+10*tick,i,true))
                throw new InvalidDataException("Wake grace or missed resume");
        }
        var m=new Monitor {deadline=new ReadSlot(10),busy=true};
        long first=m.deadline.Begin(10);
        InvalidateProvider(m);
        long second=m.deadline.Begin(11);
        m.busy=true;
        if(AcceptReading(m,0,first,new Snapshot(),12) || !m.busy ||
           !AcceptReading(m,1,second,new Snapshot(),13) || !m.deadline.Finish(second,13))
            throw new InvalidDataException("Old generation released replacement");
        Console.WriteLine("10000 wake cycles, stale reads, bounded workers, staggered reconnect and missed resume passed");
    }
    static void CheckReliability()
    {
        CheckWakeTiming();
        var schedule = new RetrySchedule();
        if (schedule.Next(60,300) != 60) throw new InvalidDataException("First retry");
        foreach (int limit in new[]{120,240,300,300,300,300,300,300,300,300,300})
        {
            int seconds = schedule.Next(60,300);
            if (seconds < limit-limit/12 || seconds > limit) throw new InvalidDataException("Retry ceiling");
        }
        schedule.Reset();
        if (schedule.Next(60,300) != 60) throw new InvalidDataException("Retry reset");
        var slot = new ReadSlot(10);
        long blocked = slot.Begin(1);
        if (blocked == 0 || slot.Begin(10) != 0) throw new InvalidDataException("Reader overlap");
        long retry = slot.Begin(11);
        if (retry == 0 || slot.Finish(blocked,12) || !slot.Finish(retry,13) || slot.Finish(retry,14))
            throw new InvalidDataException("Reader generation");
        long oldest = slot.Begin(15), second = slot.Begin(26);
        if (second == 0 || slot.Begin(36) != 0 || slot.Finish(oldest,37) || slot.Finish(second,38) ||
            !slot.Finish(slot.Begin(39),40)) throw new InvalidDataException("Reader bound");
        if (!SampleDue(0,15,true) || !SampleDue(15,15,false) || SampleDue(15,15,true) || !SampleDue(45,15,true))
            throw new InvalidDataException("Sampling cadence");
        var monitor = new Monitor { deadline = new ReadSlot(10), busy = true, interval = 8 };
        long timed = monitor.deadline.Begin(2);
        ExpireMonitor(monitor,12);
        if (monitor.busy || !monitor.data.failed || monitor.deadline.Finish(timed,13))
            throw new InvalidDataException("Monitor timeout");
        var disk = new Snapshot { status="Healthy",driveTemps=new Dictionary<int,int>{{0,42}}, unhealthy=new HashSet<int>() };
        if (DecodeDiskReply(EncodeJson(disk)).driveTemps[0] != 42) throw new InvalidDataException("Disk reply");
        string valid=EncodeJson(disk);
        foreach(var damaged in new[]{valid.Substring(0,valid.Length/2), "[]", "null", "{\"status\":false}",
            new string('x',MaxProbeBytes+1)})
        {
            try { DecodeDiskReply(damaged); }
            catch (InvalidDataException) { continue; }
            catch (System.Runtime.Serialization.SerializationException) { continue; }
            catch (System.Xml.XmlException) { continue; }
            throw new InvalidDataException("Malformed probe accepted");
        }
        disk.driveTemps[0]=900;
        bool rejected = false;
        try { DecodeDiskReply(EncodeJson(disk)); } catch (InvalidDataException) { rejected = true; }
        if (!rejected) throw new InvalidDataException("Invalid sensor reply accepted");
        rejected = false;
        using (var large = new MemoryStream(new byte[MaxProbeBytes+1]))
            try { ReadReply(large); } catch (InvalidDataException) { rejected = true; }
        if (!rejected) throw new InvalidDataException("Unbounded probe");
        Console.WriteLine("Reader timeout, stale result rejection, retry jitter, cap, reset, cadence and bounded disk schema passed");
    }
}
