using System;
using System.Linq;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Shapes;
using System.Windows.Media.Imaging;
using System.Collections.Generic;

partial class Pulse
{
    const int DefaultGlass=24;
    int glassTransparency=DefaultGlass;
    int[] cardTransparency=Enumerable.Repeat(-1,SlotCount).ToArray();
    static void ResetMaterials(int[] materials)
    {
        for(int i=0;i<materials.Length;i++) materials[i]=-1;
    }
    void SetGroupTheme(int skin)
    {
        if(skin<0 || skin>=ThemeNames.Length) throw new ArgumentOutOfRangeException("skin");
        boardTheme=skin;
        ResetMaterials(cardThemes);
    }
    static int ResolveGlass(int boardPercent,int individual)
    {
        if(boardPercent<0 || boardPercent>100 || individual < -1 || individual>100)
            throw new ArgumentOutOfRangeException();
        return individual<0?boardPercent:individual;
    }
    int boardMode,cardGap=14,faceStyle,cornerStyle;
    int[] cardThemes=Enumerable.Repeat(-1,SlotCount).ToArray();
    int[] tileSizes=new int[SlotCount];
    static readonly FontFamily RoundedFace=new FontFamily("Segoe UI Variable Display, Segoe UI");
    static readonly FontFamily MonoFace=new FontFamily("Cascadia Mono, Consolas");
    FontFamily TileFont {get{return faceStyle==2?MonoFace:faceStyle==1?RoundedFace:OnyxFont;}}
    int SkinFor(int id) {return id>=0 && id<SlotCount && cardThemes[id]>=0?cardThemes[id]:boardTheme;}
    bool WantsBackdrop()
    {
        if(InFocus) return SkinFor(0)==0 || SkinFor(0)==4;
        return cardOrder.Any(i=>CardEnabled(i) && (SkinFor(i)==0 || SkinFor(i)==4));
    }
    void WithSkin(int id,Action draw)
    {
        int saved=drawingSkin;
        int effective=SkinFor(id);
        int first=updates.Count;
        drawingSkin=effective;
        try { draw(); }
        finally { drawingSkin=saved; }
        if(effective==boardTheme) return;
        // Live callbacks such as sensor text, chart fills and heat outlines share the card palette.
        for(int j=first;j<updates.Count;j++)
        {
            Action original=updates[j];
            updates[j]=()=>{ int old=drawingSkin; drawingSkin=effective; try{original();}finally{drawingSkin=old;} };
        }
    }
    static readonly string[] ice={"#8DEBFF","#CBBFFF","#7FEECE","#FFCE94","#F9AEDB","#A7D2FF","#A8BCFF","#A0DEFF"};
    static Brush SkinAccent(int t,int i)
    {
        if(t==5) return B("#FFB465");
        if(t==6) return B("#E1E5E8");
        if(t==7) return B("#8DB9FF");
        return B(ice[i==QualityId?2:i==ClockId?0:i%ice.Length]);
    }
    double TileRadius(int t,double h)
    {
        return Math.Min(h*.46,cornerStyle==1?30:cornerStyle==2?5:t==4?26:t==5?11:t==6?16:t==3||t==7?13:24);
    }

