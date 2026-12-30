// An offscreen gallery, compiled separately. Never start the desktop app or sample providers.
using System;
using System.IO;
using System.Globalization;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using D = System.Drawing;
using S = System.Windows.Shapes;

sealed class GalleryRender
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Length!=1) return 2;
        Thread.CurrentThread.CurrentCulture=Thread.CurrentThread.CurrentUICulture=CultureInfo.GetCultureInfo("en-US");
        if (SystemParameters.HighContrast) throw new InvalidOperationException("Use a standard contrast session for the gallery.");
        System.Windows.Media.RenderOptions.ProcessRenderMode=System.Windows.Interop.RenderMode.SoftwareOnly;
        Pulse.RenderGallery(args[0]);
        return 0;
    }
}

partial class Pulse
{
    // Use a distinct constructor, never the runtime setup, even in test mode.
    Pulse(GalleryRender fixture)
    {
        test=true;
        motion=false;
        var bounds=new D.Rectangle(0,0,1480,1300);
        displays=new[]{new Display {id="sample",bounds=bounds,work=bounds,factor=1}};
        boardAnchor=new Anchor {display="sample",x=222,y=156};
        ConfigureMonitors();
        monitorMask=15;
        aiOn=codexOn=claudeOn=true;
        UpdateComputeCard();
        long now=UnixNow();
        int n=0;
        foreach (var p in providers)
        {
            p.last=DateTime.UtcNow;
            p.data=new []{
                new Quota{ minutes=300,used=n==0?46:68,reset=now+(n==0?7830:5430) },
                new Quota{ minutes=10080,used=n==0?28:37,reset=now+(n==0?382500:217500) }
            };
            n++;
        }
        devices[0].Enabled=devices[0].Storage=true;
        devices[0].Alias="Studio NAS";
        BindRemote(0);
        monitors[2].data=new Snapshot {status="Online",values=new[]{"62%","38%","41 °C"},
            foot="↓  24.6 MB/s       ↑  3.1 MB/s"};
        monitors[1].data=new Snapshot {status="Models loaded",values=new[]{"2","9.1 GB","164 W"},
            foot="llama3.2   +1"};
        monitors[0].data=new Snapshot {status="Healthy",values=new[]{"3","42 °C","7%"},
            foot="All drives reporting normally"};
        foreach(var m in monitors) m.updated=DateTime.UtcNow;
        active="Ethernet";link="2.5 Gbps";
        disks.Add(new Disk { id="C:",total=1000000000000L,free=347000000000L });
        disks.Add(new Disk { id="D:",total=2000000000000L,free=1420000000000L });
        disks.Add(new Disk { id="E:",total=4000000000000L,free=1620000000000L });
        rates["C:"]=new Activity {active=12};
        rates["D:"]=new Activity {active=7};
        rates["E:"]=new Activity {active=19};
        lastDisk=DateTime.UtcNow;
        foreach(int ms in new[]{15,18,14,12,11,12,11,13,15,19,24,18,13,17,14,12,11,12,14,15,13,11,13,12})
            quality.Push(ms);
        meterStyles=new Dictionary<int,int>{{0,1},{1,0},{3,2},{4,3}};
        glassTransparency=19;
        System.Windows.Documents.TextElement.SetFontFamily(board,new FontFamily("Segoe UI"));
    }

    // Periodic waveforms keep the animated graph and its data labels in sync.
    static double Wave(double t,int k,double phase)
    {
        return Math.Sin(t*Math.PI*2*k/60+phase);
    }
    void FrameReadings(int frame)
    {
        foreach(var sample in r) sample.ResetHistory();
        for(int i=0;i<60;i++)
        {
            double t=(i+frame)%60;
            double cpu=43+16*Wave(t,1,.8)+8*Wave(t,2,1.3)+4*Wave(t,4,1.8);
            double ram=46+16*Wave(t,2,2.3)+6*Wave(t,6,1)+4*Wave(t,13,.5)+2*Wave(t,23,1);
            double gpu=61+19*Wave(t,1,2)+5*Wave(t,3,.2);
            double vram=53+12*Wave(t,1,3)+5*Wave(t,3,1);
            r[0].Set(cpu,"54 °C · 4.20 GHz");
            r[1].Set(ram,(ram*.64).ToString("0.0")+" of 64 GiB");
            r[3].Set(gpu,"61 °C · 164 W");
            r[4].Set(vram,(vram*.16).ToString("0.0")+" of 16 GiB");
            r[2].Speed(1e6*(43+22*Wave(t,2,1)+9*Wave(t,5,0)+6*Wave(t,11,1)+2*Wave(t,19,.2)),active);
            r[6].Speed(1e6*(9+3*Wave(t,3,2)+1.8*Wave(t,5,2)+2*Wave(t,9,4)+1.3*Wave(t,20,3)),active);
        }
        lastDisk=DateTime.UtcNow;
        RunUpdates();
    }

