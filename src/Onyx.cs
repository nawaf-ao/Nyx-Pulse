using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using S = System.Windows.Shapes;

partial class Pulse
{
    const int OnyxTheme = 3, GlassTheme = 4, AfterglowTheme = 7;
    static bool SupportsOled(int skin) { return skin==OnyxTheme || skin==AfterglowTheme; }
    static readonly string[] ThemeNames = { "Frost", "Pure", "Ambient", "Onyx", "Glass", "Carbon", "Minimal", "Afterglow" };
    static readonly FontFamily OnyxFont = new FontFamily("Segoe UI Variable Text, Segoe UI");
    bool Onyx { get { return theme >= OnyxTheme; } }
    Brush OnyxBlue { get { return theme>=4?SkinAccent(theme,0):B("#84B3FF"); } }
    Brush OnyxMuted { get { return B(theme==4?"#DFECF9":"#A9AFB8"); } }
    Brush OnyxWarn { get { return B("#FFE269"); } }
    Brush OnyxRed { get { return B("#FF6277"); } }
    Brush OnyxRule { get { return B(theme==4?"#32FFFFFF":"#2A2D32"); } }

    // A fixed, decorative clock header. Draw the whole mesh once, never per sample.
    static DrawingImage clockMesh;
    static DrawingImage ClockMesh()
    {
        if (clockMesh != null) return clockMesh;
        var drawing = new DrawingGroup();
        using (var dc = drawing.Open())
        {
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, 200, 76));
            for (int i = 0; i < 50; i++)
            {
                double t = i / 49.0;
                double fade = Math.Pow(Math.Sin(Math.PI * t), 1.5);
                for (int j = -6; j <= 6; j++)
                {
                    double phase = 2 * Math.PI * t + j * .21;
                    double y = 38 + 12 * Math.Sin(phase) + j * 3.6;
                    double light = Math.Exp(-Math.Pow(j + 2 * Math.Cos(phase), 2) / 2.8);
                    dc.PushOpacity(fade * (.22 + .78 * light));
                    dc.DrawRectangle(B(light > .8 ? "#BDD6FF" : "#79A9F4"), null,
                                     new Rect(i * 4 + .5, y - 1.25, 2.8, 2.6));
                    dc.Pop();
                }
            }
        }
        clockMesh = new DrawingImage(drawing);
        clockMesh.Freeze();
        return clockMesh;
    }
    void AddClockMesh(Canvas card, bool compactTime)
    {
        var wave = new Image { Source = ClockMesh(), IsHitTestVisible = false, Stretch = Stretch.Uniform,
            Width = compactTime ? 104 : 160, Height = compactTime ? 48 : 76 };
        // Background of the clock, below both optional content and time labels.
        Canvas.SetLeft(wave, compactTime ? 157 : 161);
        Canvas.SetTop(wave, 1);
        if(theme==4)
        {
            wave.Opacity=.6;
            // The glass sheet is the first child. Keep the mesh behind the weather.
            card.Children.Insert(1,wave);
        }
        else card.Children.Insert(1, wave);
    }
    void OnyxIcon(Canvas c, S.Path path)
    {
        Add(c, new Border { Width = 28, Height = 28, Background = theme==4?LensButton:B(theme==5?"#352E25":theme==6?"#00000000":"#1B2C48"),
            BorderBrush=theme==4?LensEdge:null, BorderThickness=new Thickness(theme==4?.9:0),
            CornerRadius = new CornerRadius(theme==4?10:8) }, 15, 12);
        path.StrokeStartLineCap = path.StrokeEndLineCap = PenLineCap.Round;
        path.RenderTransform = new ScaleTransform(.68,.68);
        Add(c, path, 21, 18);
    }

    // Constrain the status to the right of the title even on wide local widgets.
    Action<string, Brush> CardStatus(Canvas card, double x, double y, double width)
    {
        var text = Txt(card, "", x, y, 12, true);
        text.TextTrimming = TextTrimming.CharacterEllipsis;
        text.TextAlignment = TextAlignment.Right;
        if (!Onyx)
        {
            text.Width = width;
            return (label, color) => { text.Text = label; text.Foreground = color; };
        }
        card.Children.Remove(text);
        text.MaxWidth = width - 18;
        var badge = new Border { Padding = new Thickness(9, 3, 9, 3), CornerRadius = new CornerRadius(7),
            Child = text, IsHitTestVisible = false };
        Canvas.SetRight(badge, card.Width - x - width);
        Canvas.SetTop(badge, 14);
        card.Children.Add(badge);
        return (label, color) =>
        {
            text.Text = label;
            text.Foreground = color;
            badge.Visibility = string.IsNullOrEmpty(label) ? Visibility.Collapsed : Visibility.Visible;
            badge.Background = B(color == OnyxRed ? "#431721" : color == OnyxWarn ? "#383117" : theme==4?"#4A081D33":theme==5?"#403023":theme==6?"#182126":"#1B2C48");
        };
    }

    void CheckHiddenGallery()
    {
        var prior = CaptureProfile(false);
        try
        {
            desktop = false;
            mask = ClockMask | 3;
            top = false;
            monitorMask = 0;
            tray = 1;
            Gallery();
            var snapshot=EncodeJson(CapturePreferences());
            int previousTheme=theme;
            var sample=centerSample.Child;
            centerLook.SelectedIndex=theme==OnyxTheme?1:OnyxTheme;
            centerStartup.IsChecked=true;
            for(int i=1;i<5;i++) centerPage(i);
            if (sample==centerSample.Child || previousTheme!=theme)
                throw new InvalidDataException("Draft preview changed active settings");
            centerCancel.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (gallery!=null || theme!=previousTheme || snapshot!=EncodeJson(CapturePreferences()))
                throw new InvalidDataException("Cancelled draft changed preferences");
            Gallery();
            centerLook.SelectedIndex=OnyxTheme;
            int oldStyle=meterStyles[0];
            scale[0]=1.25;
            meterStyles[0]=(oldStyle+1)%4;
            pinned=new[]{"Z:"};
            centerApply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (scale[0]!=1.25 || !pinned.Contains("Z:") || meterStyles[0]!=(oldStyle+1)%4)
                throw new InvalidDataException("Editor reverted a live change");
            meterStyles[0]=oldStyle;
            MarkMeterChoices();
            Console.WriteLine("Control center preserved detached resizing, pin and meter changes");
            if (!Onyx || desktop || mask != (ClockMask | 3) || tray != 1 || monitorMask != 0)
                throw new InvalidDataException("Hidden appearance change lost selections: mask=" + mask + " desktop=" + desktop);
            Console.WriteLine("Hidden gallery preserves desktop visibility and selected cards on theme change");
        }
        finally
        {
            if (gallery != null) gallery.Close();
            RestoreProfile(prior, false);
            Apply();
        }
    }

    void CheckOnyx()
    {
        int prior = theme, previousMask = mask, previousTint = tintIndex;
        bool wasFree = free;
        var previousMeters = meterStyles;
        try
        {
            theme = OnyxTheme;
            tintIndex = 0;
            free = false;
            mask |= ClockMask | 1 | 2 | 8 | 16;
            meterStyles = meterIds.ToDictionary(id => id, id => Array.IndexOf(meterIds, id));
            Layout();
            var cards = board.Children.OfType<Canvas>().ToDictionary(c => (int)c.Tag);
            var wave = cards[ClockId].Children.OfType<Image>().Single();
            if (!wave.Source.IsFrozen || wave.Source != ClockMesh() || wave.IsHitTestVisible ||
                Accent(0) != OnyxBlue || cards.Values.Any(c => ((RectangleGeometry)c.Clip).RadiusX != 13))
                throw new InvalidDataException("Onyx face");
            foreach (int id in meterIds)
                if (cards[id].Children.OfType<PercentDial>().Any() != (meterStyles[id] > 0))
                    throw new InvalidDataException("Onyx per-widget design");
            tintIndex = 2;
            if (Accent(0) != B(colors[1])) throw new InvalidDataException("Onyx tint override");
            theme = 1;
            tintIndex = 0;
            Layout();
            if (Accent(0) != B(pure[0]) || board.Children.OfType<Canvas>().Any(c => c.Children.OfType<Image>().Any()))
                throw new InvalidDataException("Onyx theme leaked");
            Console.WriteLine("Onyx mesh, independent designs, tint and theme reset passed");
        }
        finally
        {
            theme = prior; mask = previousMask; tintIndex = previousTint;
            free = wasFree; meterStyles = previousMeters;
            Layout();
        }
    }
}