    static LinearGradientBrush LightAcross(double angle,params string[] colors)
    {
        var b=new LinearGradientBrush {StartPoint=new Point(.5-.5*Math.Cos(angle),.5-.5*Math.Sin(angle)),
            EndPoint=new Point(.5+.5*Math.Cos(angle),.5+.5*Math.Sin(angle))};
        for(int i=0;i<colors.Length;i++)
            b.GradientStops.Add(new GradientStop(((SolidColorBrush)B(colors[i])).Color,(double)i/(colors.Length-1)));
        b.Freeze(); return b;
    }
    // The background is one composited brush. Neither the controls nor the lettering
    // inherit its transparency. The rim remains visible when the sheet is fully clear.
    static readonly Brush LensEdge=LightAcross(.74,"#FEFBFFFF","#91F0FEFF","#33D7F5FF","#378FB6DF","#E8FFFFFF");
    static readonly Brush LensSheen=LightAcross(1.35,"#38FFFFFF","#0BFFFFFF","#00E0F8FF","#00000000","#10122A4C","#31D9F4FF");
    static readonly Brush LensButton=LightAcross(1.12,"#61FFFFFF","#24DBF5FF","#1C5268A2","#3DADDEFE");
    static readonly Brush OpticalShade=LightAcross(1.17,"#A10A1826","#B7102033","#BD0F1C30","#A9172135","#9919253C");
    static readonly Brush InnerRim=LightAcross(1.59,"#72F4FFFF","#0FFFFFFF","#00000000","#17112446","#A60B1834");
    static readonly Brush OuterRim=LightAcross(1.93,"#A5FFFFFF","#49EBFDFF","#03B3FAFF","#10263A50","#7EC8EBFF");
    static RadialGradientBrush Reflection(double x,double y,double rx,double ry,Color color)
    {
        var brush=new RadialGradientBrush { Center=new Point(x,y),GradientOrigin=new Point(x,y),RadiusX=rx,RadiusY=ry };
        brush.GradientStops.Add(new GradientStop(color,0));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0,color.R,color.G,color.B),1));
        brush.Freeze();return brush;
    }
    static readonly Brush Skylight=Reflection(.17,-.08,.81,.53,Color.FromArgb(51,224,248,255));
    static readonly Brush Underside=Reflection(.91,1.12,.68,.42,Color.FromArgb(43,191,217,255));
    static readonly Brush HotEdge=Reflection(.17,.02,.48,.89,Color.FromArgb(194,255,255,255));
    static readonly Brush Bounce=Reflection(.89,.94,.47,.82,Color.FromArgb(164,230,248,255));
    // Only text on very clear panes needs contrast against unfiltered desktop
    // pixels. This small frozen shadow never runs over the entire panel.
    static readonly System.Windows.Media.Effects.DropShadowEffect GlassTypeShadow=TypeShadow();
    static System.Windows.Media.Effects.DropShadowEffect TypeShadow()
    {
        var shadow=new System.Windows.Media.Effects.DropShadowEffect {
            Color=Color.FromRgb(6,13,27),ShadowDepth=1,BlurRadius=3,Opacity=.98,Direction=270
        };
        shadow.Freeze();return shadow;
    }
    static readonly Brush CarbonGrain=Weave();
    static Brush Weave()
    {
        var group=new DrawingGroup();
        using(var dc=group.Open())
        {
            dc.DrawRectangle(B("#141618"),null,new Rect(0,0,8,8));
            var fiber=LightAcross(.78,"#22272A","#181B1E");
            dc.DrawRectangle(fiber,null,new Rect(0,0,4,4));
            dc.DrawRectangle(fiber,null,new Rect(4,4,4,4));
        }
        var brush=new DrawingBrush(group){Viewport=new Rect(0,0,6,6),ViewportUnits=BrushMappingMode.Absolute,
            TileMode=TileMode.Tile,Transform=new RotateTransform(-30)};
        brush.Freeze();
        return brush;
    }
    // The generic studio sample and unavailable-wallpaper fallback never use desktop pixels.
    static Brush Prism(bool sample)
    {
        return sample?LightAcross(.57,"#46758C","#33558B","#7870A5","#B97988","#51497A"):
            LightAcross(.68,"#4B7D9C","#345277","#515F91","#675489");
    }
    static Border Ground(Canvas c,int t,double y,double w,double h,double radius,bool opaque,bool black)
    {

        var surface=new Border {Width=w,Height=h,CornerRadius=new CornerRadius(radius),BorderThickness=new Thickness(1),
            Background=opaque||black?Brushes.Black:t==5?CarbonGrain:t==6?B("#F20E1011"):t==7?B("#0C1019"):
                t==3?B("#111214"):t==0?B("#9919203C"):t==1?B("#FFFAFAFA"):B("#7508172D"),
            BorderBrush=opaque?Brushes.White:t==5?B("#665C5752"):t==6?Brushes.Transparent:t==7?B("#242E40"):
                t==3?B("#2A2D32"):t==2?Brushes.Transparent:B("#40FFFFFF")};
        Add(c,surface,0,y);
        return surface;
    }
    // A thin bevel progressively samples farther outside the normal wallpaper
    // crop. Refraction grows fastest near grazing incidence. Every band shares the
    // same decoded wallpaper. All geometry is stationary between layout changes.
    sealed class Pane
    {
        readonly int count;
        readonly ImageBrush[] samples;
        readonly DrawingGroup drawing=new DrawingGroup();
        readonly Rect rect;
        internal readonly DrawingBrush Paint;
        internal Pane(double w,double h,double radius,BitmapSource picture,int amount,bool sample)
        {
            rect=new Rect(0,0,w,h);
            count=picture==null?0:6;
            samples=new ImageBrush[count];
            using(var dc=drawing.Open())
            {
                if(count==0) dc.DrawRectangle(Prism(sample),null,rect);
                for(int k=0;k<count;k++)
                {
                    double edge=1-k/(double)(count-1);
                    double inset=9*(1-edge*edge);
                    samples[k]=new ImageBrush(picture){Stretch=Stretch.Fill,TileMode=TileMode.FlipXY};
                    double r=Math.Max(0,radius-inset);
                    dc.PushClip(new RectangleGeometry(new Rect(inset,inset,w-2*inset,h-2*inset),r,r));
                    dc.DrawRectangle(samples[k],null,rect);
                    dc.Pop();
                }
                dc.DrawRectangle(OpticalShade,null,rect);
                dc.DrawRectangle(Skylight,null,rect);
                dc.DrawRectangle(Underside,null,rect);
                dc.DrawRectangle(LensSheen,null,rect);
            }
            Paint=new DrawingBrush(drawing){ViewboxUnits=BrushMappingMode.Absolute,Viewbox=rect,
                Stretch=Stretch.Fill,Opacity=(100-amount)*.01};
        }
        internal void Refract(Rect view,double dx,double dy)
        {
            for(int k=0;k<count;k++)
            {
                double n=1-k/(double)(count-1);
                double offset=52*n*n*n;
                var box=view;box.Inflate(offset*dx,offset*dy);
                if(samples[k].Viewbox!=box) samples[k].Viewbox=box;
            }
        }
    }
    static Border GlassSheet(Canvas c,double y,double w,double h,double radius,Pane pane)
    {
        // A small asymmetric bevel catches both the key light and the reflected
        // light below. Rounded edges are vector strokes, including in HiDPI.
        var tint=new Border {Width=w,Height=h,CornerRadius=new CornerRadius(radius),Background=pane.Paint,
            BorderThickness=new Thickness(1.15),BorderBrush=LensEdge};
        Add(c,tint,0,y);
        var highlights=new DrawingGroup();
        using(var dc=highlights.Open())
        {
            Action<double,double,Brush> edge=(inset,weight,brush)=>{
                double r=Math.Max(0,radius-inset);
                dc.DrawRoundedRectangle(null,new Pen(brush,weight),new Rect(inset,inset,w-2*inset,h-2*inset),r,r);
            };
            edge(1.75,1.3,InnerRim);
            edge(2.95,1.1,LightAcross(.72,"#48CAFCFF","#02191E33","#056192FF","#34B7DDFF"));
            edge(4.4,2.4,LightAcross(.89,"#1CE7F8FF","#00FFFFFF","#00FFFFFF","#1E0B1838"));
            edge(.63,1.1,HotEdge);
            edge(.62,1.05,Bounce);
            edge(1.2,.5,OuterRim);
        }
        highlights.Freeze();
        // Preserve drawing coordinates rather than stretching its tight ink bounds.
        var edgeBrush=new DrawingBrush(highlights){ViewboxUnits=BrushMappingMode.Absolute,Viewbox=new Rect(0,0,w,h)};
        Add(c,new Rectangle{Width=w,Height=h,Fill=edgeBrush,IsHitTestVisible=false},0,y);
        return tint;
    }
    static void SampleSurface(Canvas c,int t,double y,double height,int corners,int transparency,bool oled)
    {
        double radius=corners==1?30:corners==2?5:t==4?26:t==5?11:15;
        if(t==GlassTheme && !SystemParameters.HighContrast)
        {
            GlassSheet(c,y,442,height,radius,new Pane(442,height,radius,null,transparency,true));
            return;
        }
        Ground(c,t,y,442,height,radius,SystemParameters.HighContrast,oled && SupportsOled(t));
    }
    static FontFamily FaceFont(int face) { return face==1?RoundedFace:face==2?MonoFace:OnyxFont; }

    void WallpaperCrop(Canvas c,int id,double w,double h,BitmapSource source,Action<Rect,double,double> change)
    {
        glass.Add(()=>
        {
            Window tile;
            bool split=tiles.TryGetValue(id,out tile);
            var at=split?positions[id]:(previewAnchor??boardAnchor);
            if(at==null)return;
            var d=ForAnchor(at);
            double sw=d.bounds.Width/d.factor,sh=d.bounds.Height/d.factor;
            double sc=Math.Max(sw/source.PixelWidth,sh/source.PixelHeight);
            double pw=source.PixelWidth*sc,ph=source.PixelHeight*sc;
            double z=split?tile.Width/w:zoom*c.RenderTransform.Value.M11;
            double left=at.x+(d.work.Left-d.bounds.Left)/d.factor+(split?0:Canvas.GetLeft(c)*zoom);
            double top=at.y+(d.work.Top-d.bounds.Top)/d.factor+(split?0:Canvas.GetTop(c)*zoom);
            var area=new Rect((left+(pw-sw)*.5)/pw,(top+(ph-sh)*.5)/ph,w*z/pw,h*z/ph);
            if(test) {area=new Rect(.15+Canvas.GetLeft(c)/1480,.12+Canvas.GetTop(c)/1300,w/1480,h/1300);pw=1480;ph=1300;z=1;}
            change(area,z/pw,z/ph);
        });
    }
    void AddSurface(Canvas c,int i,double w,double h,double radius)
    {
        bool contrast=SystemParameters.HighContrast;
        int skin=theme;
        if(!contrast && skin==4)
        {
            int amount=ResolveGlass(glassTransparency,cardTransparency[i]);
            // WS_EX_LAYERED passes truly zero-alpha pixels to the desktop. Keep
            // a nearly invisible input surface even with the sheet at 100%.
            c.Background=amount==100 && !through?B("#08000000"):Brushes.Transparent;
            var pane=new Pane(w,h,radius,amount<100?wall:null,amount,false);
            if(wall!=null && amount<100) WallpaperCrop(c,i,w,h,wall,pane.Refract);
            GlassSheet(c,0,w,h,radius,pane);
            if(!motion || powerSaver || !SystemParameters.ClientAreaAnimation)return;
            var shine=new RadialGradientBrush{MappingMode=BrushMappingMode.Absolute,RadiusX=126,RadiusY=104};
            shine.GradientStops.Add(new GradientStop(Color.FromArgb(210,255,255,255),0));
            shine.GradientStops.Add(new GradientStop(Color.FromArgb(0,255,255,255),1));
            var glint=new Border{Width=w,Height=h,IsHitTestVisible=false,CornerRadius=new CornerRadius(radius),
                BorderBrush=shine,BorderThickness=new Thickness(2),Opacity=0};
            Add(c,glint,0,0);
            c.MouseMove+=(s,e)=>{
                if(movingCard)return;
                var p=e.GetPosition(c);
                if(glint.Opacity>0 && (p-shine.Center).LengthSquared<9)return;
                shine.Center=shine.GradientOrigin=p;
                glint.Opacity=1;
            };
            c.MouseLeave+=(s,e)=>glint.Opacity=0;
            return;
        }
        if(!contrast && skin==0 && wall!=null)
        {
            var layer=new ImageBrush(wall){Stretch=Stretch.Fill,TileMode=TileMode.FlipXY};
            Add(c,new Rectangle{Width=w,Height=h,Fill=layer,IsHitTestVisible=false},0,0);
            WallpaperCrop(c,i,w,h,wall,(area,dx,dy)=>layer.Viewbox=area);
        }
        var tint=Ground(c,skin,0,w,h,radius,contrast && skin!=1,BlackPanel);
        if(skin==0 && wall==null && !contrast)tint.Background=B("#CC19203C");
        if(contrast) return;
        if(skin>=3)
        {
            var prior=tint.BorderBrush;
            c.MouseEnter+=(s,e)=>tint.BorderBrush=skin==5?B("#92704D"):B("#536B90");
            c.MouseLeave+=(s,e)=>tint.BorderBrush=prior;
        }
        else
        {
            c.MouseEnter+=(s,e)=>tint.Opacity=.9;
            c.MouseLeave+=(s,e)=>tint.Opacity=1;
        }
    }
    void CheckGlass()
    {
        var prior=CaptureProfile(false);
        var styles=(int[])cardThemes.Clone();
        var transparencies=(int[])cardTransparency.Clone();
        var meters=meterStyles.ToDictionary(x=>x.Key,x=>x.Value);
        try
        {
            var originalOpacity=(double[])opacity.Clone();
            cardThemes[0]=4; cardThemes[1]=5; boardTheme=5;
            SetGroupTheme(5);
            if(cardThemes.Any(x=>x!=-1) || SkinFor(0)!=5)throw new InvalidDataException("Match same theme");
            cardThemes[1]=6;SetGroupTheme(4);
            if(!opacity.SequenceEqual(originalOpacity) || meterStyles.Any(m=>meters[m.Key]!=m.Value) ||
                SkinFor(1)!=4 || CaptureProfile(false).cards.Values.Any(v=>v.skin!=null))
                throw new InvalidDataException("Group update lost preferences");
            foreach(int level in new[]{0,24,63,100})
            {
                var c=new Canvas {Width=214,Height=186};
                var pane=new Pane(214,186,26,null,level,true);
                GlassSheet(c,0,214,186,26,pane);
                Add(c,new Rectangle{Width=10,Height=10,Fill=Brushes.White},35,50);
                c.Measure(new Size(214,186));c.Arrange(new Rect(0,0,214,186));
                var img=new RenderTargetBitmap(214,186,96,96,PixelFormats.Pbgra32);
                img.Render(c);
                byte[] pix=new byte[4];
                img.CopyPixels(new Int32Rect(100,96,1,1),pix,4,0);
                if(Math.Abs(pix[3]-255*(1-.01*level))>2)
                    throw new InvalidDataException("Glass background alpha "+level+"="+pix[3]);
                img.CopyPixels(new Int32Rect(40,55,1,1),pix,4,0);
                if(pix[3]!=255 || pix[0]!=255) throw new InvalidDataException("Glass faded content");
            }
            if(!SystemParameters.HighContrast)
            {
                // Use a presentation source: an unattached canvas is never IsVisible
                // and InputHitTest will reject it even when the brush is opaque.
                var sheet=new Canvas { Width=214,Height=186 };
                var host=new Window {WindowStyle=WindowStyle.None,ShowActivated=false,ShowInTaskbar=false,
                    ResizeMode=ResizeMode.NoResize,Left=-30000,Top=-30000,Width=214,Height=186,
                    AllowsTransparency=true,Background=Brushes.Transparent,Content=sheet};
                bool pass=through;
                try
                {
                    through=false;
                    cardTransparency[0]=100;
                    AddSurface(sheet,0,214,186,26);
                    host.Show();host.UpdateLayout();
                    if(sheet.InputHitTest(new Point(100,96))==null)
                        throw new InvalidDataException("Clear pane hit target");
                    var sample=new RenderTargetBitmap(214,186,96,96,PixelFormats.Pbgra32);
                    sample.Render(sheet);
                    var pixel=new byte[4];
                    sample.CopyPixels(new Int32Rect(100,96,1,1),pixel,4,0);
                    if(pixel[3]<1 || pixel[3]>9) throw new InvalidDataException("Glass interaction surface");
                }
                finally { through=pass;host.Close(); }
            }
            Console.WriteLine("Tray group reset, unchanged meters and glass alpha 0 to 100 passed");
        }
        finally
        {
            RestoreProfile(prior,false);
            Array.Copy(styles,cardThemes,SlotCount);
            Array.Copy(transparencies,cardTransparency,SlotCount);
        }
    }
    void FinishTile(Canvas c,int i)
    {
        if(theme==7 && SmallMeter(i) && c.Height>=70)
        {
            var tail=new SampleTail {Width=c.Width-46,Height=8,IsHitTestVisible=false};
            Add(c,tail,23,c.Height-11);
            Action draw=()=>tail.Push(r[i].timeline);
            updates.Add(draw);
            draw();
        }
        DisplayEffects(c,i);
    }
    sealed class SampleTail : FrameworkElement
    {
        static readonly Brush[] dots=Enumerable.Range(0,12).Select(n=>{
            var b=new SolidColorBrush(Color.FromArgb((byte)(24+20*n),135,193,255));b.Freeze();return (Brush)b;
        }).ToArray();
        readonly double[] points=new double[60];
        int size;
        internal void Push(List<double> list)
        {
            size=Math.Min(60,list.Count);
            list.CopyTo(list.Count-size,points,0,size);InvalidateVisual();
        }
        protected override void OnRender(DrawingContext dc)
        {
            for(int i=0;i<size;i++)
            {
                if(points[i]<0 || double.IsNaN(points[i]))continue;
                int pos=i+60-size;
                double value=Math.Min(100,points[i]);
                var brush=pos>55 && value>=75?B(value>=90?"#FF785A":"#FFCF70"):dots[pos/5];
                dc.DrawEllipse(brush,null,new Point((pos+.5)*Width/60,7-value*.052),1,1);
            }
        }
    }
}
