using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using F = System.Windows.Forms;
using D = System.Drawing;

partial class Pulse
{
    // Native desktop coordinates are physical pixels, including negative origins.
    // Saved offsets and WPF dimensions use logical units local to each display.
    [DataContract]
    sealed class Anchor
    {
        [DataMember(EmitDefaultValue=false)] public string display;
        [DataMember(IsRequired=true)] public double x;
        [DataMember(IsRequired=true)] public double y;
        public static bool Valid(Anchor a)
        {
            return a==null || (Math.Abs(a.x)<100000 && Math.Abs(a.y)<100000 &&
                (a.display==null || (a.display.Length<=128 && !a.display.Any(char.IsControl))));
        }
        public static Anchor Portable(Anchor a) { return a==null?null:new Anchor { x=a.x,y=a.y }; }
    }
    sealed class Display
    {
        public string id;
        public D.Rectangle work,bounds;
        public double factor;
        public double width { get { return work.Width/factor; } }
        public double height { get { return work.Height/factor; } }
        public Anchor Offset(double px,double py)
        {
            return new Anchor { display=id,x=(px-work.Left)/factor,y=(py-work.Top)/factor };
        }
        public Point Pixels(Anchor a)
        {
            return new Point(work.Left+a.x*factor,work.Top+a.y*factor);
        }
        public Anchor FitPoint(Anchor a,double w,double h)
        {
            return new Anchor { display=id,
                x=Math.Max(0,Math.Min(a.x,width-w)), y=Math.Max(0,Math.Min(a.y,height-h)) };
        }
        public double Zoom(double w,double h,double preferred)
        {
            return Math.Min(preferred,Math.Min(Math.Max(1,width-12)/w,Math.Max(1,height-35)/h));
        }
    }
    [StructLayout(LayoutKind.Sequential)]
    struct NativeBox { public int left,top,right,bottom; }
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd,out NativeBox box);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd, IntPtr after,int x,int y,int cx,int cy,uint flags);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(D.Point p,uint flags);
    [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr monitor,int type,out uint x,out uint y);

    Display[] displays;
    Anchor boardAnchor,previewAnchor;
    Anchor[] positions=new Anchor[SlotCount];
    // An unplugged display gets a temporary placement. Keep the original until the user moves it.
    Anchor missingBoard;
    Anchor[] missingTiles=new Anchor[SlotCount];
    static Anchor Preferred(Display[] screens,Anchor current,ref Anchor missing)
    {
        var saved=missing;
        if (saved!=null && screens.Any(d=>d.id==saved.display))
        {
            current=missing;
            missing=null;
        }
        if (missing==null && current!=null && current.display!=null && !screens.Any(d=>d.id==current.display))
            missing=current;
        return current;
    }
    bool screenQueued;
    static double DisplayScale(F.Screen s)
    {
        try
        {
            var bounds=s.Bounds;
            uint x,y;
            var mon=MonitorFromPoint(new D.Point(bounds.Left+bounds.Width/2,bounds.Top+bounds.Height/2),2);
            if (GetDpiForMonitor(mon,0,out x,out y)==0 && x>=72 && x<=768) return x/96d;
        }
        catch (DllNotFoundException) { }
        catch (EntryPointNotFoundException) { }
        return 1;
    }
    void ReadDisplays()
    {
        displays=F.Screen.AllScreens.OrderByDescending(s=>s.Primary).Select(s=>new Display {
            id=s.DeviceName,work=s.WorkingArea,bounds=s.Bounds,factor=DisplayScale(s)
        }).ToArray();
    }
    Display ForAnchor(Anchor a)
    {
        return (a==null?null:displays.FirstOrDefault(d=>d.id==a.display))??displays[0];
    }
    static Display AtPixel(Display[] screens,double px,double py)
    {
        return screens.OrderBy(d=>
        {
            var b=d.bounds;
            double x=Math.Max(0,Math.Max(b.Left-px,px-b.Right+1));
            double y=Math.Max(0,Math.Max(b.Top-py,py-b.Bottom+1));
            return x*x+y*y;
        }).First();
    }
    Display PointerScreen()
    {
        var point=F.Cursor.Position;
        return AtPixel(displays,point.X,point.Y);
    }
    Anchor LegacyAnchor(double x,double y)
    {
        // Older builds used one system-wide scale and absolute desktop coordinates.
        double factor=displays[0].factor;
        return AtPixel(displays,x*factor,y*factor).Offset(x*factor,y*factor);
    }
    static void MovePixels(Window w,Point p,double initialScale)
    {
        var hwnd=new WindowInteropHelper(w).Handle;
        if (hwnd==IntPtr.Zero)
        {
            w.Left=p.X/initialScale;
            w.Top=p.Y/initialScale;
        }
        else SetWindowPos(hwnd,IntPtr.Zero,(int)Math.Round(p.X),(int)Math.Round(p.Y),0,0,0x0015);
    }
    void MoveTo(Window w,Anchor a)
    {
        MovePixels(w,ForAnchor(a).Pixels(a),displays[0].factor);
    }
    Anchor CurrentAnchor(Window w)
    {
        NativeBox rect;
        if (GetWindowRect(new WindowInteropHelper(w).Handle,out rect))
            return AtPixel(displays,(rect.left+rect.right)/2d,(rect.top+rect.bottom)/2d).Offset(rect.left,rect.top);
        return LegacyAnchor(w.Left,w.Top);
    }
    void SizeBoard(Display d)
    {
        zoom=d.Zoom(board.Width,board.Height,compact?.83:1);
        board.LayoutTransform=new ScaleTransform(zoom,zoom);
        Width=board.Width*zoom;
        Height=board.Height*zoom;
    }
    void FitBoard()
    {
        boardAnchor=Preferred(displays,boardAnchor,ref missingBoard);
        var d=ForAnchor(boardAnchor);
        SizeBoard(d);
        if (boardAnchor==null) boardAnchor=new Anchor { display=d.id,x=d.width-Width-25,y=16 };
        var fit=d.FitPoint(boardAnchor,Width,Height);
        // Expanding near an edge may need a temporary origin. Persist only explicit moves.
        previewAnchor=expandedMeter>=0?fit:null;
        if(previewAnchor==null) boardAnchor=fit;
        MoveTo(this,fit);
    }
    void FitTile(int id,Window win,Anchor start)
    {
        start=Preferred(displays,start,ref missingTiles[id]);
        var d=ForAnchor(start);
        var c=(System.Windows.Controls.Canvas)win.Content;
        double factor=d.Zoom(c.Width,c.Height,scale[id]);
        c.LayoutTransform=new ScaleTransform(factor,factor);
        win.Width=c.Width*factor;
        win.Height=c.Height*factor;
        positions[id]=d.FitPoint(start,win.Width,win.Height);
        MoveTo(win,positions[id]);
    }
    void FinishMove(Window w,int id)
    {
        Anchor at=CurrentAnchor(w);
        Display screen=ForAnchor(at);
        if (w==this) { missingBoard=null; SizeBoard(screen); }
        else { missingTiles[id]=null; FitTile(id,w,at); }
        if (magnet)
        {
            var xs=new List<double>{10,screen.width-w.Width-10};
            var ys=new List<double>{10,screen.height-w.Height-10};
            foreach (var pair in tiles.Where(t=>t.Value!=w))
            {
                var other=positions[pair.Key];
                if (other==null || other.display!=screen.id) continue;
                var t=pair.Value;
                xs.AddRange(new[]{other.x,other.x-w.Width-14,other.x+t.Width+14});
                ys.AddRange(new[]{other.y,other.y-w.Height-14,other.y+t.Height+14});
            }
            double x=xs.OrderBy(v=>Math.Abs(v-at.x)).First(),y=ys.OrderBy(v=>Math.Abs(v-at.y)).First();
            if (Math.Abs(x-at.x)<10) at.x=x;
            if (Math.Abs(y-at.y)<10) at.y=y;
        }
        at=screen.FitPoint(at,w.Width,w.Height);
        if (w==this) { boardAnchor=at; previewAnchor=null; }
        else positions[id]=at;
        MoveTo(w,at);
    }
    void QueueScreenChange()
    {
        if (screenQueued || Dispatcher.HasShutdownStarted) return;
        screenQueued=true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(() =>
        {
            if (movingCard) return;
            RefreshDisplays();
        }));
    }
    void RefreshDisplays()
    {
        screenQueued=false;
        ReadDisplays();
        if (boardAnchor==null) return;
        FitBoard();
        if(!free && (boardMode==1 || boardMode==2)) { Layout(); return; }
        foreach (var pair in tiles)
            if (positions[pair.Key]!=null) FitTile(pair.Key,pair.Value,positions[pair.Key]);
        Glass();
    }
    void PlacePanel(Window w,Display d,Point? cursor)
    {
        double width=w.Width,height=w.Height;
        double z=Math.Min(1,Math.Min((d.width-12)/width,(d.height-12)/height));
        if (z>0 && z<1)
        {
            ((FrameworkElement)w.Content).LayoutTransform=new ScaleTransform(z,z);
            w.Width=width*z; w.Height=height*z;
        }
        var a=cursor.HasValue ? d.Offset(cursor.Value.X,cursor.Value.Y) : new Anchor { x=d.width/2,y=d.height/2 };
        a.x-=w.Width/2;
        a.y-=cursor.HasValue?w.Height+15:w.Height/2;
        MoveTo(w,d.FitPoint(a,w.Width,w.Height));
    }
    static void CheckScreens()
    {
        var right=new Display { id="main",factor=1,work=new D.Rectangle(0,0,2560,1392),bounds=new D.Rectangle(0,0,2560,1440) };
        var left=new Display { id="side",factor=1.5,work=new D.Rectangle(-1920,-240,1920,1040),bounds=new D.Rectangle(-1920,-240,1920,1080) };
        var above=new Display { id="upper",factor=2,work=new D.Rectangle(0,-2160,3840,2080),bounds=new D.Rectangle(0,-2160,3840,2160) };
        var screens=new[]{right,left,above};
        var a=left.Offset(-1800,-150);
        Anchor missing=null;
        var fallback=Preferred(new[]{right},a,ref missing);
        var restored=Preferred(screens,right.FitPoint(fallback,442,186),ref missing);
        if (restored.display!=left.id || missing!=null || restored.x!=80)
            throw new InvalidOperationException("Display reconnect");
        var pixels=left.Pixels(a);
        var corner=left.FitPoint(new Anchor { x=2000,y=2000 },442,186);
        if (a.x!=80 || a.y!=60 || pixels.X!=-1800 || pixels.Y!=-150 ||
            AtPixel(screens,-1,30)!=left || AtPixel(screens,1,-30)!=above ||
            AtPixel(screens,0,0)!=right || AtPixel(new[]{right},-1200,30)!=right ||
            corner.x!=838 || Math.Abs(corner.y+186-left.height)>.01 ||
            right.Zoom(442,1526,1)*1526>1357.01 || left.Zoom(442,1526,1)*1526>left.height ||
            above.Pixels(a).X!=160 || Anchor.Valid(new Anchor { x=double.NaN }))
            throw new InvalidOperationException("Display geometry");
        Console.WriteLine("100%, 150% and 200% display offsets, negative origins, scaling and reconnect passed");
    }
}
