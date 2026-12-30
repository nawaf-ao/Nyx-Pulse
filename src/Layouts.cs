using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using F = System.Windows.Forms;

partial class Pulse
{
    int expandedMeter = -1;
    bool InFocus { get { return !free && boardMode == 3; } }
    static int FocusMeter(double x) { return meterIds[Math.Max(0,Math.Min(3,(int)((x-13)/104)))]; }

    // Expansion is transient. Never write a new style, order, visibility mask or
    // detached position merely because the user asked for a closer look.
    bool ToggleExpansion(int id)
    {
        if (free || through || !SmallMeter(id) || (!InFocus && !CardEnabled(id))) return false;
        expandedMeter = expandedMeter == id ? -1 : id;
        Layout();
        return true;
    }

    double BodyHeight(int id)
    {
        return id == ClockId ? 78 : id == QualityId ? 156 : id >= 8 ? monitors[MonitorIndex(id)].height :
            !SmallMeter(id) ? 186 : meterStyles[id] == StripStyle ? 76 : meterStyles[id] == CoreStyle ? 164 : 186;
    }

    // Logical coordinates are used for both hit testing and the wallpaper crop.
    // Uniform scaling preserves the artwork's native aspect ratio.
    sealed class BoardSlot
    {
        public int id;
        public double x, y, w, h, factor = 1;
        public bool compact, detail, focus;
        public Rect Bounds { get { return new Rect(x,y,w*factor,h*factor); } }
    }
    static double DockWidth(int id)
    {
        return SmallMeter(id) ? 108 : id == ClockId ? 126 : id == 2 ? 178 : id >= 8 ? 158 : 142;
    }
    List<BoardSlot> BoardSlots(double available)
    {
        var slots = new List<BoardSlot>();
        int mode = free ? 0 : boardMode;
        int detail = free ? -1 : expandedMeter;
        double gap = free ? 14 : cardGap;
        if (mode == 3)
        {
            slots.Add(new BoardSlot { id=0, w=442, h=detail<0 ? 88 : 226, focus=true, detail=detail>=0 });
            return slots;
        }
        var ids = cardOrder.Where(CardEnabled).ToArray();
        if (mode == 2)
        {
            double x=0, y=0;
            foreach (int i in ids)
            {
                double w=DockWidth(i);
                if (x>0 && x+w>available) { y+=70+gap; x=0; }
                slots.Add(new BoardSlot { id=i, x=x, y=y, w=w, h=70, compact=true });
                x+=w+gap;
            }
            // Keep the dock's order and row heights intact while inspecting.
            if (ids.Contains(detail))
            {
                double width=slots.Max(t=>t.Bounds.Right);
                double left=slots.First(t=>t.id==detail).x;
                slots.Add(new BoardSlot { id=detail, x=Math.Max(0,Math.Min(left,width-442)), y=y+70+gap,
                    w=442, h=218, detail=true });
            }
            return slots;
        }
        bool bento=mode==1;
        bool two=bento && available >= 884+gap;
        double[] heights={0,0};
        Func<int,int> size = id=>bento && id!=detail ? tileSizes[id] : 0;
        for (int n=0;n<ids.Length;n++)
        {
            int a=ids[n], b=n+1<ids.Length ? ids[n+1] : -1;
            bool small=size(a)==2;
            bool pair=b>=0 && a!=detail && b!=detail &&
                ((small && size(b)==2) ||
                 (size(a)==0 && size(b)==0 && SmallMeter(a) && SmallMeter(b) &&
                  meterStyles[a]!=CoreStyle && meterStyles[b]!=CoreStyle &&
                  (meterStyles[a]==StripStyle)==(meterStyles[b]==StripStyle)));
            bool large=two && size(a)==1;
            int column=two && !large && heights[1]<heights[0] ? 1 : 0;
            double y=large ? Math.Max(heights[0],heights[1]) : heights[column];
            double factor=large ? (884+gap)/442 : pair ? (442-gap)/428 : 1;
            double h=small ? 70 : a==detail ? 218 : BodyHeight(a);
            for (int j=0;j<(pair?2:1);j++)
                slots.Add(new BoardSlot { id=j==0?a:b, x=column*(442+gap)+j*(214*factor+gap), y=y,
                    w=pair?214:442, h=h, compact=small, factor=factor, detail=a==detail });
            if (pair) n++;
            heights[column]=y+h*factor+gap;
            if (large) heights[1]=heights[0];
        }
        return slots;
    }

