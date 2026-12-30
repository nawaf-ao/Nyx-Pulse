using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Threading.Tasks;

partial class Pulse
{
    // -1 is a missed reply. A local probe error is not evidence of packet loss.
    sealed class LinkSamples
    {
        public readonly Queue<long> samples = new Queue<long>();
        public void Push(long ms)
        {
            samples.Enqueue(ms);
            while (samples.Count > 24) samples.Dequeue();
        }
        public double Loss { get { return samples.Count == 0 ? -1 : 100.0*samples.Count(x=>x<0)/samples.Count; } }
        public double Jitter
        {
            get
            {
                long prior = -1;
                double delta = 0;
                int count = 0;
                foreach (var value in samples)
                {
                    if (prior >= 0 && value >= 0) { delta += Math.Abs(value-prior); count++; }
                    prior = value;
                }
                return count == 0 ? -1 : delta/count;
            }
        }
    }
    readonly LinkSamples quality = new LinkSamples();
    bool pingPending, pingError;
    DateTime pingDue;
    string pingNetwork;
    int pingVersion;
    static long PingInternet()
    {
        using (var ping = new Ping())
        {
            var reply = ping.Send(IPAddress.Parse("1.1.1.1"),1200);
            return reply.Status == IPStatus.Success ? reply.RoundtripTime : -1;
        }
    }
    void PollQuality()
    {
        if (test) return;
        var now = DateTime.UtcNow;
        bool enabled = desktop && !InFocus && !quiet && CardEnabled(QualityId);
        string network = enabled ? nicId + "|" + localIp : null;
        if (network != pingNetwork || (pingDue-now).TotalSeconds > 6 || (now-pingDue).TotalSeconds > 20 && pingDue != default(DateTime))
        {
            pingNetwork = network;
            quality.samples.Clear();
            pingError = false;
            pingDue = default(DateTime);
            pingVersion++;
        }
        if (!enabled || pingPending || now < pingDue) return;
        pingPending = true;
        pingDue = now.AddSeconds(5);
        int version = pingVersion;
        Task.Run(() =>
        {
            long ms = -2;
            try { ms = PingInternet(); }
            catch (Exception e) { Log.Fail("quality.ping",e); }
            if (Dispatcher.HasShutdownStarted) return;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                pingPending = false;
                if (version != pingVersion || InFocus || !CardEnabled(QualityId)) return;
                pingError = ms == -2;
                if (!pingError) { quality.Push(ms); Log.Ok("quality.ping"); }
                pingVersion++;
            }));
        });
    }
    void DrawQuality(Canvas c)
    {
        Brush accent = Accent(2), warn = Onyx ? OnyxRed : B(theme == 1 ? "#B84921" : "#FFB587");
        if (Onyx)
            OnyxIcon(c, new System.Windows.Shapes.Path { Stroke = accent, StrokeThickness = 2,
                Data = Geometry.Parse("M3 19v-3M9 19v-7M15 19V8M21 19V4") });
        Txt(c,"Internet quality",Onyx ? 52 : 20,Onyx ? 15 : 14,15,true);
        var status = CardStatus(c, 174, 16, 247);
        var metrics = new TextBlock[3];
        for (int i=0; i<3; i++)
        {
            if (Onyx && i > 0) Add(c, new Border { Background = OnyxRule, Width = 1, Height = 38 }, 7+137*i, 48);
            var label = Txt(c,new[] {"Ping","Jitter","Packet loss"}[i],20+137*i,Onyx ? 45 : 42,12);
            if (Onyx) label.Foreground = OnyxMuted;
            else label.Opacity = .75;
            metrics[i] = Txt(c,"—",19+137*i,Onyx ? 59 : 57,23,true);
        }
        var plot = new Canvas { Width=401, Height=29 };
        Add(c,plot,20,94);
        var caption = Txt(c,"",20,128,11.5);
        if (Onyx) caption.Foreground = OnyxMuted;
        else caption.Opacity = .8;
        c.ToolTip = "One ICMP ping to 1.1.1.1 every 5 seconds over the Windows route.\nJitter is the average change between consecutive replies.\nMissing replies may mean ICMP is filtered. Click to compare with the gateway.";
        int painted = -1;
        Action render = () =>
        {
            if (painted == pingVersion) return;
            painted = pingVersion;
            var points = quality.samples.ToArray();
            int count = points.Length;
            long last = count == 0 ? -1 : points[count-1];
            status(pingError ? "Probe unavailable" : count==0 ? "Measuring…" : last < 0 ? "No reply" : "Live   ·   1.1.1.1",
                   pingError || (count>0 && last<0) ? warn : accent);
            metrics[0].Text = pingError || last<0 ? "—" : last+" ms";
            metrics[1].Text = pingError || quality.Jitter<0 ? "—" : quality.Jitter.ToString("0.#")+" ms";
            metrics[2].Text = pingError || count==0 ? "—" : quality.Loss.ToString("0.#")+"%";
            caption.Text = pingError ? "Local ping error   ·   Retrying automatically" :
                count>0 && points.All(v=>v<0) ? "No replies   ·   ICMP may be filtered" :
                count+" / 24 probes    ·    Every 5s    ·    Click for gateway test";
            plot.Children.Clear();
            double peak = Math.Max(50,points.DefaultIfEmpty(0).Max());
            for (int i=0; i<24; i++)
            {
                int n = i+count-24;
                long v = n < 0 ? 0 : points[n];
                double h = n<0 ? 2 : v<0 ? 28 : Math.Max(3,28*v/peak);
                Add(plot,new Border { Width=13,Height=h,CornerRadius=new CornerRadius(3),
                    Background=v<0 ? warn : accent,Opacity=n<0 ? .18 : .9,
                    ToolTip=n<0 ? null : v<0 ? "No reply" : v+" ms" },i*16.85,28-h);
            }
        };
        updates.Add(render);
        render();
    }
    static void CheckQuality()
    {
        var q = new LinkSamples();
        if (q.Jitter!=-1 || q.Loss!=-1) throw new InvalidDataException("Empty samples");
        foreach (int ms in new[]{10,16,-1,20,30}) q.Push(ms);
        if (q.Jitter!=8 || q.Loss!=20) throw new InvalidDataException("Loss or jitter");
        for (int i=0; i<24; i++) q.Push(-1);
        if (q.samples.Count!=24 || q.Loss!=100 || q.Jitter!=-1) throw new InvalidDataException("Sample expiry");
        Console.WriteLine("Rolling latency, jitter, missing replies and expiry passed");
    }
}