    // A generated wave pattern fills the synthetic display. Keep its sample origin
    // aligned with the test crop used by the production refraction layers.
    static BitmapSource Art()
    {
        var v=new DrawingVisual();
        using(var dc=v.RenderOpen())
        {
            dc.DrawRectangle(LightAcross(.5,"#071936","#0A2147","#143872","#2C1D67","#803876"),null,new Rect(0,0,1480,1300));
            dc.PushTransform(new TranslateTransform(222,156));
            Action<string,Brush> sweep=(path,brush)=>dc.DrawGeometry(brush,null,Geometry.Parse(path));
            sweep("M-280,380 C0,380 20,195 355,136 S775,194 1080,-240 L1600,-240 L1600,1200 L-280,1200Z",
                LightAcross(.32,"#134382","#386DD6","#23A4BE","#4F29A0","#CD547C"));
            sweep("M-280,590 C80,620 60,224 395,173 S818,380 1210,-240 L1600,-240 L1600,1200 L-280,1200Z",
                LightAcross(.77,"#3E2390","#075594","#3AD1CD","#3C38A8","#C25095"));
            sweep("M-280,650 C114,846 170,252 467,241 S813,356 1300,-180 L1600,-180 L1600,1200 L-280,1200Z",
                LightAcross(.9,"#344FB0","#0E275D","#17234D","#785ACD","#ED8099"));
            sweep("M-280,720 Q24,920 315,532 C553,230 703,660 1200,82 L1600,90 L1600,1200 L-280,1200Z",
                LightAcross(.6,"#1C94B2","#463DB5","#6B3DB7","#C7478A","#F69B7D"));
            sweep("M-280,900 Q72,980 394,655 C590,457 811,840 1276,159 L1600,200 L1600,1200 L-280,1200Z",
                LightAcross(.65,"#1A8AB0","#171A54","#542885","#EA727E"));
            dc.Pop();
        }
        var b=new RenderTargetBitmap(1480,1300,96,96,PixelFormats.Pbgra32);
        b.Render(v);b.Freeze();return b;
    }