    void ArrangeBoard()
    {
        if (free || (!InFocus && expandedMeter>=0 && !CardEnabled(expandedMeter))) expandedMeter=-1;
        double available=(ForAnchor(boardAnchor).width-12)/(compact?.83:1);
        var slots=BoardSlots(available);
        var placed=new List<Tuple<BoardSlot,Canvas>>();
        foreach (var item in slots)
        {
            var t=item;
            int id=t.id;
            WithSkin(id,()=>
            {
                var c=Card(id,t.x,t.y,t.w,t.h,t.compact || t.focus || t.detail);
                if (t.factor!=1) c.RenderTransform=new ScaleTransform(t.factor,t.factor);
                if (t.focus) DrawFocus(c);
                else if (t.detail) DrawInspection(c,id,0);
                else if (t.compact) DrawDock(c,id);
                else BuildTileBody(c,id,t.w);
                FinishTile(c,id);
                placed.Add(Tuple.Create(t,c));
            });
        }
        board.Width=slots.Count==0 ? 442 : slots.Max(t=>t.Bounds.Right);
        board.Height=slots.Count==0 ? 1 : slots.Max(t=>t.Bounds.Bottom);
        FitBoard();
        if(free) foreach (var item in placed)
            Place(item.Item1.id,item.Item2,item.Item1.x,item.Item1.y);
        Glass();
    }

    string DockValue(int id)
    {
        if (SmallMeter(id)) return r[id].text+r[id].unit;
        if (id==ClockId) return DateTime.Now.ToString(regionalTime.Contains("h")?"h:mm tt":"HH:mm");
        if (id==QualityId) return pingError || quality.samples.Count==0 ? "—" :
            quality.samples.Last()<0 ? "No reply" : quality.samples.Last()+" ms";
        if (id==2) return "↓ "+r[2].text+r[2].unit;
        if (id==5)
        {
            var disk=disks.Where(d=>d.Ready).OrderByDescending(d=>d.pct).FirstOrDefault();
            return disk==null?"—":disk.id+"  "+disk.pct.ToString("0")+"%";
        }
        if (id==6) return cpuTemp;
        if (id==7) return string.IsNullOrEmpty(topCPU)?"—":topCPU.Split('\n')[0].Trim();
        bool blocked=false;
        CheckMonitorAccess(MonitorIndex(id),ref blocked);
        if (blocked) return "Hidden";
        var m=monitors[MonitorIndex(id)];
        if(m.remote>=0 && !devices[m.remote].Enabled)
            return devices[m.remote].Host==""?"Not set up":"Paused";
        return m.data==null?"Waiting…":Stale(m)?"Stale":m.data.status;
    }

    void MeterShortcut(Canvas c,int id)
    {
        c.ToolTip="Alt + click to expand or collapse history";
        c.MouseRightButtonUp+=(s,e)=>
        {
            e.Handled=true;
            var pointer=e.GetPosition(c);
            SelectMeterMenu(InFocus ? (pointer.Y>=81 && expandedMeter>=0 ? expandedMeter : FocusMeter(pointer.X)) : id);
            menu.Show(F.Cursor.Position);
        };
    }

    void DrawDock(Canvas c,int id)
    {
        double w=c.Width-32;
        string title=id==1?"RAM":id==6?"CPU temp":id==5?"Fullest drive":id==QualityId?"Ping":CardTitle(id);
        var label=Txt(c,title,16,10,12,true);
        label.Foreground=Accent(id);
        label.Width=w;
        label.TextTrimming=TextTrimming.CharacterEllipsis;
        var value=Txt(c,"",15,28,22,true);
        value.Width=w;
        value.TextTrimming=TextTrimming.CharacterEllipsis;
        if (SmallMeter(id)) MeterShortcut(c,id);
        Action update=()=>
        {
            if (id==ClockId) label.Text=DateTime.Now.ToString("ddd, MMM d");
            if (id==2) label.Text="↑ "+r[6].text+r[6].unit;
            string text=DockValue(id);
            if (text==value.Text) return;
            value.Text=text;
            value.FontSize=Math.Min(text.Length>12?14:text.Length>8?17:22,
                Math.Max(13,Math.Floor(w/(.62*Math.Max(1,text.Length)))));
            Canvas.SetTop(value,28+(22-value.FontSize)*.8);
        };
        updates.Add(update);
        update();
    }

    void DrawFocus(Canvas c)
    {
        MeterShortcut(c,0);
        for(int n=0;n<4;n++)
        {
            int id=meterIds[n];
            double x=22+n*104;
            var label=Txt(c,id==1?"RAM":name[id],x,12,12,true);
            label.Foreground=Accent(id);
            var value=Txt(c,"",x-1,29,25,true);
            Add(c,new Border { Background=ink,Opacity=.14,Width=84,Height=3,CornerRadius=new CornerRadius(2) },x,68);
            var mark=new Border { Background=Accent(id),Height=3,CornerRadius=new CornerRadius(2) };
            Add(c,mark,x,68);
            Action update=()=>
            {
                value.Text=DockValue(id);
                mark.Width=.84*Math.Max(0,Math.Min(100,r[id].val));
            };
            updates.Add(update);
            update();
        }
        if (expandedMeter>=0) DrawInspection(c,expandedMeter,81);
    }

