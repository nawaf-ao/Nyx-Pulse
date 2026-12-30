using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using S = System.Windows.Shapes;

partial class Pulse
{
    const int StripStyle=4, CoreStyle=5;
    bool BlackPanel { get { return oled && SupportsOled(theme); } }

    // Four channels share a scale. Only the changed paths and labels are redrawn.
    sealed class CoreRings : Canvas
    {
        readonly double[] last={-2,-2,-2,-2};
        readonly TextBlock[] percentages=new TextBlock[4];
        readonly S.Path[] arcs=new S.Path[4];
        readonly Border[] bars=new Border[4];
        readonly TextBlock center;
        readonly int focusIndex;
        static readonly string[] captions={"CPU","RAM","GPU","VRAM"};
        static Point Polar(double radius,double angle)
        {
            return new Point(85+Math.Sin(angle)*radius,82-Math.Cos(angle)*radius);
        }
        static StreamGeometry Ring(double radius,double fraction)
        {
            var path=new StreamGeometry();
            using (var p=path.Open())
            {
                p.BeginFigure(Polar(radius,0),false,false);
                var size=new Size(radius,radius);
                if (fraction>.5) p.ArcTo(Polar(radius,Math.PI),size,0,false,SweepDirection.Clockwise,true,false);
                p.ArcTo(Polar(radius,Math.PI*2*fraction),size,0,false,SweepDirection.Clockwise,true,false);
            }
            path.Freeze();
            return path;
        }
        TextBlock Label(double left,double top,double width,double size,Brush color,bool middle)
        {
            var label=new TextBlock { Width=width, FontFamily=OnyxFont, Foreground=color,
                FontSize=size,FontWeight=FontWeights.SemiBold,TextAlignment=middle?TextAlignment.Center:TextAlignment.Left };
            Add(this,label,left,top);
            return label;
        }
        public CoreRings(int id,bool light)
        {
            focusIndex=Array.IndexOf(meterIds,id);
            if (focusIndex<0) throw new ArgumentOutOfRangeException("id");
            Width=442; Height=164; IsHitTestVisible=false;
            var accent=light?new[]{"#185FC8","#14786C","#7347B7","#8A5B09"}:
                new[]{"#84B3FF","#67D6BA","#BFABFF","#FFE283"};
            Brush track=B(light?"#15122034":"#22BACBE6"), text=B(light?"#172136":"#F6F7F9");
            for(int n=0;n<4;n++)
            {
                var color=B(accent[n]);
                double radius=63-10*n, y=13+35*n;
                Add(this,new S.Ellipse {Width=radius*2,Height=radius*2,Stroke=track,StrokeThickness=7},85-radius,82-radius);
                arcs[n]=new S.Path {Stroke=color,StrokeThickness=7,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round};
                Add(this,arcs[n],0,0);
                Add(this,new S.Ellipse {Width=6,Height=6,Fill=color},180,y+7);
                Label(194,y,105,13,n==focusIndex?color:text,false).Text=captions[n];
                percentages[n]=Label(340,y,78,14,text,false);
                percentages[n].TextAlignment=TextAlignment.Right;
                Add(this,new Border {Background=track,CornerRadius=new CornerRadius(2),Height=3,Width=224},194,y+23);
                bars[n]=new Border {Background=color,Height=3,Width=0,CornerRadius=new CornerRadius(2)};
                Add(this,bars[n],194,y+23);
            }
            Label(54,62,62,11,B(accent[focusIndex]),true).Text=captions[focusIndex];
            center=Label(54,76,62,18,text,true);
            Set(-1,-1,-1,-1);
        }
        void UpdateBand(int n,double value)
        {
            double next=double.IsNaN(value)||value<0?-1:Math.Round(Math.Min(100,value));
            if(last[n]==next) return;
            last[n]=next;
            string label=next<0?"—":next.ToString("0",CultureInfo.InvariantCulture)+"%";
            percentages[n].Text=label;
            if(n==focusIndex) center.Text=label;
            bars[n].Width=Math.Max(0,next)*2.24;
            arcs[n].Data=next<=0?null:Ring(63-10*n,next/100);
        }
        public void Set(double cpu,double ram,double gpu,double vram)
        {
            UpdateBand(0,cpu);UpdateBand(1,ram);UpdateBand(2,gpu);UpdateBand(3,vram);
        }
    }

