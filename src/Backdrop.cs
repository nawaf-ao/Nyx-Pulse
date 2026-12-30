using System;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

partial class Pulse
{
    bool WallpaperNeeded { get { return !test && desktop && WantsBackdrop() && !SystemParameters.HighContrast; } }
    void UpdateWallpaperDemand()
    {
        if(test) return;
        if (!WallpaperNeeded) { wall=null; wallpaperRequested=wallpaperAgain=wallpaperDeferred=false; }
        else if (!wallpaperRequested) ReloadWallpaper();
    }

    const int BackdropLimit=960;
    static BitmapSource ReadWallpaper()
    {
        try
        {
            var sb=new StringBuilder(1024);
            if (!SystemParametersInfo(115,sb.Capacity,sb,0)) return null;
            string path=sb.ToString();
            if (path.Length<3 || path[1]!=':' || path[2]!='\\' ||
                new DriveInfo(path.Substring(0,3)).DriveType!=DriveType.Fixed) return null;
            using (var stream=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
            {
                var pic=DecodeBackdrop(stream);
                if(pic!=null) Log.Ok("wallpaper");
                return pic;
            }
        }
        catch (Exception e) { Log.Fail("wallpaper",e); return null; }
    }

    // One frozen, downsampled texture shared by every pane. No file or per-card blur surfaces retained.
    static BitmapSource DecodeBackdrop(Stream stream)
    {
        if (stream.Length>64L*1024*1024) return null;
        var frame=BitmapFrame.Create(stream,BitmapCreateOptions.DelayCreation|BitmapCreateOptions.IgnoreColorProfile,BitmapCacheOption.None);
        int w=frame.PixelWidth,h=frame.PixelHeight;
        if(w<1 || h<1 || (long)w*h>40000000 || Math.Max(w,h)>20000) return null;
        stream.Position=0;
        var image=new BitmapImage();
        image.BeginInit();
        image.CacheOption=BitmapCacheOption.OnLoad;
        image.CreateOptions=BitmapCreateOptions.IgnoreColorProfile;
        if(w>=h) image.DecodePixelWidth=Math.Min(w,BackdropLimit);
        else image.DecodePixelHeight=Math.Min(h,BackdropLimit);
        image.StreamSource=stream;
        image.EndInit();
        w=image.PixelWidth; h=image.PixelHeight;
        if(Math.Max(w,h)>BackdropLimit) return null;
        var raw=new FormatConvertedBitmap(image,PixelFormats.Bgr32,null,0);
        var data=new byte[w*h*4];
        raw.CopyPixels(data,w*4,0);
        var scratch=new byte[data.Length];
        int radius=Math.Max(2,Math.Max(w,h)/105);
        for(int i=0;i<3;i++)
        {
            SoftPass(data,scratch,w,h,radius);
            SoftPass(scratch,data,h,w,radius);
        }
        var result=BitmapSource.Create(w,h,96,96,PixelFormats.Bgr32,null,data,w*4);
        result.Freeze();
        return result;
    }
    // Sliding box filter, transposed on write so both passes read contiguous rows.
    static void SoftPass(byte[] src,byte[] dst,int width,int height,int radius)
    {
        int n=2*radius+1;
        for(int y=0;y<height;y++)
        {
            int row=y*width, b=0,g=0,r=0;
            for(int x=-radius;x<width;x++)
            {
                int add=(row+Math.Min(width-1,x+radius))*4;
                if(x==-radius) {b=src[add]*radius;g=src[add+1]*radius;r=src[add+2]*radius;}
                b+=src[add]; g+=src[add+1]; r+=src[add+2];
                if(x<0) continue;
                int pos=(x*height+y)*4;
                dst[pos]=(byte)((b+radius)/n);dst[pos+1]=(byte)((g+radius)/n);dst[pos+2]=(byte)((r+radius)/n);
                int drop=(row+Math.Max(0,x-radius))*4;
                b-=src[drop];g-=src[drop+1];r-=src[drop+2];
            }
        }
    }
    static void CheckWallpaper()
    {
        foreach(int width in new[]{16,16384})
        {
            var px=new byte[width*12*4];
            for(int i=0;i<px.Length;i+=4) px[i]=(byte)((i/4)%width<width/2?0:255);
            var bmp=BitmapSource.Create(width,12,96,96,PixelFormats.Bgr32,null,px,width*4);
            var enc=new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmp));
            BitmapSource small;
            using(var stream=new MemoryStream())
            {
                enc.Save(stream);stream.Position=0;
                small=DecodeBackdrop(stream);
            }
            if (small==null || !small.IsFrozen || small.PixelWidth!=Math.Min(width,BackdropLimit))
                throw new InvalidDataException("Backdrop bounds");
            small.CopyPixels(px,small.PixelWidth*4,0);
            if(px[0]!=0 || px[(small.PixelWidth-1)*4]!=255 || px[small.PixelWidth*2]==0 || px[small.PixelWidth*2]==255)
                throw new InvalidDataException("Backdrop filter");
        }
    }
}