    void DrawInspection(Canvas c,int id,double y)
    {
        if (!InFocus) MeterShortcut(c,id);
        Txt(c,name[id],20,y+16,16,true).Foreground=Accent(id);
        var value=Txt(c,"",132,y+17,13,true);
        value.Width=290;
        value.TextAlignment=TextAlignment.Right;
        var graph=Graph(c,id,20,y+52,402,InFocus ? 68 : 76);
        var caption=InFocus ? null : Txt(c,"",20,141,12);
        if (caption!=null) {caption.Width=402; caption.TextTrimming=TextTrimming.CharacterEllipsis;}
        Action update=()=>
        {
            var sample=r[id];
            var list=sample.hist;
            value.Text=list.Count==0 ? "Waiting for readings" :
                DockValue(id)+"    ·    Avg "+list.Average().ToString("0")+"%    ·    Peak "+list.Max().ToString("0")+"%";
            graph();
            if(caption!=null) caption.Text=sample.sub;
        };
        updates.Add(update);
        update();
    }

    void CheckLayouts()
    {
        var priorSizes=(int[])tileSizes.Clone();
        var anchor=boardAnchor;
        var missing=missingBoard;
        bool detached=free, passes=through, priorTop=top, priorSensors=sensorTile;
        int mode=boardMode, gap=cardGap, expanded=expandedMeter, visible=mask, monitorsShown=monitorMask;
        try
        {
            through=free=false;
            top=sensorTile=true;
            mask=255;
            monitorMask=(1<<monitors.Count)-1;
            int[] enabled=cardOrder.Where(CardEnabled).ToArray();
            foreach (int m in new[]{0,1,2,3})
            foreach (int g in new[]{8,24})
            foreach (int detail in new[]{-1,3})
            foreach (int width in new[]{640,720,841,884,898,1200,3000})
            {
                boardMode=m; cardGap=g; expandedMeter=detail;
                for(int i=0;i<SlotCount;i++) tileSizes[i]=i%3;
                var slots=BoardSlots(width);
                if(m==3)
                {
                    if(slots.Count!=1 || !slots[0].focus || slots[0].detail!=(detail>=0))
                        throw new InvalidDataException("Focus shape");
                }
                else if(!slots.Select(t=>t.id).Distinct().SequenceEqual(enabled) ||
                    slots.Count(t=>t.detail)!=(detail<0?0:1))
                    throw new InvalidDataException("Lost card or expansion");
                for(int j=0;j<slots.Count;j++)
                {
                    Rect box=slots[j].Bounds;
                    if(box.Width<100 || box.Height<65 || box.Right>width+.01 ||
                        slots.Take(j).Any(t=>t.Bounds.IntersectsWith(box)))
                        throw new InvalidDataException("Card overlap");
                }
                if(m==2 && width==640 && slots.Max(t=>t.y)==0)
                    throw new InvalidDataException("Dock must wrap");
                if(m==1 && width>1000 && slots.All(t=>t.Bounds.Width<880))
                    throw new InvalidDataException("Missing full-width Bento card");
            }
            if(FocusMeter(0)!=0 || FocusMeter(135)!=1 || FocusMeter(270)!=3 || FocusMeter(441)!=4)
                throw new InvalidDataException("Focus hit zones");
            free=true;
            if(ToggleExpansion(0) || BoardSlots(640).Any(t=>t.compact || t.detail || t.focus))
                throw new InvalidDataException("Detached board isolation");
            free=false;
            through=true;
            if(ToggleExpansion(0)) throw new InvalidDataException("Click-through expansion");
            through=false;
            if(ToggleExpansion(2)) throw new InvalidDataException("Non-meter expansion");
            expandedMeter=-1;
            cardGap=14;
            mask=31; top=sensorTile=false; monitorMask=0;
            foreach(int m in new[]{0,1,2,3})
            {
                boardMode=m;
                Layout();
                double height=board.Height;
                if(m==3)
                {
                    var screen=ForAnchor(boardAnchor);
                    boardAnchor=screen.FitPoint(new Anchor {display=screen.id,x=20,y=screen.height},Width,Height);
                    FitBoard();
                }
                double savedY=boardAnchor.y;
                if(!ToggleExpansion(1) || expandedMeter!=1 || mask!=31 ||
                    (m==3 && (board.Children.Count!=1 || board.Height<=height)))
                    throw new InvalidDataException("Inline expansion");
                if(m==3 && (boardAnchor.y!=savedY || previewAnchor==null || previewAnchor.y>=savedY))
                    throw new InvalidDataException("Expansion moved saved position");
                RunUpdates();
                if(!ToggleExpansion(1) || expandedMeter!=-1 || board.Height!=height || mask!=31 || previewAnchor!=null || boardAnchor.y!=savedY)
                    throw new InvalidDataException("Inline collapse");
            }
            Console.WriteLine("Group sizing, Bento spans, Dock wrapping, Focus routing, inline history and detached isolation passed");
        }
        finally
        {
            free=detached; through=passes; boardMode=mode; cardGap=gap;
            expandedMeter=expanded; Array.Copy(priorSizes,tileSizes,SlotCount); mask=visible; monitorMask=monitorsShown;
            top=priorTop; sensorTile=priorSensors;
            boardAnchor=anchor; missingBoard=missing;
            Layout();
        }
    }
}
