using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;

partial class Pulse
{
    // Local diagnostics. Exception messages can hold paths, addresses or names, so only types and codes are written.
    internal static class Log
    {
        sealed class State
        {
            public string reason;
            public DateTime written;
            public int failures, skipped;
        }
        const long Limit = 256 * 1024;
        static readonly object gate = new object();
        static readonly Dictionary<string, State> states = new Dictionary<string, State>();
        internal static bool On;
        internal static string FilePath { get { return Path.Combine(Home, "pulse.log"); } }

        internal static void Write(string level, string area, string text)
        {
            if (!On) return;
            lock (gate)
            {
                try
                {
                    Directory.CreateDirectory(Home);
                    var file = new FileInfo(FilePath);
                    if (file.Exists && file.Length > Limit)
                    {
                        File.Delete(FilePath + ".old");
                        File.Move(FilePath, FilePath + ".old");
                    }
                    File.AppendAllText(FilePath, DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss'Z'", CultureInfo.InvariantCulture) +
                        "  " + level.PadRight(5) + "  " + area + "  " + text + Environment.NewLine);
                }
                catch (Exception) { /* Diagnostics must never cause a failure. */ }
            }
        }

        // The same failure is written once, then at most hourly with a count.
        internal static void Fail(string area, string reason)
        {
            if (!On) return;
            lock (gate)
            {
                State s;
                if (!states.TryGetValue(area, out s)) states[area] = s = new State();
                var now = DateTime.UtcNow;
                s.failures++;
                if (s.reason == reason && now >= s.written && (now - s.written).TotalHours < 1)
                {
                    s.skipped++;
                    return;
                }
                Write("ERROR", area, reason + (s.skipped > 0 ? "  (" + s.skipped + " repeats since the last entry)" : ""));
                s.reason = reason;
                s.written = now;
                s.skipped = 0;
            }
        }
        internal static void Fail(string area, Exception e) { Fail(area, Describe(e)); }
        internal static void Ok(string area)
        {
            if (!On) return;
            lock (gate)
            {
                State s;
                if (!states.TryGetValue(area, out s)) return;
                states.Remove(area);
                Write("INFO", area, "Recovered after " + s.failures + (s.failures == 1 ? " failure" : " failures"));
            }
        }

        internal static string Describe(Exception e)
        {
            while (e.InnerException != null && (e is AggregateException || e is TargetInvocationException))
                e = e.InnerException;
            var text = new StringBuilder(e.GetType().Name + " 0x" + e.HResult.ToString("X8"));
            var web = e as WebException;
            if (web != null)
            {
                text.Append(" " + web.Status);
                var reply = web.Response as HttpWebResponse;
                if (reply != null) text.Append(" HTTP " + (int)reply.StatusCode);
            }
            var native = e as Win32Exception;
            if (native != null) text.Append(" code " + native.NativeErrorCode);
            if (e.InnerException != null) text.Append(" < " + e.InnerException.GetType().Name);
            return text.ToString();
        }
        internal static string Trace(Exception e)
        {
            while (e.InnerException != null && (e is AggregateException || e is TargetInvocationException))
                e = e.InnerException;
            var lines = new List<string> { Describe(e) };
            foreach (var frame in new StackTrace(e, false).GetFrames() ?? new StackFrame[0])
            {
                var method = frame.GetMethod();
                if (method == null || lines.Count > 14) continue;
                lines.Add("        at " + (method.DeclaringType == null ? "" : method.DeclaringType.FullName + ".") + method.Name);
            }
            return string.Join(Environment.NewLine, lines);
        }
    }

    // Monotonic milliseconds. Keep one dispatcher marker in flight, even if it
    // predates a suspend. Report a long wait once, including a still-frozen UI.
    sealed class QueueProbe
    {
        long sent, lastPoll = -1, completed, resumeAfter, reportAfter;
        bool pending, ignore, asleep, stopped, announced;
        internal long Recovery {get;private set;}

        internal void Power(bool suspend, long now)
        {
            asleep = suspend;
            announced = false;
            Recovery = 0;
            lastPoll = now;
            resumeAfter = now + 2000;
            // Keep the single queued marker. Measure only time after the grace period.
            if (pending) sent = resumeAfter;
            ignore = false;
            completed = 0;
        }
        internal long TakeRecovery() { long ms = Recovery; Recovery = 0; return ms; }
        internal void Stop() { stopped = true; }
        internal void Arrive(long now)
        {
            if (!stopped && pending && !ignore) completed = Math.Max(0,now - sent);
            if (pending && announced && !stopped) Recovery = now - sent;
            announced = false;
            pending = false;
        }
        internal bool Poll(long now, out long delay)
        {
            delay = 0;
            if (stopped) return false;
            // A missed power event or stalled timer is not evidence against the UI.
            if (lastPoll >= 0 && (now < lastPoll || now - lastPoll > 2000))
                Power(false, now);
            lastPoll = now;
            if (asleep && now >= resumeAfter + 8000) Power(false,now);
            if (asleep || now < resumeAfter) return false;
            long lag = pending ? (ignore ? 0 : now - sent) : completed;
            completed = 0;
            if (lag > 250)
            {
                ignore = true;
                if (now >= reportAfter)
                {
                    announced = pending;
                    delay = lag;
                    reportAfter = now + 60000;
                }
            }
            if (pending) return false;
            sent = now;
            pending = true;
            ignore = false;
            return true;
        }
    }

