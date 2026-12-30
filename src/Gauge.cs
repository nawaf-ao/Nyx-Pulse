using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using S = System.Windows.Shapes;

partial class Pulse
{
    static Point At(double radius, double degrees)
    {
        double a = degrees*Math.PI/180;
        return new Point(64 + radius*Math.Cos(a),64 + radius*Math.Sin(a));
    }
    static void GaugeArc(Canvas c, double radius, double start, double sweep, Brush brush, double thickness,
                         double opacity=1, bool round=true)
    {
        if (sweep <= 0) return;
        var fig = new PathFigure { StartPoint=At(radius,start), IsClosed=false };
        var r = new Size(radius,radius);
        fig.Segments.Add(new ArcSegment(At(radius,start+sweep),r,0,sweep>180,SweepDirection.Clockwise,true));
        var end=round ? PenLineCap.Round : PenLineCap.Flat;
        var path = new S.Path { Data=new PathGeometry(new[]{fig}), Stroke=brush, StrokeThickness=thickness,
            StrokeStartLineCap=end, StrokeEndLineCap=end, Opacity=opacity };
        Add(c,path,0,0);
    }
    static void GaugeLine(Canvas c, Point a, Point b, Brush color, double thickness, double opacity=1)
    {
        Add(c,new S.Line { X1=a.X, Y1=a.Y, X2=b.X, Y2=b.Y, Stroke=color, Opacity=opacity,
            StrokeThickness=thickness, StrokeStartLineCap=PenLineCap.Round, StrokeEndLineCap=PenLineCap.Round },0,0);
    }
    static void Dot(Canvas c, Point p, Brush color, double radius)
    {
        Add(c,new S.Ellipse { Width=radius*2,Height=radius*2,Fill=color },p.X-radius,p.Y-radius);
    }
    TextBlock MeterText(Canvas c, string text, double x, double y, double width, double size, Brush color,
                        bool bold=false, TextAlignment align=TextAlignment.Center, double opacity=1)
    {
        var t=Txt(c,text,x,y,size,bold);
        t.Foreground=color;
        t.Width=width;
        t.TextAlignment=align;
        t.Opacity=opacity;
        t.TextTrimming=TextTrimming.CharacterEllipsis;
        return t;
    }
    Brush MeterColor(int idx)
    {
        if (Onyx) return idx==0 ? OnyxBlue : idx==1 ? B("#C0CBFA") : idx==2 ? OnyxWarn : OnyxRed;
        return B((theme==1 ? new[]{"#00745B","#AD4826","#A96600","#C63935"} :
            new[]{"#71E9CC","#FFB48C","#FFD269","#FF787E"})[idx]);
    }
    FrameworkElement Dial(int style, Quota q, Brush brand)
    {
        var dial = new PercentDial(style,brand,ink,theme==1,Onyx,theme==4);
        dial.Set(q == null ? -1 : q.used);
        return dial;
    }
    static string Remaining(Quota q)
    {
        if(q==null) return "Waiting";
        if(q.reset==0) return q.minutes==300 && q.used==0 ? "No active session" : "Reset unknown";
        var t=TimeSpan.FromSeconds(q.reset-UnixNow());
        if(t.TotalMinutes<=0) return "Reset due";
        if(t.TotalDays>=1) return t.Days+"d "+t.Hours+"h";
        if(t.TotalHours>=1) return t.Hours+"h "+t.Minutes+"m";
        return (int)Math.Ceiling(t.TotalMinutes)+"m";
    }
    void MeterAction(Canvas parent, Canvas hit, double x, double y, string tip, Action click)
    {
        var control = new Button { Width=hit.Width,Height=hit.Height,Content=hit,ToolTip=tip,
                                   Cursor=Cursors.Hand,Padding=new Thickness(0),Background=Brushes.Transparent,
                                   BorderThickness=new Thickness(0),Focusable=false };
        control.Template = new ControlTemplate(typeof(Button)) {
            VisualTree = new FrameworkElementFactory(typeof(ContentPresenter)) };
        hit.Background=Brushes.Transparent;
        control.MouseEnter += (s,e) => hit.Opacity=.75;
        control.MouseLeave += (s,e) => hit.Opacity=1;
        control.Click += (s,e) => { e.Handled=true; click(); };
        Add(parent,control,x,y);
    }
    void RenderMeters(Canvas c,int style,bool embedded=false)
    {
        c.Children.Clear();
        bool light=theme==1;
        if (!embedded)
        {
            var surface=new LinearGradientBrush();
            surface.StartPoint=new Point(0,0); surface.EndPoint=new Point(1,.94);
            surface.GradientStops.Add(new GradientStop(((SolidColorBrush)B(light?"#FFFFFFFF":"#FF1A2B43")).Color,0));
            surface.GradientStops.Add(new GradientStop(((SolidColorBrush)B(light?"#FFF8FBFE":"#FF10192C")).Color,.56));
            surface.GradientStops.Add(new GradientStop(((SolidColorBrush)B(light?"#FFF1F5FA":"#FF292039")).Color,1));
            Add(c,new Border { Width=UsageWidth,Height=UsageHeight, CornerRadius=new CornerRadius(Onyx?13:24),
                BorderThickness=new Thickness(1),BorderBrush=Onyx?OnyxRule:B(light?"#20132033":"#42FFFFFF"),
                Background=Onyx?B("#111214"):theme==2 ? B("#DE0B162A") : surface },0,0);
            var symbol=new Canvas { Width=24,Height=24 };
            Add(symbol,new S.Path { Data=Geometry.Parse("M2 17A10 10 0 1 1 22 17 M12 14L17 8 M4 13h2 M12 4v2 M18 13h2"),
                Stroke=MeterColor(0),StrokeThickness=1.7,StrokeLineJoin=PenLineJoin.Round },0,0);
            Dot(symbol,new Point(12,14),MeterColor(0),2.1);
            Add(c,symbol,19,15);
            MeterText(c,"Plan usage",49,13,180,17,ink,true,TextAlignment.Left);
        }
        var enabled=EnabledProviders.ToArray();
        if (hideUsage || enabled.Length==0)
        {
            refreshLabel=null;
            MeterText(c,hideUsage?"Usage hidden":"No plan connected",0,99,UsageWidth,20,ink,true);
            if (!hideUsage)
            {
                var connect=new Canvas { Width=236,Height=38 };
                Add(connect,new Border { Width=236,Height=38,CornerRadius=new CornerRadius(10),
                    Background=MeterColor(0),Opacity=.15 },0,0);
                MeterText(connect,"Set up plan usage",0,8,236,15,MeterColor(0),true);
                MeterAction(c,connect,(UsageWidth-connect.Width)/2,144,"Open Integrations",()=>OpenCenter(5));
            }
            return;
        }
        for (int j=0;j<3;j++)
        {
            int id=j;
            var hit=new Canvas { Width=34,Height=30 };
            if(style==j)
                Add(hit,new Border { Width=32,Height=27,CornerRadius=new CornerRadius(8),
                    Background=Onyx?OnyxBlue:ink,Opacity=Onyx?.24:.13 },1,1);
            var icon=new Canvas { RenderTransform=new ScaleTransform(.15,.15),Opacity=style==j?1:.58 };
            if(j==0)
            {
                GaugeArc(icon,53,145,250,ink,11);
                GaugeLine(icon,new Point(64,64),At(36,312),ink,11);
                Dot(icon,new Point(64,64),ink,9);
            }
            else if (j==1) GaugeArc(icon,48,-90,310,ink,13);
            else for (int n=0;n<12;n++) GaugeArc(icon,48,30*n,20,ink,18,1,false);
            Add(hit,icon,7,5);
            MeterAction(c,hit,320+j*35,10,gaugeNames[j],()=>SelectGaugeStyle(id));
        }
        GaugeLine(c,new Point(20,47),new Point(422,47),ink,1,.13);
        var columns=new List<Tuple<Account,Quota,int>>();
        foreach (var a in enabled)
        {
            var list=a.data.Where(q=>!q.Expired).Select(q=>Tuple.Create(a,q,q.minutes)).ToList();
            foreach (int m in a.expected.Where(m=>!list.Any(t=>t.Item3==m))) list.Add(Tuple.Create(a,(Quota)null,m));
            if(list.Count==0) list.Add(Tuple.Create(a,(Quota)null,0));
            columns.AddRange(list.OrderBy(t=>t.Item3));
        }
        double width=418d/columns.Count;
        for(int n=0;n<columns.Count;n++)
        {
            var a=columns[n].Item1;
            var q=columns[n].Item2;
            var accent=MeterColor(a==providers[0]?0:1);
            double x=12+n*width;
            if(n>0 && columns[n-1].Item1!=a)
                GaugeLine(c,new Point(x,62),new Point(x,232),ink,1,.13);
            var col=new Canvas { Width=width, Height=191, Background=Brushes.Transparent };
            Add(c,col,x,54);
            if (!Onyx) MeterText(col,a.title,0,1,width,14,accent,true);
            else if (n==0 || columns[n-1].Item1!=a)
            {
                int count=columns.Count(t=>t.Item1==a);
                MeterText(c,a.title,x,55,width*count,14,accent,true).IsHitTestVisible=false;
            }
            double size=Math.Min(128,width-5);
            var dial=Dial(style,q,accent);
            dial.RenderTransform=new ScaleTransform(size/128,size/128);
            bool cached=q!=null && Cached(a,q);
            dial.Opacity = cached ? .5 : 1;
            Add(col,dial,(width-size)/2,22+(128-size)/2);
            int span=columns[n].Item3;
            string caption=span==0 ? (a.busy?"Checking…":"Unavailable") :
                (span==300?"5-hour":new Quota { minutes=span }.WindowName) + " limit";
            MeterText(col,caption,0,142,width,12,ink,true);
            var reset=q==null ? (a.busy?(span==0?"":"Checking…"):"Retry later") :
                (cached?"Cached · ":q.reset>0?"Reset in ":"")+Remaining(q);
            MeterText(col,reset,0,163,width,11.5,ink,false,TextAlignment.Center,.78);
            string source=a.key=="codex"?"ChatGPT / Codex":"Claude Code";
            col.ToolTip=q==null ? source+" · No current reading" :
                source+"   ·   "+(100-q.used).ToString("0.#")+"% remaining"+
                (q.reset>0?"\nResets "+DateTimeOffset.FromUnixTimeSeconds(q.reset).LocalDateTime.ToString("ddd, MMM d  ·  h:mm tt"):"")+
                "\nLast read "+ReadTime(a,q)+(cached?"  ·  Cached":"")+"\n"+
                Pace(HistoryFor(a,q.minutes,UnixNow()),UnixNow(),cached)+"\nClick for usage history";
        }
        GaugeLine(c,new Point(20,247),new Point(422,247),ink,1,.13);
        bool busy=enabled.Any(a=>a.busy);
        bool issue=enabled.Any(a=>a.failed);
        var at=enabled.Min(a=>a.last);
        string status=busy?"Updating limits…":issue?"Refresh failed · check readings":
            at==DateTime.MinValue?"Waiting for readings":"Updated "+at.ToLocalTime().ToString("h:mm tt");
        Dot(c,new Point(23,266),issue?MeterColor(2):MeterColor(0),3);
        MeterText(c,status,34,257,270,12,ink,false,TextAlignment.Left,.77);
        var refresh=new Canvas { Width=83, Height=30 };
        int wait = UsageWait();
        refreshLabel=MeterText(refresh,busy?"Checking…":wait>0?"Wait "+wait+"s":"↻  Refresh",
            0,5,80,12,ink,true,TextAlignment.Right,.85);
        MeterAction(c,refresh,342,252,"Refresh connected plans · minimum interval 30 seconds",RefreshUsage);
    }
}
