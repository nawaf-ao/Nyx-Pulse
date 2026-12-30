using System;
using System.IO;
using System.Linq;
using System.Globalization;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Threading.Tasks;
using S = System.Windows.Shapes;

partial class Pulse
{
    // Only sampled percentages and period timestamps. Raw replies stay in the CLI reader.
    sealed class LimitPoint
    {
        public string key;
        public int minutes;
        public long read, reset;
        public double used;
        public string Encode()
        {
            return string.Format(CultureInfo.InvariantCulture,"{0},{1},{2},{3},{4:0.###}",key,minutes,read,reset,used);
        }
        public static LimitPoint Parse(string line,long now)
        {
            var fields = line.Split(',');
            var p = new LimitPoint();
            if (fields.Length!=5 || (fields[0]!="codex" && fields[0]!="claude") ||
                !int.TryParse(fields[1],out p.minutes) || p.minutes<=0 || p.minutes>=1000000 ||
                !long.TryParse(fields[2],out p.read) || p.read<now-604800 || p.read>now ||
                !long.TryParse(fields[3],out p.reset) || (p.reset!=0 && (p.reset<p.read || p.reset>p.read+60L*p.minutes+180)) ||
                !double.TryParse(fields[4],NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out p.used) ||
                !(p.used>=0 && p.used<=100)) return null;
            p.key = fields[0];
            return p;
        }
    }
    const int SampleLimit=9400;
    readonly List<LimitPoint> limitHistory = new List<LimitPoint>();
    string LimitHistoryFile { get { return System.IO.Path.Combine(Home,"plan-history.csv"); } }
    bool savingLimits, historyPending;
    readonly object usageHistoryLock=new object();
    int usageHistoryEpoch;
    void LoadLimitHistory()
    {
        if (test || !EnabledProviders.Any()) return;
        long now=UnixNow();
        var allowed=new HashSet<string>(EnabledProviders.Select(a=>a.key));
        foreach (var path in new[]{ LimitHistoryFile,LimitHistoryFile+".bak" })
            try
            {
                if (!File.Exists(path) || new FileInfo(path).Length>600000) continue;
                var points=File.ReadLines(path).Take(SampleLimit).Select(x=>LimitPoint.Parse(x,now))
                    .Where(p=>p!=null && allowed.Contains(p.key)).OrderBy(p=>p.read).ToArray();
                if (points.Length==0) continue;
                limitHistory.AddRange(points);
                return;
            }
            catch (Exception e) { Log.Fail("history.read",e); }
    }
    void RecordLimits(Account account,Quota[] fresh)
    {
        if (hideUsage || !UsageEnabled(account.key)) return;
        long now=UnixNow();
        limitHistory.RemoveAll(p=>p.read<now-604800 || p.read>now);
        foreach (var q in fresh.Where(q=>!q.held && !q.Expired))
        {
            var last=limitHistory.LastOrDefault(p=>p.key==account.key && p.minutes==q.minutes);
            // Repeated manual refreshes do not overweight the trend.
            if (last!=null && now-last.read<240 && Math.Abs(last.reset-q.reset)<=120)
                limitHistory.Remove(last);
            limitHistory.Add(new LimitPoint { key=account.key, minutes=q.minutes, read=now, reset=q.reset, used=q.used });
        }
        if (limitHistory.Count>SampleLimit) limitHistory.RemoveRange(0,limitHistory.Count-SampleLimit);
        if (!test) PersistLimits();
    }
    void PersistLimits()
    {
        if (savingLimits) { historyPending=true; return; }
        savingLimits=true;
        historyPending=false;
        var snapshot=limitHistory.ToArray();
        string path=LimitHistoryFile;
        int epoch=usageHistoryEpoch;
        Task.Run(() =>
        {
            try
            {
                var lines=snapshot.Select(p=>p.Encode()).ToArray();
                lock (usageHistoryLock)
                    if (epoch==usageHistoryEpoch) Atomic(path,lines);
                Log.Ok("history.write");
            }
            catch (Exception e) { Log.Fail("history.write",e); }
            if (!Dispatcher.HasShutdownStarted) Dispatcher.BeginInvoke(new Action(() =>
            {
                savingLimits=false;
                if (historyPending) PersistLimits();
            }));
        });
    }
    // A disconnect is destructive for that provider only. Invalidate any older
    // async writer before replacing its snapshot and removing the recovery copy.
    void ForgetDisabledHistory()
    {
        var allowed=new HashSet<string>(EnabledProviders.Select(a=>a.key));
        if (allowed.Count==providers.Length) return;
        limitHistory.RemoveAll(p=>!allowed.Contains(p.key));
        if (test) return;
        lock (usageHistoryLock)
        {
            usageHistoryEpoch++;
            historyPending=false;
            var path=LimitHistoryFile;
            try
            {
                if (limitHistory.Count==0) File.Delete(path);
                else Atomic(path,limitHistory.Select(p=>p.Encode()).ToArray());
                File.Delete(path+".bak");
                File.Delete(path+".new");
            }
            catch (Exception ex)
            {
                Log.Fail("history.disconnect",ex);
                MessageBox.Show("Pulse could not remove all saved plan history. Check the local data folder.");
            }
        }
    }
    static bool SamePeriod(LimitPoint a,LimitPoint b)
    {
        return a.read<b.read && b.used>=a.used && Math.Abs(a.reset-b.reset)<=120 &&
            (a.reset==0 || b.read<a.reset);
    }
    static string Pace(LimitPoint[] points, long now, bool cached)
    {
        if (cached || points.Length==0) return "Waiting for a fresh reading";
        var end=points[points.Length-1];
        if (now-end.read>900 || end.read>now || (end.reset>0 && end.reset<=now)) return "Waiting for a fresh reading";
        if (end.used>=100) return "Limit reached";
        if (end.reset==0) return end.used==0 ? "No active session" : "Waiting for reset time";
        int i=points.Length-1;
        long horizon=end.minutes<=300 ? 3600 : 86400;
        while (i>0 && end.read-points[i-1].read<=horizon && points[i].read-points[i-1].read<=1800 &&
            SamePeriod(points[i-1],points[i])) i--;
        var start=points[i];
        long elapsed=end.read-start.read;
        if (points.Length-i<3 || elapsed<600) return "Learning pace · needs 3 readings over 10 min";
        double gain=end.used-start.used;
        if (gain<1) return "Too little change to estimate";
        double seconds=(100-end.used)*elapsed/gain;
        if (seconds >= end.reset-end.read) return "On pace to stay below the limit until reset";
        if (seconds <= now-end.read) return "Near the limit · waiting for an update";
        var at=DateTimeOffset.FromUnixTimeSeconds(end.read+(long)Math.Ceiling(seconds)).LocalDateTime;
        string format=regionalTime.Contains("h")?"h:mm tt":"HH:mm";
        return "At this pace, 100% around "+at.ToString(at.Date==DateTime.Today?format:"ddd "+format);
    }
    LimitPoint[] HistoryFor(Account a,int minutes,long now)
    {
        if (hideUsage || !UsageEnabled(a.key)) return new LimitPoint[0];
        long span=minutes<=300 ? 18000 : 604800;
        return limitHistory.Where(p=>p.key==a.key && p.minutes==minutes && p.read>=now-span && p.read<=now).ToArray();
    }
    void DrawLimitHistory(Canvas c)
    {
        c.Children.Clear();
        if (hideUsage || !EnabledProviders.Any()) { c.Height=0; return; }
        long now=UnixNow();
        MeterText(c,"Usage over time",0,0,242,16,ink,true,TextAlignment.Left);
        MeterText(c,"Estimates from recent activity",240,3,250,12,ink,false,TextAlignment.Right,.72);
        double y=35;
        foreach (var a in EnabledProviders)
        {
            var spans=a.expected.Concat(a.data.Select(q=>q.minutes)).Concat(
                limitHistory.Where(p=>p.key==a.key && p.read>=now-604800).Select(p=>p.minutes)).Distinct().OrderBy(m=>m).Take(2).ToArray();
            foreach (int span in spans)
            {
                var q=a.data.FirstOrDefault(x=>x.minutes==span && !x.Expired);
                var points=HistoryFor(a,span,now);
                bool cached=q==null || Cached(a,q);
                Brush color=MeterColor(a==providers[0]?0:1);
                MeterText(c,a.title+"   ·   "+new Quota{minutes=span}.WindowName,0,y,300,14,color,true,TextAlignment.Left);
                MeterText(c,q==null?"—":q.used.ToString("0.#")+"% used"+(cached?" · cached":""),299,y,190,13,ink,true,TextAlignment.Right);
                var plot=new Canvas { Width=489, Height=54, ClipToBounds=true };
                Add(c,plot,0,y+24);
                Add(plot,new Border { Width=489,Height=54,Background=color,Opacity=.07,CornerRadius=new CornerRadius(7) },0,0);
                GaugeLine(plot,new Point(6,27),new Point(483,27),ink,1,.1);
                if (points.Length>0)
                {
                    long first=points[0].read;
                    double range=Math.Max(600,now-first);
                    var trace=new StreamGeometry();
                    Point last=new Point();
                    using (var ctx=trace.Open())
                        for (int i=0; i<points.Length; i++)
                        {
                            var p=points[i];
                            last=new Point(6+477*(p.read-first)/range,49-.44*p.used);
                            if (i==0 || !SamePeriod(points[i-1],p) || p.read-points[i-1].read>1800)
                            {
                                ctx.BeginFigure(last,false,false);
                                ctx.LineTo(new Point(last.X+.5,last.Y),true,false);
                            }
                            else ctx.LineTo(last,true,false);
                        }
                    trace.Freeze();
                    Add(plot,new S.Path { Data=trace,Stroke=color,StrokeThickness=2,StrokeLineJoin=PenLineJoin.Round },0,0);
                    Dot(plot,last,color,3.4);
                    plot.ToolTip="0–100%   ·   "+points.Length+" readings since "+
                        DateTimeOffset.FromUnixTimeSeconds(first).LocalDateTime.ToString("ddd h:mm tt")+
                        "\nGaps indicate resets, drops or missing samples.";
                }
                string label=points.Length<2 ? "Collecting" :
                    "From "+DateTimeOffset.FromUnixTimeSeconds(points[0].read).LocalDateTime.ToString("ddd HH:mm");
                MeterText(c,Pace(points,now,cached),0,y+84,385,12.5,ink,false,TextAlignment.Left);
                MeterText(c,label,383,y+84,106,12,ink,false,TextAlignment.Right,.72);
                y+=119;
            }
        }
        if (y==35) { Txt(c,"Collecting the first samples…",0,y,13); y+=40; }
        GaugeLine(c,new Point(0,y),new Point(489,y),ink,1,.15);
        c.Height=y+14;
    }
}