    sealed class UiHeartbeat
    {
        readonly QueueProbe probe = new QueueProbe();
        readonly Stopwatch watch = Stopwatch.StartNew();
        readonly Dispatcher ui;
        readonly Action acknowledge;
        readonly System.Threading.Timer timer;
        int polling;

        internal static void Start(Dispatcher dispatcher) { new UiHeartbeat(dispatcher); }
        UiHeartbeat(Dispatcher dispatcher)
        {
            ui = dispatcher;
            acknowledge = () => { lock (probe) probe.Arrive(watch.ElapsedMilliseconds); };
            ui.ShutdownStarted += Shutdown;
            SystemEvents.PowerModeChanged += PowerChanged;
            timer = new System.Threading.Timer(Poll, null, 1500, 250);
        }
        void PowerChanged(object sender, PowerModeChangedEventArgs args)
        {
            if (args.Mode == PowerModes.StatusChange) return;
            lock (probe) probe.Power(args.Mode == PowerModes.Suspend, watch.ElapsedMilliseconds);
        }
        void Poll(object state)
        {
            if (System.Threading.Interlocked.Exchange(ref polling, 1) != 0) return;
            try
            {
                long delay;
                bool post;
                long recovery;
                lock (probe)
                {
                    post = probe.Poll(watch.ElapsedMilliseconds, out delay);
                    recovery = probe.TakeRecovery();
                }
                if (ui.HasShutdownStarted) return;
                if (post) ui.BeginInvoke(DispatcherPriority.Input, acknowledge);
                // Never perform file I/O on the UI thread or under the probe lock.
                if (recovery > 0)
                    Log.Write("INFO","ui.queue","Input resumed after " + recovery.ToString(CultureInfo.InvariantCulture) + " ms");
                if (delay > 0)
                    Log.Write("WARN", "ui.queue", "Input delayed at least " +
                        delay.ToString(CultureInfo.InvariantCulture) + " ms");
            }
            catch (InvalidOperationException) { /* The dispatcher may be shutting down. */ }
            finally { System.Threading.Interlocked.Exchange(ref polling, 0); }
        }
        void Shutdown(object sender, EventArgs args)
        {
            lock (probe) probe.Stop();
            timer.Dispose();
            ui.ShutdownStarted -= Shutdown;
            SystemEvents.PowerModeChanged -= PowerChanged;
        }
    }

    static void CheckQueueProbe()
    {
        var q = new QueueProbe();
        long delay;
        if (!q.Poll(0, out delay) || delay != 0) throw new InvalidDataException("Initial heartbeat");
        q.Arrive(200);
        if (!q.Poll(250, out delay) || delay != 0 || q.Poll(500, out delay) || delay != 0)
            throw new InvalidDataException("Heartbeat threshold or overlap");
        q.Arrive(550);
        if (!q.Poll(750, out delay) || delay != 300) throw new InvalidDataException("Delayed marker");
        q.Arrive(1100);
        if (!q.Poll(1250, out delay) || delay != 0) throw new InvalidDataException("Duplicate warning");
        q = new QueueProbe();
        q.Poll(0, out delay);
        for (int t = 500; t <= 62000; t += 250)
            if (q.Poll(t, out delay) || delay != (t == 500 ? 500 : 0))
                throw new InvalidDataException("Blocked queue flood");
        q.Arrive(62100);
        if(q.TakeRecovery()!=62100 || q.TakeRecovery()!=0) throw new InvalidDataException("Full stall duration");
        if (!q.Poll(62250, out delay) || delay != 0) throw new InvalidDataException("Stale acknowledgement");
        q.Power(true, 62300);
        if (q.Poll(65000, out delay) || delay != 0) throw new InvalidDataException("Asleep");
        q.Power(false, 66000);
        q.Arrive(66100);
        if (q.Poll(66250, out delay) || delay != 0 || !q.Poll(68250, out delay) || delay != 0)
            throw new InvalidDataException("Resume grace");
        q.Arrive(80000);
        if (q.Poll(80100, out delay) || delay != 0 || !q.Poll(82100, out delay) || delay != 0)
            throw new InvalidDataException("Timer discontinuity");
        q.Stop();
        q.Arrive(82600);
        if (q.Poll(82600, out delay) || delay != 0) throw new InvalidDataException("Late heartbeat");
        q = new QueueProbe();
        q.Power(true,10);
        if (q.Poll(5010,out delay) || !q.Poll(7010,out delay) || delay!=0)
            throw new InvalidDataException("Missed resume");
        q.Power(false,7300);
        if(q.Poll(9300,out delay) || delay!=0 || q.Poll(9600,out delay) || delay!=300)
            throw new InvalidDataException("Overdue acknowledgement after resume");
        // Drive one week of 250 ms heartbeat samples with sleep/wake and missing timer ticks.
        q = new QueueProbe();
        const long day = 86400000;
        for (long ms=0; ms<7*day; ms+=250)
        {
            if (ms%day==day-60000) { q.Power(true,ms); ms+=59750; continue; }
            if (ms>0 && ms%day==0) q.Power(false,ms);
            bool enqueue=q.Poll(ms,out delay);
            if (delay!=0 || (!enqueue && ms%day>=2000 && ms%day<day-60000))
                throw new InvalidDataException("Long-run timer drift or stale queue state");
            if (enqueue) q.Arrive(ms+5);

        }
        Console.WriteLine("UI queue threshold, blocked marker, cooldown, sleep, resume and shutdown passed");
    }

