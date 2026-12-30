using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

partial class Pulse
{
    const int QualityId = 13, QualityMask = 128;
    static readonly int[] DefaultOrder = { ClockId, 0, 1, 2, QualityId, 3, 4, 5, 6, 7, 8, 9, 10, 11, 14, 15, 16 };
    int[] cardOrder = DefaultOrder;
    static int[] ParseOrder(string value)
    {
        var parts = value.Split('|');
        var result = new int[SlotCount];
        // The last positional profile format had 14 cards. Validate the
        // original permutation before extending it with the new slots.
        if (parts.Length != SlotCount && parts.Length != 14) return DefaultOrder;
        for (int i = 0; i < parts.Length; i++)
            if (!int.TryParse(parts[i], out result[i]) || result[i] < 0 || result[i] >= parts.Length)
                return DefaultOrder;
        for (int i = parts.Length; i < SlotCount; i++) result[i] = i;
        return result.Distinct().Count() == SlotCount ? result : DefaultOrder;
    }
    static int[] InsertCard(int[] order, int source, int target, bool after)
    {
        if (source == target || !order.Contains(source) || !order.Contains(target)) return order;
        var list = order.Where(id => id != source).ToList();
        list.Insert(list.IndexOf(target) + (after ? 1 : 0), source);
        return list.ToArray();
    }
    static bool MonitorCard(int id)
    {
        return id >= 8 && id != ClockId && id != QualityId;
    }
    bool CardAvailable(int id)
    {
        return !MonitorCard(id) || (MonitorIndex(id) < monitors.Count && DeviceConfigured(MonitorIndex(id)));
    }
    bool CardEnabled(int id)
    {
        if (id == QualityId) return (mask & QualityMask) != 0;
        if (id == ClockId) return (mask & ClockMask) != 0;
        if (id >= 8) return CardAvailable(id) && MonitorEnabled(MonitorIndex(id));
        return id == 7 ? top : id == 6 ? sensorTile : (mask & (1 << id)) != 0;
    }
    static bool SmallMeter(int id) { return id == 0 || id == 1 || id == 3 || id == 4; }
    static IEnumerable<int[]> Rows(int[] ids,Dictionary<int,int> styles=null)
    {
        for (int i = 0; i < ids.Length; i++)
        {
            int first = ids[i];
            if (SmallMeter(first) && i + 1 < ids.Length && SmallMeter(ids[i+1]) &&
                (styles==null || (styles[first]!=CoreStyle && styles[ids[i+1]]!=CoreStyle &&
                 (styles[first]==StripStyle)==(styles[ids[i+1]]==StripStyle))))
                yield return new[] { first, ids[++i] };
            else yield return new[] { first };
        }
    }
    // Shift-drag uses board coordinates so zoom and desktop DPI do not change drop positions.
    Border dropLine;
    int dropTarget = -1;
    bool dropAfter;
    void ClearDrop()
    {
        if (dropLine != null) board.Children.Remove(dropLine);
        dropLine = null;
        dropTarget = -1;
    }
    void ShowDropTarget(Canvas source, Point p)
    {
        Canvas hit = null;
        Rect bounds = Rect.Empty;
        foreach (var other in board.Children.OfType<Canvas>())
        {
            if (source == other || !(other.Tag is int) || Equals(source.Tag,other.Tag)) continue;
            // Bento tiles can span two columns. The board point already
            // accounts for the board zoom, but not per-tile scaling.
            bounds = new Rect(Canvas.GetLeft(other), Canvas.GetTop(other),
                              other.Width * other.RenderTransform.Value.M11,
                              other.Height * other.RenderTransform.Value.M22);
            if (bounds.Contains(p)) { hit = other; break; }
        }
        if (hit == null) { ClearDrop(); return; }
        double x = bounds.X, y = bounds.Y;
        bool half = bounds.Width < 300;
        dropAfter = half ? p.X > x + bounds.Width / 2 : p.Y > y + bounds.Height / 2;
        dropTarget = (int)hit.Tag;
        if (dropLine == null)
        {
            dropLine = new Border { Background = Accent(0), CornerRadius = new CornerRadius(2), IsHitTestVisible = false };
            board.Children.Add(dropLine);
        }
        dropLine.Width = half ? 4 : bounds.Width - 32;
        dropLine.Height = half ? bounds.Height - 32 : 4;
        Canvas.SetLeft(dropLine, x + (half ? (dropAfter ? bounds.Width - 5 : 1) : 16));
        Canvas.SetTop(dropLine, y + (half ? 16 : (dropAfter ? bounds.Height - 5 : 1)));
    }
    static void CheckOrder()
    {
        var next = InsertCard(DefaultOrder,5,ClockId,false);
        if (next[0]!=5 || next[1]!=ClockId || !ParseOrder(string.Join("|",next)).SequenceEqual(next) ||
            !ParseOrder(string.Join("|",next.Take(14))).SequenceEqual(next) ||
            ParseOrder(string.Join("|",next.Take(13).Concat(new[]{14})))!=DefaultOrder ||
            ParseOrder("0|0")!=DefaultOrder || ParseOrder(string.Join("|",new int[SlotCount]))!=DefaultOrder ||
            !InsertCard(next,5,4,true).SequenceEqual(DefaultOrder) ||
            Rows(new[]{1,0,2,3,5}).Count()!=4)
            throw new InvalidDataException("Card order");
        Console.WriteLine("Board order, paired meters and malformed layout fallback passed");
    }
}
