using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using F = System.Windows.Forms;

partial class Pulse
{
    // Retained graphics allow the needle to move without rebuilding a tree of WPF elements.
    sealed class PercentDial : FrameworkElement
    {
        readonly int kind;
        readonly bool onyx, lens;
        readonly Brush brand, text, amber, red, hub;
        readonly DrawingGroup face = new DrawingGroup();
        readonly Dictionary<string, FormattedText> labels = new Dictionary<string, FormattedText>();
        double current = -1;
        public PercentDial(int style, Brush color, Brush inkColor, bool light, bool onyx = false,bool glassFace=false)
        {
            Width = Height = 128;
            kind=style; brand=color; text=inkColor;
            this.onyx = onyx; lens=glassFace;
            amber=B(onyx ? "#FFE269" : light ? "#A96600" : "#FFD269");
            red=B(onyx ? "#FF6277" : light ? "#C63935" : "#FF787E");
            hub=B(lens?"#5809192F":onyx ? "#191B1E" : light ? "#FFFFFF" : "#17243B");
            using (var dc=face.Open()) DrawFace(dc);
            face.Freeze();
        }
        public void Set(double value)
        {
            double v = double.IsNaN(value) || value < 0 ? -1 : Math.Round(Math.Min(100,value),1);
            if (v==current) return;
            current=v;
            InvalidateVisual();
        }
        static Point Pt(double radius, double angle)
        {
            double radians=angle*Math.PI/180;
            return new Point(64+radius*Math.Cos(radians),64+radius*Math.Sin(radians));
        }
        static Pen Stroke(Brush brush,double width,bool round=true)
        {
            var cap=round ? PenLineCap.Round : PenLineCap.Flat;
            var pen=new Pen(brush,width) { StartLineCap=cap, EndLineCap=cap };
            if(pen.CanFreeze) pen.Freeze();
            return pen;
        }
        static void Arc(DrawingContext dc,double radius,double start,double sweep,Brush color,double stroke,bool round=true)
        {
            if(sweep<=0) return;
            var path=new StreamGeometry();
            using (var g=path.Open())
            {
                g.BeginFigure(Pt(radius,start),false,false);
                g.ArcTo(Pt(radius,start+sweep),new Size(radius,radius),0,sweep>180,SweepDirection.Clockwise,true,false);
            }
            path.Freeze();
            dc.DrawGeometry(null,Stroke(color,stroke,round),path);
        }
        void Label(DrawingContext dc,string s,Point center,double size,Brush color)
        {
            string key=size.ToString(CultureInfo.InvariantCulture)+"|"+s;
            FormattedText ft;
            if(!labels.TryGetValue(key,out ft))
            {
                ft=new FormattedText(s,CultureInfo.InvariantCulture,FlowDirection.LeftToRight,
                    new Typeface(onyx ? OnyxFont : new FontFamily("Segoe UI"),FontStyles.Normal,FontWeights.SemiBold,FontStretches.Normal),size,color,VisualTreeHelper.GetDpi(this).PixelsPerDip);
                if(labels.Count>=48) labels.Clear();
                labels[key]=ft;
            }
            dc.DrawText(ft,new Point(center.X-ft.Width/2,center.Y-ft.Height/2));
        }
        // Liquid instrument face. The stationary dial and calibrated ticks are
        // retained. Only the progress, needle and readout repaint on a sample.
        static readonly Brush Bowl=LightAcross(1.29,"#C8101D37","#8E152842","#6C20304C","#85576C91");
        static readonly Brush Cap=LightAcross(1.25,"#FBFFFFFF","#FFBFD2E8","#FF536884","#FFE9F7FF");
        void DrawLensFace(DrawingContext dc)
        {
            var center=new Point(64,64);
            dc.DrawEllipse(B("#32071932"),null,new Point(64,65.8),62,62);
            dc.DrawEllipse(Bowl,Stroke(LensEdge,1.05),center,62,62);
            dc.DrawEllipse(LensSheen,Stroke(InnerRim,1.65),center,60.65,60.65);
            dc.DrawEllipse(Skylight,null,center,59.4,59.4);
            dc.DrawEllipse(null,Stroke(B("#32F7FDFF"),.8),center,58,58);
            if(kind==0)
            {
                Arc(dc,53,140,260,B("#56031224"),8.6);
                Arc(dc,53,140,260,B("#4CB9D9FA"),6.6);
                for(int k=0;k<=40;k++)
                {
                    double angle=140+k*6.5;
                    bool major=k%5==0;
                    var color=k>=36?red:k>=31?amber:major?text:B("#9EDEEFFB");
                    dc.DrawLine(Stroke(color,major?1.6:.8),Pt(major?40:44,angle),Pt(47,angle));
                }
                for(int k=0;k<5;k++) Label(dc,(25*k).ToString(),Pt(33,140+65*k),8.7,text);
            }
            else
            {
                if(kind==1) Arc(dc,50,-90,359.99,B("#39010F22"),10);
                else for(int k=0;k<50;k++) Arc(dc,50,-90+k*7.2,4.75,B("#35E6FAFF"),12,false);
                dc.DrawEllipse(B("#21091831"),Stroke(InnerRim,1.1),center,40,40);
                Label(dc,"USED",new Point(64,82),10,B("#D7F2FF"));
            }
        }
        void LensValue(DrawingContext dc,double f,Brush color)
        {
            var center=new Point(64,64);
            if(kind==0)
            {
                double angle=140+f*260;
                if(current>=0)
                {
                    Arc(dc,53,140,f*260,color,6.6);
                    Arc(dc,54.8,140,f*260,B("#AAFFFFFF"),.9);
                    var tip=Pt(53,angle);
                    dc.DrawEllipse(color,Stroke(B("#DDFFFFFF"),1.35),tip,4,4);
                    dc.DrawEllipse(Brushes.White,null,tip,1.45,1.45);
                    // Keep the five scale labels unobstructed when pointing at a mark.
                    bool nearLabel=Math.Abs(f*4-Math.Round(f*4))<.26;
                    var pointer=new StreamGeometry();
                    using(var g=pointer.Open())
                    {
                        g.BeginFigure(Pt(nearLabel?24:43,angle),true,true);
                        g.LineTo(Pt(2.65,angle+90),true,false);
                        g.LineTo(Pt(9,angle+180),true,false);
                        g.LineTo(Pt(2.65,angle-90),true,false);
                    }
                    pointer.Freeze();
                    dc.DrawGeometry(color,Stroke(B("#93FFFFFF"),.55),pointer);
                    dc.DrawEllipse(Cap,Stroke(B("#99091728"),.8),center,5.3,5.3);
                    dc.DrawEllipse(B("#101D33"),null,center,3.5,3.5);
                    dc.DrawEllipse(color,null,center,1.55,1.55);
                }
            }
            else if(kind==1 && f>0)
            {
                Arc(dc,50,-90,359.99*f,color,9.5);
                Arc(dc,52.5,-90,359.99*f,B("#80FFFFFF"),1.1);
                var tip=Pt(50,-90+360*f);
                dc.DrawEllipse(color,Stroke(Brushes.White,1.4),tip,4.8,4.8);
                dc.DrawEllipse(Brushes.White,null,tip,1.9,1.9);
            }
            else if(kind==2)
                for(int k=0;k<50 && k<50*f;k++)
                    Arc(dc,50,-90+k*7.2,4.75*Math.Min(1,50*f-k),k>=45?red:k>=38?amber:brand,12,false);
            string value=current<0?"—":current.ToString("0.#")+"%";
            Label(dc,value,new Point(64,kind==0?98:57),value.Length>4?19:kind==0?24:26,Brushes.White);
        }
        void DrawFace(DrawingContext dc)
        {
            if(lens) {DrawLensFace(dc);return;}
            if (onyx)
            {
                var center = new Point(64,64);
                dc.DrawEllipse(hub,Stroke(B("#2A2D32"),1),center,62,62);
                if (kind == 0) dc.DrawEllipse(B("#111214"),null,center,37,37);
                else
                    for (int i = 0; i < 60; i++)
                        dc.DrawLine(Stroke(i % 5 == 0 ? B("#A9AFB8") : B("#53575F"),1),
                                    Pt(i % 5 == 0 ? 37 : 39,i*6), Pt(41,i*6));
            }
            dc.PushOpacity(.14);
            if (kind==0) Arc(dc,55,142,256,text,5);
            if (kind==1) Arc(dc,51,-90,359.99,text,8);
            if (kind==2)
                for(int n=0;n<50;n++) Arc(dc,51,-90+n*7.2,4.9,text,12,false);
            dc.Pop();
            if (kind==0)
            {
                Arc(dc,60,142+256*.76,256*.13,amber,2);
                Arc(dc,60,142+256*.905,256*.095,red,2);
                for (int k=0;k<=40;k++)
                {
                    double a = 142+256*k/40d;
                    bool major=k%5==0;
                    dc.PushOpacity(major?.90:.42);
                    dc.DrawLine(Stroke(k>=36?red:text,major?1.7:.85),Pt(major?40:46,a),Pt(49,a));
                    dc.Pop();
                }
                for(int k=0;k<5;k++)
                    Label(dc,(25*k).ToString(),Pt(33,142+64*k),8.5,text);
            }
            else Label(dc,"USED",new Point(64,82),10,onyx ? B("#A9AFB8") : text);
        }
        protected override void OnRender(DrawingContext dc)
        {
            dc.DrawDrawing(face);
            double f=Math.Max(0,current)/100;
            var color=f>=.9?red:f>=.75?amber:brand;
            if(lens){LensValue(dc,f,color);return;}
            var center=new Point(64,64);
            if(kind==0)
            {
                Arc(dc,55,142,256*f,color,5.5);
                if(current>=0)
                {
                    double a=142+256*f;
                    var shape=new StreamGeometry();
                    using(var g=shape.Open())
                    {
                        g.BeginFigure(Pt(46,a),true,true);
                        g.LineTo(Pt(3,a+90),true,false);
                        g.LineTo(Pt(9,a+180),true,false);
                        g.LineTo(Pt(3,a-90),true,false);
                    }
                    shape.Freeze();
                    dc.DrawGeometry(color,null,shape);
                    // Keep scale labels legible as the pointer crosses them.
                    int mark=(int)Math.Round(f*4);
                    if (Math.Abs(f*4-mark)<.18)
                    {
                        var p=Pt(33,142+64*mark);
                        dc.DrawRoundedRectangle(hub,null,new Rect(p.X-8,p.Y-5,16,10),3,3);
                        Label(dc,(25*mark).ToString(),p,8.5,text);
                    }
                }
                dc.DrawEllipse(color,null,center,6,6);
                dc.DrawEllipse(hub,null,center,3,3);
            }
            if(kind==1 && f>0)
            {
                Arc(dc,51,-90,359.99*f,color,8);
                var tip=Pt(51,-90+360*f);
                dc.DrawEllipse(color,null,tip,5,5);
                dc.DrawEllipse(hub,null,tip,2.3,2.3);
            }
            if(kind==2)
                for(int k=0;k<50 && k<50*f;k++)
                    Arc(dc,51,-90+k*7.2,4.9*Math.Min(1,50*f-k),k>=45?red:k>=38?amber:brand,12,false);
            string value=current<0?"—":current.ToString("0.#")+"%";
            Label(dc,value,new Point(64,kind==0?103:56),value.Length>4?20:kind==0?24:27,text);
        }
    }