    // Isolated errors are survivable. Five within a minute mean the program is no longer healthy.
    sealed class ErrorGate
    {
        readonly Queue<DateTime> recent = new Queue<DateTime>();
        public bool Trip(DateTime now)
        {
            while (recent.Count > 0 && (recent.Peek() > now || (now - recent.Peek()).TotalSeconds > 60))
                recent.Dequeue();
            recent.Enqueue(now);
            return recent.Count >= 5;
        }
    }

    static Action<string> notice = text => MessageBox.Show(text, "Nyx Pulse");
    static void Recover(Application app, bool restarted)
    {
        var errors = new ErrorGate();
        var running = Stopwatch.StartNew();
        bool stopping = false;
        // Never loop: a replacement that fails within ten minutes stays closed.
        Action replace = () =>
        {
            if (!restarted || running.Elapsed.TotalMinutes >= 10)
                try
                {
                    Process.Start(Exe, "--restarted").Dispose();
                    Log.Write("INFO", "app", "Restarting after errors");
                    return;
                }
                catch (Exception e) { Log.Fail("app.restart", e); }
            Log.Write("ERROR", "app", "Stopped after repeated errors");
            notice("Nyx Pulse stopped after repeated errors. Details are in:\n" + Log.FilePath);
        };
        app.DispatcherUnhandledException += (s, e) =>
        {
            e.Handled = true;
            if (stopping) return;
            Log.Fail("app.error", Log.Trace(e.Exception));
            if (!errors.Trip(DateTime.UtcNow)) return;
            stopping = true;
            Environment.ExitCode = 1;
            replace();
            try
            {
                var board = app.Windows.OfType<Pulse>().FirstOrDefault();
                if (board != null) board.Close();
                else app.Shutdown(1);
            }
            catch (Exception) { Environment.Exit(1); }
        };
        AppDomain.CurrentDomain.UnhandledException += (s, e) =>
        {
            var error = e.ExceptionObject as Exception;
            Log.Fail("app.fatal", error == null ? "Unknown error" : Log.Trace(error));
            if (!stopping)
            {
                stopping = true;
                replace();
            }
            Environment.Exit(1);
        };
        TaskScheduler.UnobservedTaskException += (s, e) =>
        {
            Log.Fail("app.task", e.Exception);
            e.SetObserved();
        };
    }

    // One broken card must not stop the others or the sampling timer.
    void RunUpdates()
    {
        foreach (var update in updates)
            try { update(); }
            catch (Exception e)
            {
                if (test) throw;
                Log.Fail("card.draw", Log.Trace(e));
            }
    }

    static void CheckLog()
    {
        CheckQueueProbe();
        bool previous = Log.On;
        Log.On = true;
        try
        {
            for (int n = 0; n < 3; n++) Log.Fail("check", "sample reason");
            Log.Ok("check");
            Log.Ok("check");
            Log.Fail("check.private", new IOException("private-value"));
            var text = File.ReadAllText(Log.FilePath);
            if (text.Split(new[] { "sample reason" }, StringSplitOptions.None).Length != 2 ||
                text.Split(new[] { "Recovered after 3 failures" }, StringSplitOptions.None).Length != 2 ||
                text.Contains("private-value") || !text.Contains("IOException"))
                throw new InvalidDataException("Log content");
            File.WriteAllText(Log.FilePath, new string('x', 300000));
            Log.Write("INFO", "check", "after rotation");
            if (!File.Exists(Log.FilePath + ".old") || new FileInfo(Log.FilePath).Length > 1000)
                throw new InvalidDataException("Log rotation");
            var gate = new ErrorGate();
            var now = DateTime.UtcNow;
            for (int n = 0; n < 10; n++)
                if (gate.Trip(now.AddSeconds(n * 20))) throw new InvalidDataException("Isolated errors");
            for (int n = 0; n < 5; n++)
                if (gate.Trip(now.AddHours(1).AddSeconds(n)) != (n == 4)) throw new InvalidDataException("Error burst");
            Console.WriteLine("Error log repeats, recovery, privacy, rotation and burst detection passed");
        }
        finally { Log.On = previous; }
    }
}
