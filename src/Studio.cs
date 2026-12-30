using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Text;
using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Effects;
using System.Windows.Input;
using System.Windows.Threading;
using F = System.Windows.Forms;
using D = System.Drawing;
using S = System.Windows.Shapes;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;

partial class Pulse
{

    bool free, top, autoGame = true, quiet;
    int profile;
    string[] modes = { "Everyday", "Editing", "Gaming", "Development" };
    Dictionary<int, Window> tiles = new Dictionary<int, Window>();
    double[] scale = Enumerable.Repeat(1d, SlotCount).ToArray();
    void DisposeTiles()
    {
        foreach (var win in tiles.Values)
            win.Close();
        tiles.Clear();
    }
    void Place(int id, Canvas c, double x, double y)
    {
        if (!free)
            return;
        board.Children.Remove(c);
        var win = new Window { Title = "Nyx · " + CardTitle(id),
                               WindowStyle = WindowStyle.None,
                               ResizeMode = ResizeMode.NoResize,
                               ShowInTaskbar = false,
                               AllowsTransparency = true,
                               Background = Brushes.Transparent,
                               Content = c };
        tiles[id] = win;
        var start=positions[id]??new Anchor { display=boardAnchor.display,
            x=boardAnchor.x+x*zoom,y=boardAnchor.y+y*zoom };
        FitTile(id,win,start);
        win.Loaded += (a,e)=>{ if (positions[id]!=null) MoveTo(win,positions[id]); };
        win.DpiChanged += (a,e)=>QueueScreenChange();
        win.SourceInitialized += (a, e) => SetPass(win);
        win.MouseRightButtonUp += (a, e) => menu.Show(F.Cursor.Position);
        win.PreviewKeyDown += (sender, e) =>
        {
            if (e.Key == Key.F4 && (Keyboard.Modifiers & ModifierKeys.Alt) != 0)
            {
                e.Handled = true;
                Close();
            }
        };
        win.MouseWheel += (a, e) =>
        {
            if (locked || (Keyboard.Modifiers & ModifierKeys.Control) == 0)
                return;
            scale[id] = Math.Max(.65, Math.Min(1.6, scale[id] + (e.Delta > 0 ? .1 : -.1)));
            FitTile(id,win,positions[id]);
            Glass();
            ScheduleLayoutSave();
        };
        if (desktop && !quiet)
            win.Show();
    }
    void ShowLayout()
    {
        if (!desktop || quiet || free)
            Hide();
        else
            Show();
        foreach (var w in tiles.Values)
            if (desktop && !quiet)
                w.Show();
            else
                w.Hide();
        SetPass(this);
        foreach (var t in tiles.Values)
            SetPass(t);
    }
    void SwitchProfile(int n)
    {
        Save();
        profile = n;
        if (!LoadPrefs())
        {
            cardOrder = DefaultOrder;
            mask = new[] { 63, 63, 29, 39 }[n];
            desktop = n != 2;
            tray = 3;
            unified = n == 2;
            free = false;
            top = n == 3;
            monitorMask = 0;
            positions = new Anchor[SlotCount];
            missingTiles = new Anchor[SlotCount];
            scale = Enumerable.Repeat(1d, SlotCount).ToArray();
        }
        Apply();
    }
    string ProfileFile(int n)
    {
        return System.IO.Path.Combine(Home, "profile-" + n + ".txt");
    }
    // Only the migration reader knows the positional layout versions.
    ProfileData LegacyLayout(string[] z)
    {
        if (z.Length!=21 && z.Length!=25 && z.Length!=26 && z.Length!=27 && z.Length!=29)
            throw new InvalidDataException();
        int look=int.Parse(z[0]), bitsMask=int.Parse(z[1]), trayMask=int.Parse(z[2]), monitorsMask=ReadMonitorMask(z);
        if (look<0 || look>=themes.Length || bitsMask<0 || bitsMask>(z.Length==29?255:127) || trayMask<0 || trayMask>63)
            throw new InvalidDataException();
        var order=z.Length==29?ParseOrder(z[27]):DefaultOrder;
        var visible=new List<string>();
        for (int id=0;id<6;id++) if ((bitsMask & (1<<id))!=0) visible.Add(keys[id]);
        if ((bitsMask&ClockMask)!=0) visible.Add(keys[ClockId]);
        if ((bitsMask&QualityMask)!=0) visible.Add(keys[QualityId]);
        if (bool.Parse(z[11])) visible.Add(keys[7]);
        for (int id=0;id<monitors.Count;id++) if ((monitorsMask&(1<<id))!=0) visible.Add(keys[MonitorId(id)]);
        var cards = new Dictionary<string,CardPosition>();
        int count=z.Length==29?14:z.Length==27?13:z.Length==26?12:z.Length==25?11:8;
        for (int i=0;i<count;i++)
        {
            var fields=z[13+i].Split('|');
            double x,y,k;
            if (fields.Length!=3 || !double.TryParse(fields[2],out k) || !(k>=.65 && k<=1.6)) continue;
            var card=new CardPosition { scale=k };
            if (double.TryParse(fields[0],out x) && Math.Abs(x)<100000 &&
                double.TryParse(fields[1],out y) && Math.Abs(y)<100000) card.position=LegacyAnchor(x,y);
            cards[keys[i]]=card;
        }
        double left=double.Parse(z[5]), up=double.Parse(z[6]);
        if (!(Math.Abs(left)<100000 && Math.Abs(up)<100000)) throw new InvalidDataException();
        return new ProfileData { version=1, theme=themes[look], singleTrayIcon=bool.Parse(z[3]), showDesktop=bool.Parse(z[4]),
            board=LegacyAnchor(left,up), adapter=z[7], bitsPerSecond=bool.Parse(z[8]),
            pins=z[9].Split(new[]{','},StringSplitOptions.RemoveEmptyEntries),
            detached=bool.Parse(z[10]),quietInGames=bool.Parse(z[12]),
            visible=visible.ToArray(), tray=Enumerable.Range(0,6).Where(i=>(trayMask&(1<<i))!=0).Select(i=>keys[i]).ToArray(),
            order=order.Select(i=>keys[i]).ToArray(), cards=cards };
    }
    ProfileData ReadLegacyProfile(string path)
    {
        foreach (var file in new[]{path,path+".bak"})
            try
            {
                if (!File.Exists(file) || new FileInfo(file).Length>8192) continue;
                var data=LegacyLayout(File.ReadAllLines(file));
                if (!ValidProfile(data)) continue;
                return data;
            }
            catch (Exception e) { Log.Fail("settings.legacy.layout",e); }
        return null;
    }
    partial void AddClockContent(Canvas card, ref bool compactTime);
    void DrawClock(Canvas c)
    {
        bool compactTime = false;
        AddClockContent(c, ref compactTime);
        if (Onyx) AddClockMesh(c, compactTime);
        var accent = Accent(ClockId);
        var face = new Canvas { Width = 48, Height = 48 };
        if (compactTime) face.RenderTransform = new ScaleTransform(.78, .78);
        Add(c, face, compactTime ? 17 : 20, compactTime ? 10 : 15);
        if(theme==4)
        {
            Add(face,new S.Ellipse {Width=48,Height=48,Fill=B("#550D2038"),Stroke=LensEdge,StrokeThickness=1},0,0);
            Add(face,new S.Ellipse {Width=46,Height=46,Fill=LensSheen,Stroke=InnerRim,StrokeThickness=1},1,1);
        }
        else Add(face, new S.Ellipse { Width = 46, Height = 46, Stroke = accent, StrokeThickness = 1.5, Opacity = .75 }, 1, 1);
        for (int n = 0; n < 12; n++)
            Add(face, new S.Line { X1 = 24, X2 = 24, Y1 = 4, Y2 = n % 3 == 0 ? 8 : 6,
                Stroke = accent, StrokeThickness = n % 3 == 0 ? 1.7 : 1, Opacity = .8,
                RenderTransform = new RotateTransform(n * 30, 24, 24) }, 0, 0);
        Func<double, double, Brush, RotateTransform> hand = (length, thickness, color) =>
        {
            var rot = new RotateTransform(0, 24, 24);
            Add(face, new S.Line { X1 = 24, Y1 = 24, X2 = 24, Y2 = 24 - length, Stroke = color,
                StrokeThickness = thickness, StrokeEndLineCap = PenLineCap.Round, RenderTransform = rot }, 0, 0);
            return rot;
        };
        var hour = hand(11, 2.7, ink);
        var minute = hand(16, 2, ink);
        var second = hand(18, 1.2, accent);
        Add(face, new S.Ellipse { Width = 5, Height = 5, Fill = accent }, 21.5, 21.5);
        double timeX = compactTime ? 65 : 80;
        var time = Txt(c, "", timeX, compactTime ? 6 : 13, compactTime ? 30 : 36, true);
        var period = Txt(c, "", 0, compactTime ? 21 : 33, 13, true);
        period.Foreground = accent;
        if (!Onyx) Add(c, new Border { Width = 1, Height = 42, Background = ink, Opacity = .17 }, 220, 18);
        var day = Txt(c, "", compactTime ? 18 : 233, compactTime ? 49 : 13, compactTime ? 12.5 : 18, true);
        var date = Txt(c, "", 233, compactTime ? 49 : 39, compactTime ? 12.5 : 14);
        if (!compactTime)
        {
            day.Width = date.Width = 187;
            day.TextAlignment = date.TextAlignment = TextAlignment.Right;
        }
        day.Foreground = Onyx && !compactTime ? ink : accent;
        if (Onyx) date.Foreground = OnyxMuted;
        bool twelve = regionalTime.Contains("h");
        DateTime last = DateTime.MinValue;
        Action update = () =>
        {
            DateTime now = DateTime.Now;
            second.Angle = now.Second * 6;
            if (last.Date == now.Date && last.Hour == now.Hour && last.Minute == now.Minute) return;
            last = now;
            hour.Angle = (now.Hour % 12) * 30 + now.Minute * .5;
            minute.Angle = now.Minute * 6;
            time.Text = now.ToString(twelve ? "h:mm" : "HH:mm", CultureInfo.InvariantCulture);
            time.Measure(new Size(150, 60));
            Canvas.SetLeft(period, timeX + 6 + time.DesiredSize.Width);
            period.Text = twelve ? now.ToString("tt", CultureInfo.InvariantCulture) : "";
            day.Text = now.ToString("dddd", CultureInfo.InvariantCulture);
            date.Text = now.ToString("MMMM d, yyyy", CultureInfo.InvariantCulture);
            if (compactTime)
            {
                day.Measure(new Size(150, 30));
                date.Measure(new Size(200, 30));
                if (day.DesiredSize.Width + date.DesiredSize.Width > 180)
                    date.Text = now.ToString("MMM d, yyyy", CultureInfo.InvariantCulture);
                Canvas.SetLeft(date, 25 + day.DesiredSize.Width);
            }
        };
        c.ToolTip = "Local time   ·   Click for system overview";
        updates.Add(update);
        update();
    }
    void TopCard(Canvas c)
    {
        var t = Txt(c, "Sampling…", 20, 48, 14);
        t.LineHeight = 24;
        t.Width = 401;
        t.TextTrimming = TextTrimming.CharacterEllipsis;
        updates.Add(() =>
                    {
                        Rankings();
                        if (!string.IsNullOrEmpty(topCPU))
                            t.Text = topCPU;
                    });
    }
    string topCPU = "";
    void Gallery() { OpenCenter(0); }
}