    void AlternateMeter(Canvas card,int id)
    {
        Action update;
        if(meterStyles[id]==CoreStyle)
        {
            var rings=new CoreRings(id,theme==1);
            Add(card,rings,0,0);
            update=()=>rings.Set(r[0].val,r[1].val,r[3].val,r[4].val);
        }
        else
        {
            bool wide=card.Width>300;
            var val=Txt(card,"",card.Width-89,wide?18:9,wide?27:21,true);
            val.TextAlignment=TextAlignment.Right;
            val.Width=71;
            var meta=wide?Txt(card,"",20,43,12):null;
            if(wide)
            {
                meta.Width=154;
                meta.TextTrimming=TextTrimming.CharacterEllipsis;
                if(Onyx) meta.Foreground=OnyxMuted;
            }
            var graph=wide?Graph(card,id,186,20,155,36):Graph(card,id,18,46,178,16);
            update=()=>
            {
                val.Text=r[id].text+r[id].unit;
                if(wide) meta.Text=r[id].sub;
                graph();
            };
        }
        meterChanges.Add(id,update);
        updates.Add(update);
        update();
    }
    internal static int ShiftOffset(long minute)
    {
        switch(minute & 3) {case 1:return 1; case 3:return -1; default:return 0;}
    }
    internal static double IdleFactor(double idleSeconds,bool hovering,bool alert)
    {
        return hovering || alert || idleSeconds<45 ? 1 : .64;
    }
    internal static int HeatBand(double value)
    {
        return value>=90 ? 2 : value>=75 ? 1 : 0;
    }
    void DisplayEffects(Canvas card,int id)
    {
        bool heat=heatEdges && SmallMeter(id);
        if(!BlackPanel && !autoDim && !heat) return;
        var tint=card.Children.OfType<Border>().First();
        var original=tint.BorderBrush;
        TranslateTransform shift=null;
        if(BlackPanel)
        {
            // Move only the artwork. Keep the hit box, saved coordinates and outline fixed.
            shift=new TranslateTransform();
            var layer=new Canvas { Width=card.Width,Height=card.Height,RenderTransform=shift };
            var contents=card.Children.Cast<UIElement>().Skip(1).ToArray();
            card.Children.Clear();
            card.Children.Add(tint);
            foreach(var child in contents) layer.Children.Add(child);
            Add(card,layer,0,0);
        }
        long lastTouch=SensorNow;
        Action update=()=>
        {
            if(shift!=null)
            {
                long minute=DateTime.UtcNow.Ticks/TimeSpan.TicksPerMinute;
                shift.X=ShiftOffset(minute); shift.Y=ShiftOffset(minute+1);
            }
            int band=heat?HeatBand(r[id].val):0;
            if(heat)
            {
                tint.BorderBrush=band==2?B(theme==1?"#B1223A":"#FF6277"):
                    band==1?B(theme==1?"#A06000":"#FFE269"):card.IsMouseOver && Onyx?B("#536B90"):original;
                tint.BorderThickness=new Thickness(band>0?2:1);
            }
            if(autoDim)
            {
                long now=SensorNow;
                bool alert=band==2 || sent.Count>0 || held.Count>0 || (DateTime.UtcNow-lastAlert).TotalSeconds<15;
                if(card.IsMouseOver || alert) lastTouch=now;
                card.Opacity=opacity[id]*IdleFactor((now-lastTouch)/(double)System.Diagnostics.Stopwatch.Frequency,card.IsMouseOver,alert);
            }
        };
        card.MouseEnter+=(s,e)=>update();
        card.MouseLeave+=(s,e)=>{lastTouch=SensorNow;update();};
        updates.Add(update);
        update();
    }

    void CheckVisualModes()
    {
        if(HeatBand(-1)!=0 || HeatBand(75)!=1 || HeatBand(90)!=2 ||
           IdleFactor(60,false,false)>=1 || IdleFactor(60,true,false)!=1 || IdleFactor(60,false,true)!=1 ||
           Enumerable.Range(0,60).Any(x=>Math.Abs(ShiftOffset(x))>1))
            throw new InvalidDataException("Display effects");
        bool priorBlack=oled,priorDim=autoDim,priorHeat=heatEdges;
        int priorTheme=theme;
        var prior=meterStyles;
        try
        {
            theme=OnyxTheme;
            oled=autoDim=heatEdges=true;
            for(int skin=0;skin<ThemeNames.Length;skin++)
            {
                bool supported=ThemeNames[skin]=="Onyx" || ThemeNames[skin]=="Afterglow";
                if(SupportsOled(skin)!=supported) throw new InvalidDataException("OLED capability "+ThemeNames[skin]);
                if(!SystemParameters.HighContrast && skin!=GlassTheme)
                {
                    var off=CenterPreview(skin,0,0,0,false).Children.OfType<Border>().First().Background;
                    var on=CenterPreview(skin,0,0,0,true).Children.OfType<Border>().First().Background;
                    var brush=on as SolidColorBrush;
                    if((brush!=null && brush.Color==Colors.Black)!=supported ||
                       (off is SolidColorBrush && ((SolidColorBrush)off).Color==Colors.Black))
                        throw new InvalidDataException("OLED sample "+ThemeNames[skin]);
                }
            }
            meterStyles=meterIds.ToDictionary(id=>id,id=>id==3?CoreStyle:StripStyle);
            Layout();
            var cards=board.Children.OfType<Canvas>().ToDictionary(c=>(int)c.Tag);
            if(cards[0].Height!=76 || cards[0].Width!=214 || cards[4].Width!=442 ||
               !cards[3].Children.OfType<Canvas>().Single().Children.OfType<CoreRings>().Any() ||
               cards[0].Children.OfType<Border>().First().Background!=Brushes.Black)
                throw new InvalidDataException("Mixed strip, core and OLED");
            Console.WriteLine("Compact strip, core rings, OLED, dim recovery and heat thresholds passed");
        }
        finally
        {
            oled=priorBlack;autoDim=priorDim;heatEdges=priorHeat;theme=priorTheme;
            meterStyles=prior;
            Layout();
        }
    }
}