    void Tile(int id,int x,int y)
    {
        double w=SmallMeter(id)?214:442;
        if(SmallMeter(id) && meterStyles[id]==CoreStyle) w=442;
        var c=Card(id,x,y,w,BodyHeight(id));
        BuildTileBody(c,id,w);
        FinishTile(c,id);
    }
    static void WritePng(Canvas canvas,string path,double factor)
    {
        var size=new Size(canvas.Width,canvas.Height);
        canvas.Measure(size);canvas.Arrange(new Rect(size));canvas.UpdateLayout();
        int w=(int)(canvas.Width*factor),h=(int)(canvas.Height*factor);
        var bmp=new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);
        var drawing=new DrawingVisual();
        using(var dc=drawing.RenderOpen())
            dc.DrawRectangle(new VisualBrush(canvas){Stretch=Stretch.Fill},null,new Rect(0,0,w,h));
        bmp.Render(drawing);
        var encoder=new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bmp,null,null,null));
        using(var f=File.Create(path))encoder.Save(f);
    }
    static void RenderScene(string folder,string filename,int skin,BitmapSource art)
    {
        bool hero=filename=="hero",animate=filename=="pulse",services=filename=="integrations";
        var p=new Pulse(new GalleryRender());
        try
        {
            p.theme=skin;
            int margin=hero?62:animate?20:40,top=hero?112:margin;
            int h=hero?564:(services||animate)?464:skin==AfterglowTheme?364:386;
            int width=898+2*margin,height=h+margin+top;
            var root=new Canvas {Width=width, Height=height};
            System.Windows.Documents.TextElement.SetFontFamily(root,new FontFamily("Segoe UI"));
            if(hero)
            {
                var crop=new CroppedBitmap(art,new Int32Rect(222-margin,156-top,width,height));
                root.Background=new ImageBrush(crop){Stretch=Stretch.Fill};
                var encoder=new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(art));
                using(var stream=new MemoryStream())
                {
                    encoder.Save(stream);stream.Position=0;
                    p.wall=DecodeBackdrop(stream);
                }
                Add(root,new S.Path{Stroke=B("#7AF5DE"),StrokeThickness=3.4,StrokeLineJoin=PenLineJoin.Round,
                    StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,
                    Data=Geometry.Parse("M0,22 H9 L16,4 L25,36 L33,14 L38,22 H47")},margin,39);
                p.Txt(root,"Nyx Pulse",margin+63,29,38,true);
                var tagline=p.Txt(root,"Desktop monitoring for Windows",0,48,18);
                tagline.Width=width-margin;
                tagline.TextAlignment=TextAlignment.Right;
                tagline.Foreground=B("#D9E8FF");
            }
            else root.Background=skin==5?LightAcross(.42,"#121314","#342A21","#18181B"):
                LightAcross(.66,"#0A1425","#233448","#16223A");
            p.board.Width=898;p.board.Height=h;
            Add(root,p.board,margin,top);
            p.FrameReadings(7);
            if(services)
            {
                p.Tile(11,0,0);
                p.Tile(9,0,300);
                p.Tile(10,456,0);
                p.Tile(8,456,194);
                p.meterStyles[0]=p.meterStyles[1]=StripStyle;
                p.Tile(0,456,388);p.Tile(1,684,388);
            }
            else if(animate)
            {
                p.Tile(0,0,0);p.Tile(1,228,0);
                p.Tile(2,0,194);
                p.meterStyles[3]=p.meterStyles[4]=StripStyle;
                p.Tile(3,0,388);p.Tile(4,228,388);
                p.Tile(11,456,0);p.Tile(9,456,300);
            }
            else if(skin==AfterglowTheme)
            {
                p.meterStyles[0]=0;p.meterStyles[3]=CoreStyle;
                p.Tile(0,0,0);p.Tile(1,228,0);p.Tile(2,456,0);
                p.Tile(3,0,200);p.Tile(8,456,200);
            }
            else if(skin==5)
            {
                p.meterStyles[3]=1;p.meterStyles[4]=0;
                p.Tile(0,0,0);p.Tile(3,228,0);p.Tile(5,456,0);
                p.Tile(1,0,200);p.Tile(4,228,200);p.Tile(2,456,200);
            }
            else
            {
                p.Tile(0,0,0);p.Tile(1,228,0);p.Tile(2,456,0);
                p.Tile(3,0,200);p.Tile(4,228,200);p.Tile(5,456,200);
                if(hero) {p.Tile(10,0,400);p.Tile(9,456,400);}
            }
            p.Glass();
            if(services)
                foreach(var label in p.meterCanvas.Children.OfType<TextBlock>())
                    if(label.Text.StartsWith("Updated "))label.Text="Updated 10:09 AM";
            if(animate)
            {
                for(int frame=0;frame<60;frame++)
                {
                    // Both the VRAM strip and the workload card show the same sample.
                    double t=(frame+59)%60;
                    double used=(53+12*Wave(t,1,3)+5*Wave(t,3,1))*.16;
                    p.monitors[1].data.values[1]=used.ToString("0.0")+" GiB";
                    p.FrameReadings(frame);
                    foreach(var label in p.meterCanvas.Children.OfType<TextBlock>())
                        if(label.Text.StartsWith("Updated "))label.Text="Updated 10:09 AM";
                    WritePng(root,System.IO.Path.Combine(folder,"frame"+frame.ToString("00")+".png"),1);
                }
            }
            else WritePng(root,System.IO.Path.Combine(folder,filename+".png"),1.5);
        }
        finally { p.menu.Dispose(); }
    }
    internal static void RenderGallery(string folder)
    {
        RenderScene(folder,"hero",GlassTheme,Art());
        RenderScene(folder,"onyx",OnyxTheme,null);
        RenderScene(folder,"carbon",5,null);
        RenderScene(folder,"afterglow",7,null);
        RenderScene(folder,"integrations",OnyxTheme,null);
        RenderScene(folder,"pulse",OnyxTheme,null);
    }
}