    // Stable preference order, independent of which cards are visible or detached.
    static readonly int[] meterIds = { 0, 1, 3, 4 };
    static readonly string[] designs = { "Graph", "Speedometer", "Ring", "Segments", "Compact strip", "Core rings" };
    const int AllMeters = -1;
    readonly Dictionary<int, Action> meterChanges = new Dictionary<int, Action>();
    readonly Dictionary<int, F.ToolStripMenuItem> meterChoices = new Dictionary<int, F.ToolStripMenuItem>();
    Dictionary<int, int> meterStyles;
    bool meterStyleChanged;
    int selectedMeter;
    F.ToolStripMenuItem cardDesign;
    string MeterFile { get { return System.IO.Path.Combine(Home, "meter-style.txt"); } }

    Dictionary<int, int> ReadMeterStyles()
    {
        foreach (var path in new[] { MeterFile, MeterFile + ".bak" })
        {
            try
            {
                if (!File.Exists(path) || new FileInfo(path).Length > 128) continue;
                var lines = File.ReadAllLines(path);
                // Earlier versions stored a single choice for every percentage card.
                if (lines.Length != 1 && lines.Length != meterIds.Length) continue;
                var result = new Dictionary<int, int>();
                for (int n = 0; n < meterIds.Length; n++)
                {
                    int style;
                    if (!int.TryParse(lines[lines.Length == 1 ? 0 : n], out style) ||
                        style < 0 || style >= designs.Length) break;
                    result[meterIds[n]] = style;
                }
                if (result.Count == meterIds.Length) return result;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return meterIds.ToDictionary(id => id, id => Edition == "" ? 0 : 1);
    }
    static string MeterName(int id) { return id == 1 ? "RAM" : name[id]; }

    F.ToolStripMenuItem DesignMenu(string title, Action<int> choose)
    {
        var group = new F.ToolStripMenuItem(title);
        for (int n = 0; n < designs.Length; n++)
        {
            int style = n;
            group.DropDownItems.Add(designs[n], null, (s, e) => choose(style));
        }
        return group;
    }
    static void MarkDesign(F.ToolStripMenuItem group, int style)
    {
        for (int n = 0; n < group.DropDownItems.Count; n++)
            ((F.ToolStripMenuItem)group.DropDownItems[n]).Checked = style == n;
    }
    void MarkMeterChoices()
    {
        foreach (int id in meterIds)
            MarkDesign(meterChoices[id], meterStyles[id]);
        int shared = meterStyles[meterIds[0]];
        MarkDesign(meterChoices[AllMeters], meterStyles.Values.All(x => x == shared) ? shared : -1);
    }
    void SelectMeterMenu(int id)
    {
        selectedMeter = id;
        cardDesign.Text = MeterName(id) + " design";
        MarkDesign(cardDesign, meterStyles[id]);
        cardDesign.Available = true;
    }
    void MeterMenu()
    {
        var group = new F.ToolStripMenuItem("Widget designs");
        foreach (int id in meterIds)
        {
            var item = DesignMenu(MeterName(id), style => SetMeterStyle(id, style));
            meterChoices.Add(id, item);
            group.DropDownItems.Add(item);
        }
        group.DropDownItems.Add(new F.ToolStripSeparator());
        var all = DesignMenu("All four", style => SetMeterStyle(AllMeters, style));
        meterChoices.Add(AllMeters, all);
        group.DropDownItems.Add(all);
        menu.Items.Insert(3, group);
        MarkMeterChoices();

        // A shortcut for the card under the pointer, including detached cards.
        cardDesign = DesignMenu("", style => SetMeterStyle(selectedMeter, style));
        menu.Items.Insert(0, cardDesign);
        cardDesign.Available = false;
        menu.Closed += (s, e) => cardDesign.Available = false;
    }
    void SetMeterStyle(int target, int style)
    {
        bool reflow=false;
        foreach (int id in meterIds)
        {
            if ((target != AllMeters && target != id) || meterStyles[id] == style) continue;
            reflow |= style >= StripStyle || meterStyles[id] >= StripStyle || BlackPanel || boardMode!=0 || cardThemes[id]>=0 || theme>=4;
            meterStyles[id] = style;
            meterStyleChanged = true;
            Action change;
            if (!reflow && meterChanges.TryGetValue(id, out change)) change();
        }
        if (reflow) Layout();
        MarkMeterChoices();
        if (cardDesign.Available) MarkDesign(cardDesign, meterStyles[selectedMeter]);
        if (meterStyleChanged) ScheduleLayoutSave();
    }
    void Metric(Canvas card,int id,double x,double width)
    {
        card.ToolTip="Waiting for readings";
        card.ToolTipOpening+=(s,e)=>
        {
            var samples=r[id].hist;
            card.ToolTip=samples.Count==0?"No recent readings":
                "Last "+samples.Count+" samples    ·    Average "+samples.Average().ToString("0.#")+
                "%    ·    Peak "+samples.Max().ToString("0.#")+"%";
        };
        card.MouseRightButtonUp += (s, e) =>
        {
            e.Handled = true;
            SelectMeterMenu(id);
            menu.Show(F.Cursor.Position);
        };
        if (meterStyles[id]>=StripStyle)
        {
            AlternateMeter(card,id);
            return;
        }
        var graphLayer=new Canvas { Width=card.Width,Height=card.Height };
        Add(card,graphLayer,0,0);
        var big=Txt(graphLayer,"",x,Onyx ? 41 : 45,Onyx ? 38 : 36,true);
        TextBlock peak = null;
        if (Onyx)
        {
            peak = Txt(graphLayer,"",card.Width-96,18,11.5);
            peak.Width = 78;
            peak.TextAlignment = TextAlignment.Right;
            peak.Foreground = OnyxMuted;
        }
        var unit=Txt(graphLayer,"",x,65,17,true);
        if (Onyx) unit.Foreground=OnyxMuted;
        else unit.Opacity=.8;
        var graph=Graph(graphLayer,id,x,116,width,50);
        var sub=Txt(card,"",x,100,12);
        sub.Width=width; sub.TextTrimming=TextTrimming.CharacterEllipsis;
        if (Onyx) sub.Foreground=OnyxMuted;
        else sub.Opacity=.88;
        PercentDial gauge=null;
        Action update=()=>
        {
            var sample=r[id];
            sub.Text=sample.sub;
            if(gauge!=null) { gauge.Set(sample.val<0?-1:Math.Round(sample.val)); return; }
            if (peak != null) peak.Text = sample.hist.Count == 0 ? "" : "Peak  " + sample.hist.Max().ToString("0") + "%";
            big.Text=sample.text;
            unit.Text=sample.unit;
            big.Measure(new Size(999,100));
            Canvas.SetLeft(unit,x+big.DesiredSize.Width-1);
            graph();
        };
        Action change=()=>
        {
            int meterStyle = meterStyles[id];
            if(gauge!=null) { card.Children.Remove(gauge); gauge=null; }
            graphLayer.Visibility=meterStyle==0?Visibility.Visible:Visibility.Collapsed;
            sub.TextAlignment=meterStyle==0?TextAlignment.Left:TextAlignment.Center;
            Canvas.SetTop(sub,meterStyle == 0 ? (Onyx ? 91 : 100) : 157);
            if(meterStyle>0)
            {
                gauge=new PercentDial(meterStyle-1,Accent(id),ink,theme==1,Onyx,theme==4);
                double factor = Onyx ? .90 : .96;
                gauge.RenderTransform=new ScaleTransform(factor,factor);
                Add(card,gauge,(card.Width-128*factor)/2,Onyx ? 40 : 38);
            }
            update();
        };
        meterChanges.Add(id, change);
        updates.Add(update);
        change();
    }
}
