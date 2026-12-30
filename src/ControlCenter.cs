using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using S = System.Windows.Shapes;

partial class Pulse
{
    // Only literal, application-owned templates are parsed here. Values bind as text.
    const string CenterSkin=@"<ResourceDictionary xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>
    <Style TargetType='Button'>
      <Setter Property='Cursor' Value='Hand'/><Setter Property='Padding' Value='15,8'/>
      <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'>
        <Border x:Name='box' BorderThickness='1' CornerRadius='8' BorderBrush='{TemplateBinding BorderBrush}' Background='{TemplateBinding Background}' Padding='{TemplateBinding Padding}'>
          <ContentPresenter HorizontalAlignment='{TemplateBinding HorizontalContentAlignment}' VerticalAlignment='Center' RecognizesAccessKey='True'/>
        </Border>
        <ControlTemplate.Triggers>
          <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='box' Property='BorderBrush' Value='#7798C4'/></Trigger>
          <Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='box' Property='BorderBrush' Value='White'/></Trigger>
          <Trigger Property='IsPressed' Value='True'><Setter TargetName='box' Property='Opacity' Value='0.7'/></Trigger>
        </ControlTemplate.Triggers>
      </ControlTemplate></Setter.Value></Setter>
    </Style>
    <Style TargetType='CheckBox'>
      <Setter Property='Foreground' Value='#EBEDF1'/><Setter Property='Cursor' Value='Hand'/>
      <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='CheckBox'>
        <StackPanel Orientation='Horizontal' Background='Transparent'>
          <Border x:Name='box' Width='17' Height='17' CornerRadius='5' BorderThickness='1' BorderBrush='#848C98' Background='#1B1D22'>
            <Path x:Name='mark' Visibility='Hidden' StrokeThickness='1.8' Stroke='#0B1728' Data='M0 4 L3 7 L10 0' HorizontalAlignment='Center' VerticalAlignment='Center'/>
          </Border>
          <ContentPresenter Margin='9,0,0,0' VerticalAlignment='Center' RecognizesAccessKey='True'/>
        </StackPanel>
        <ControlTemplate.Triggers>
          <Trigger Property='IsChecked' Value='True'><Setter TargetName='box' Property='Background' Value='#8AB7FF'/><Setter TargetName='mark' Property='Visibility' Value='Visible'/></Trigger>
          <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='box' Property='BorderBrush' Value='White'/></Trigger>
          <Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='box' Property='BorderBrush' Value='White'/></Trigger>
          <Trigger Property='IsEnabled' Value='False'><Setter Property='Opacity' Value='0.5'/></Trigger>
        </ControlTemplate.Triggers>
      </ControlTemplate></Setter.Value></Setter>
    </Style>
    <ControlTemplate x:Key='RangeBar' TargetType='RepeatButton'>
      <Grid Background='Transparent'><Border Height='5' CornerRadius='2.5' Background='{TemplateBinding Background}'/></Grid>
    </ControlTemplate>
    <Style x:Key='AppearanceSlider' TargetType='Slider'>
      <Setter Property='Height' Value='32'/>
      <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Slider'>
        <Border x:Name='outline' BorderThickness='1' CornerRadius='8' BorderBrush='Transparent' Background='Transparent' Padding='4,0'>
          <Grid>
            <Border Height='5' CornerRadius='2.5' Background='#354050'/>
            <Track x:Name='PART_Track'>
              <Track.DecreaseRepeatButton>
                <RepeatButton Template='{StaticResource RangeBar}' Background='#8AB7FF' Focusable='False' Command='Slider.DecreaseLarge'/>
              </Track.DecreaseRepeatButton>
              <Track.IncreaseRepeatButton>
                <RepeatButton Template='{StaticResource RangeBar}' Background='Transparent' Focusable='False' Command='Slider.IncreaseLarge'/>
              </Track.IncreaseRepeatButton>
              <Track.Thumb>
                <Thumb Width='18' Height='30' Focusable='False'>
                  <Thumb.Template><ControlTemplate TargetType='Thumb'>
                    <Grid Background='Transparent'><Ellipse Width='16' Height='16' Fill='#F5F9FF' Stroke='#A3C8FF'/></Grid>
                  </ControlTemplate></Thumb.Template>
                </Thumb>
              </Track.Thumb>
            </Track>
          </Grid>
        </Border>
        <ControlTemplate.Triggers>
          <Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='outline' Property='BorderBrush' Value='#A4CBFF'/></Trigger>
          <Trigger Property='IsEnabled' Value='False'><Setter Property='Opacity' Value='.42'/></Trigger>
        </ControlTemplate.Triggers>
      </ControlTemplate></Setter.Value></Setter>
    </Style>
    <Style TargetType='ComboBoxItem'><Setter Property='Padding' Value='10,6'/>
      <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ComboBoxItem'>
        <Border x:Name='item' Background='#212329' Padding='{TemplateBinding Padding}'><ContentPresenter/></Border>
        <ControlTemplate.Triggers>
          <Trigger Property='IsSelected' Value='True'><Setter TargetName='item' Property='Background' Value='#284369'/></Trigger>
          <Trigger Property='IsHighlighted' Value='True'><Setter TargetName='item' Property='Background' Value='#385882'/></Trigger>
        </ControlTemplate.Triggers>
      </ControlTemplate></Setter.Value></Setter>
    </Style>
    <Style TargetType='ComboBox'>
      <Setter Property='Foreground' Value='#F5F7FA'/><Setter Property='MinHeight' Value='34'/><Setter Property='MaxDropDownHeight' Value='280'/>
      <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ComboBox'>
        <Grid>
          <ToggleButton Focusable='False' IsChecked='{Binding IsDropDownOpen,Mode=TwoWay,RelativeSource={RelativeSource TemplatedParent}}' ClickMode='Press'>
            <ToggleButton.Template><ControlTemplate TargetType='ToggleButton'>
              <Border BorderThickness='1' CornerRadius='7' Background='#1D2025' BorderBrush='#363A42' x:Name='face'>
                <Path Data='M0 0 L4 4 L8 0' StrokeThickness='1.5' Stroke='#B9C1CE' HorizontalAlignment='Right' Margin='0,0,12,0' VerticalAlignment='Center'/>
              </Border>
              <ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='face' Property='BorderBrush' Value='#84B3FF'/></Trigger></ControlTemplate.Triggers>
            </ControlTemplate></ToggleButton.Template>
          </ToggleButton>
          <ContentPresenter Margin='11,0,30,0' Content='{TemplateBinding SelectionBoxItem}' VerticalAlignment='Center' IsHitTestVisible='False'/>
          <Popup Name='PART_Popup' AllowsTransparency='True' Placement='Bottom' IsOpen='{TemplateBinding IsDropDownOpen}' Focusable='False'>
            <Border MinWidth='{Binding ActualWidth,RelativeSource={RelativeSource TemplatedParent}}' BorderBrush='#455062' BorderThickness='1' Background='#212329' CornerRadius='6' Padding='3'>
              <ScrollViewer MaxHeight='{TemplateBinding MaxDropDownHeight}' VerticalScrollBarVisibility='Auto'><ItemsPresenter/></ScrollViewer>
            </Border>
          </Popup>
        </Grid>
      </ControlTemplate></Setter.Value></Setter>
    </Style>
    </ResourceDictionary>";

    static TextBlock CenterText(string label,double size,string color,bool bold=false)
    {
        return new TextBlock {Text=label,Foreground=B(color),FontSize=size,FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,
            VerticalAlignment=VerticalAlignment.Center,TextWrapping=TextWrapping.Wrap};
    }
    static void CenterGroup(StackPanel panel,string text)
    {
        var title=CenterText(text,16,"#F4F5F8",true);
        title.Margin=new Thickness(0,17,0,8);
        panel.Children.Add(title);
    }
    static TextBlock CenterNote(StackPanel panel,string text)
    {
        var note=CenterText(text,12.5,"#ADB6C4");
        note.Margin=new Thickness(0,2,0,10);
        panel.Children.Add(note);
        return note;
    }
    // Sliders and choices own a labelled row. Collapse the entire row, including
    // spacing and readouts, without destroying its draft or tab order.
    static void ShowCenterRow(FrameworkElement field,bool show)
    {
        FrameworkElement row=field.Parent as Grid ?? field;
        row.Visibility=show?Visibility.Visible:Visibility.Collapsed;
    }
    static CheckBox CenterToggle(StackPanel panel,string text,bool on)
    {
        var option=new CheckBox { Content=text,IsChecked=on,Margin=new Thickness(0,6,0,6) };
        AutomationProperties.SetName(option,text);
        panel.Children.Add(option);
        return option;
    }
    static ComboBox CenterChoice(StackPanel panel,string title,string[] options,int index)
    {
        var line=new Grid { Margin=new Thickness(0,5,0,5) };
        var label=CenterText(title,14,"#E4E7EC");
        label.Margin=new Thickness(0,0,229,0);
        line.Children.Add(label);
        var choice=new ComboBox {ItemsSource=options,SelectedIndex=index,HorizontalAlignment=HorizontalAlignment.Right,Width=217};
        AutomationProperties.SetName(choice,title);
        line.Children.Add(choice);
        panel.Children.Add(line);
        return choice;
    }
    static Button CenterButton(string text,Action run,bool primary=false)
    {
        var button=new Button {Content=text,FontWeight=FontWeights.SemiBold,Background=B(primary?"#91BCFF":"#1D2025"),
            Foreground=B(primary?"#0B1728":"#EFF2F9"),BorderBrush=B(primary?"#91BCFF":"#31353C"),
            Margin=new Thickness(0,0,8,0),HorizontalContentAlignment=HorizontalAlignment.Center};
        button.Click+=(s,e)=>run();
        AutomationProperties.SetName(button,text);
        return button;
    }
    // No connection to sensors, history, profiles or a second application instance.
    static Canvas CenterPreview(int theme,int tint,int id,int design,bool oled)
    {
        return StyledPreview(theme,tint,id,design,oled,0,0);
    }
    static Canvas StyledPreview(int theme,int tint,int id,int design,bool oled,int face,int corners,int transparency=DefaultGlass)
    {
        var c=new Canvas {Width=442,Height=164};
        bool light=theme==1;
        string[] grounds={"#213351","#FBFBFE","#192337",oled?"#000000":"#111214"};
        var accent=theme>=4 && tint==0?SkinAccent(theme,id):
            B(tint==0?(theme==3?"#84B3FF":(light?pure:colors)[id]):(light?pure:colors)[tint-1]);
        var fg=B(light?"#172136":"#F6F7F9");
        var muted=B(light?"#505B70":"#BBC6D6");
        double height=design==StripStyle?76:164, y=(164-height)/2;
        if(theme>=4) SampleSurface(c,theme,y,height,corners,transparency,oled);
        else Add(c,new Border {Background=B(grounds[theme]),Width=442,Height=height,
            CornerRadius=new CornerRadius(corners==1?30:corners==2?5:theme==3?13:22),
            BorderThickness=new Thickness(1),BorderBrush=B(light?"#CDD3DD":"#39404A")},0,y);
        if(design==CoreStyle)
        {
            var rings=new CoreRings(id,light);
            rings.Set(46,67,32,52);
            Add(c,rings,0,0);
            return c;
        }
        int index=Array.IndexOf(meterIds,id);
        int value=new[]{46,67,32,52}[index];
        Action<string,double,double,double,Brush> label=(s,x,top,size,col)=>
            Add(c,new TextBlock {Text=s,FontFamily=FaceFont(face),FontWeight=FontWeights.SemiBold,FontSize=size,Foreground=col,Effect=theme==4 && transparency>=55 && !SystemParameters.HighContrast?GlassTypeShadow:null},x,top);
        label(MeterName(id),22,y+15,15,accent);
        string sub=new[]{"4.2 GHz","21.4 of 32 GiB","56 °C","8.3 of 16 GiB"}[index];
        if(design!=StripStyle)
        {
            label(value+"%",20,43,42,fg);
            label(sub,22,116,14,muted);
        }
        else {label(sub,22,y+40,12,muted);label(value+"%",365,y+17,26,fg);}
        if(design==0 || design==StripStyle)
        {
            var list=new List<double>();
            for(int i=0;i<50;i++)
                list.Add(value+Math.Sin(i*.21)*15+Math.Cos(i*.45)*10+Math.Sin(i*.84)*5);
            list[49]=value;
            double w=design==0?245:168,h=design==0?96:44, x=design==0?172:165;
            var fill=new LinearGradientBrush(((SolidColorBrush)accent).Color,Colors.Transparent,90) {Opacity=.37};
            Add(c,new S.Path {Data=TraceGeometry(list,w,h,100,true),Fill=fill},x,82-h/2);
            Add(c,new S.Path {Data=TraceGeometry(list,w,h,100,false),Stroke=accent,StrokeThickness=2},x,82-h/2);
        }
        else
        {
            var dial=new PercentDial(design-1,accent,fg,light,theme>=3,theme==4);
            dial.Set(value);
            Add(c,dial,264,18);
        }
        return c;
    }

    Action<int> centerPage;
    ComboBox centerLook;
    Button centerApply,centerCancel;
    CheckBox centerStartup;
    Border centerSample;
    StackPanel testAppearancePage,testCardsPage;
    const string OledOption="OLED black and pixel shift for Onyx and Afterglow";
    static void DockChild(DockPanel container,UIElement element,Dock edge)
    {
        DockPanel.SetDock(element,edge);
        container.Children.Add(element);
    }
    static Slider CenterSlider(StackPanel panel,string title,double from,double to,bool percent=false)
    {
        var line=new Grid {Margin=new Thickness(0,5,0,5),MinHeight=32};
        var label=CenterText(title,14,"#DBE3EF");
        label.Width=177;
        label.HorizontalAlignment=HorizontalAlignment.Left;
        var slider=new Slider {Minimum=from,Maximum=to,TickFrequency=percent?1:.05,SmallChange=percent?1:.05,
            LargeChange=percent?10:.1,IsMoveToPointEnabled=true,IsSnapToTickEnabled=percent,Cursor=Cursors.Hand,
            Margin=new Thickness(182,0,54,0),VerticalAlignment=VerticalAlignment.Center};
        slider.SetResourceReference(FrameworkElement.StyleProperty,"AppearanceSlider");
        var val=CenterText("",13,"#91BCFF",true);
        val.HorizontalAlignment=HorizontalAlignment.Right;
        Action show=()=>val.Text=Math.Round(slider.Value*(percent?1:100))+"%";
        slider.ValueChanged+=(s,e)=>show();
        show();
        AutomationProperties.SetName(slider,title);
        line.Children.Add(label);line.Children.Add(slider);line.Children.Add(val);
        panel.Children.Add(line);
        return slider;
    }
    void OpenCenter(int first)
    {
        if(quick!=null) quick.Close();
        if(settingsWindow!=null) {centerPage(first);settingsWindow.Activate();return;}
        var display=PointerScreen();
        var shell=new DockPanel {Background=B("#0C0D10"),LastChildFill=true};
        var window=Panel(Math.Min(display.width-20,846),Math.Min(display.height-24,728),shell);
        window.Title="Control center · Nyx Pulse";
        window.WindowStartupLocation=WindowStartupLocation.CenterScreen;
        window.FontFamily=OnyxFont;
        window.FontSize=14;
        window.Foreground=B("#F5F7F9");
        window.UseLayoutRounding=true;
        shell.Resources=(ResourceDictionary)System.Windows.Markup.XamlReader.Parse(CenterSkin);
        var frame=(Border)window.Content;
        frame.Background=B("#0C0D10");
        frame.BorderBrush=B("#343740");
        frame.CornerRadius=new CornerRadius(14);
        shell.Background=null;
        int originalProfile=profile;
        var pending=new List<Action>();
        var side=new DockPanel {Width=window.Width<730?142:184,Margin=new Thickness(13,23,13,18)};
        DockChild(shell,new Border {Child=side,BorderThickness=new Thickness(0,0,1,0),BorderBrush=B("#26282D"),
            Background=B("#121317"),CornerRadius=new CornerRadius(14,0,0,14)},Dock.Left);
        var brand=new StackPanel {Margin=new Thickness(11,0,0,23)};
        brand.Children.Add(CenterText("Nyx Pulse",21,"#F8FAFE",true));
        brand.Children.Add(CenterText("Control center",13,"#A8B3C3"));
        DockChild(side,brand,Dock.Top);
        brand.MouseLeftButtonDown+=(s,e)=>window.DragMove();
        var identity=new StackPanel {Margin=new Thickness(10,8,0,0)};
        identity.Children.Add(CenterText(modes[profile],14,"#C3D8FF",true));
        identity.Children.Add(CenterText(VersionLabel,11,"#A8B3C3"));
        DockChild(side,identity,Dock.Bottom);
        var navigation=new StackPanel();
        side.Children.Add(new ScrollViewer {Content=navigation,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        var pages=new[]{"Cards","Appearance","Alerts","Privacy","Startup","Integrations"};
        var icons=new[]{"\uECA5","\uE790","\uEA8F","\uE72E","\uE7E8","\uE71B"};
        var buttons=new Button[pages.Length];
        var sheets=new StackPanel[pages.Length];
        var main=new DockPanel {Margin=new Thickness(24,18,20,15)};
        shell.Children.Add(main);
        var header=new Grid {Margin=new Thickness(0,0,0,13)};
        var title=CenterText("",24,"#F6F7F9",true);
        title.MouseLeftButtonDown+=(s,e)=>window.DragMove();
        header.Children.Add(title);
        var close=CenterButton("×",window.Close);
        close.Padding=new Thickness(9,2,9,4);
        close.FontSize=17;
        close.HorizontalAlignment=HorizontalAlignment.Right;
        AutomationProperties.SetName(close,"Close without saving");
        header.Children.Add(close);
        DockChild(main,header,Dock.Top);
        var footer=new DockPanel { Margin=new Thickness(0,13,0,0),LastChildFill=false };
        DockChild(main,footer,Dock.Bottom);
        // Keep the material sample in view while the user scrolls to widget overrides.
        var sampleArea=new StackPanel {Margin=new Thickness(0,0,12,8),Visibility=Visibility.Collapsed};
        DockChild(main,sampleArea,Dock.Top);
        // A horizontal ScrollViewer measures all children at infinite width. Constrain
        // the form so instructional text wraps and both checkbox columns stay visible.
        var viewer=new ScrollViewer {HorizontalScrollBarVisibility=window.Width<688?
            ScrollBarVisibility.Auto:ScrollBarVisibility.Disabled,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        main.Children.Add(viewer);
        int active=-1;
        var offsets=new double[pages.Length];
        centerPage=pageIndex=>
        {
            if(active==pageIndex) return;
            if(active>=0) offsets[active]=viewer.VerticalOffset;
            active=pageIndex;
            title.Text=pages[pageIndex];
            sampleArea.Visibility=pageIndex==1?Visibility.Visible:Visibility.Collapsed;
            viewer.Content=sheets[pageIndex];
            viewer.ScrollToVerticalOffset(offsets[pageIndex]);
            for(int n=0;n<buttons.Length;n++)
            {
                bool chosen=n==pageIndex;
                buttons[n].Background=B(chosen?"#203554":"#121317");
                buttons[n].BorderBrush=B(chosen?"#304B73":"#121317");
                buttons[n].Foreground=B(chosen?"#B3D1FF":"#B9C1CD");
            }
        };
        for(int i=0;i<pages.Length;i++)
        {
            int n=i;
            var tab=CenterButton(pages[i],()=>centerPage(n));
            tab.Padding=new Thickness(12,10,8,10);
            tab.Margin=new Thickness(0,2,0,2);
            tab.HorizontalContentAlignment=HorizontalAlignment.Left;
            tab.ToolTip=pages[n]+"   Ctrl+"+(n+1);
            var label=new StackPanel {Orientation=Orientation.Horizontal};
            label.Children.Add(new TextBlock {Text=icons[i],FontFamily=new FontFamily("Segoe MDL2 Assets"),Width=28,
                FontSize=15,VerticalAlignment=VerticalAlignment.Center});
            label.Children.Add(new TextBlock {Text=pages[i]});
            tab.Content=label;
            navigation.Children.Add(tab);
            buttons[i]=tab;
            sheets[i]=new StackPanel {MinWidth=440,MaxWidth=window.Width<688?440:double.PositiveInfinity,
                Margin=new Thickness(0,0,12,10)};
        }
        var cards=sheets[0];
        var show=CenterToggle(cards,"Show desktop widgets",desktop);
        var single=CenterToggle(cards,"Combine tray indicators in one icon",unified);
        var flags=new Dictionary<int,CheckBox>();
        var trayBoxes=new CheckBox[6];
        var ids=cardOrder.Concat(DefaultOrder).Distinct().Where(CardAvailable).ToArray();
        var initialMeters=new Dictionary<int,int>(meterStyles);
        var initialPins=new HashSet<string>(pinned);
        int initialTray=tray;
        int initialTheme=boardTheme,initialGlass=glassTransparency;
        int initialMode=boardMode,initialGap=cardGap,initialCorners=cornerStyle,initialFace=faceStyle,initialTint=tintIndex;
        var initialSkins=(int[])cardThemes.Clone();
        var materialBaseline=(int[])initialSkins.Clone();
        var initialGlassCards=(int[])cardTransparency.Clone();
        var draftGlassCards=(int[])initialGlassCards.Clone();
        bool groupReset=false;
        var initialTiles=(int[])tileSizes.Clone();
        int[] draftSkins=(int[])initialSkins.Clone(),draftTiles=(int[])initialTiles.Clone();
        bool initialDesktop=desktop;
        var heading=new Grid {Margin=new Thickness(0,6,0,5)};
        foreach(bool desktopColumn in new[]{true,false})
        {
            var cell=CenterText(desktopColumn?"Desktop":"Tray",12,"#A3AFC0",true);
            cell.HorizontalAlignment=HorizontalAlignment.Right;
            cell.TextAlignment=TextAlignment.Center;
            cell.Width=desktopColumn?62:46;
            cell.Margin=new Thickness(0,0,desktopColumn?63:4,0);
            heading.Children.Add(cell);
        }
        cards.Children.Add(heading);
        foreach(int id in ids)
        {
            var row=new Grid {Height=39};
            var nameLabel=CenterText(CardTitle(id),14,"#E7EBF0",true);
            nameLabel.Margin=new Thickness(12,0,0,0);
            if(MonitorCard(id) && monitors[MonitorIndex(id)].remote>=0)
            {
                nameLabel.Width=126;
                nameLabel.HorizontalAlignment=HorizontalAlignment.Left;
                nameLabel.TextWrapping=TextWrapping.NoWrap;
                nameLabel.TextTrimming=TextTrimming.CharacterEllipsis;
                nameLabel.ToolTip=nameLabel.Text;
            }
            row.Children.Add(nameLabel);
            string detail=id==QualityId?"Ping 1.1.1.1 every 5s":id==ClockId?"Time and date":
                id>=8?monitors[MonitorIndex(id)].hint:SmallMeter(id)?designs[meterStyles[id]]:
                id==2?"Down and up":id==5?"Space and activity":id==6?"Temperature and power":"Top 5 processes";
            var desc=CenterText(detail,12,"#A5AFBE");
            desc.Margin=new Thickness(146,0,145,0);
            desc.TextWrapping=TextWrapping.NoWrap;
            desc.TextTrimming=TextTrimming.CharacterEllipsis;
            row.Children.Add(desc);
            flags[id]=new CheckBox {IsChecked=CardEnabled(id),Margin=new Thickness(0,0,81,0),
                HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Center};
            AutomationProperties.SetName(flags[id],CardTitle(id)+" desktop");
            row.Children.Add(flags[id]);
            if(id<6)
            {
                trayBoxes[id]=new CheckBox {IsChecked=(tray&(1<<id))!=0,Margin=new Thickness(0,0,14,0),
                    HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Center};
                AutomationProperties.SetName(trayBoxes[id],CardTitle(id)+" tray");
                row.Children.Add(trayBoxes[id]);
            }
            cards.Children.Add(new Border {Background=B("#17191E"),CornerRadius=new CornerRadius(7),
                Margin=new Thickness(0,1,0,2),Child=row});
        }
        var connections=CenterButton("Set up integrations",()=>centerPage(5));
        connections.HorizontalAlignment=HorizontalAlignment.Left;
        connections.Margin=new Thickness(0,10,0,0);
        cards.Children.Add(connections);
        CenterNote(cards,"Connect remote devices, AI workloads, plan usage, weather or public IP separately.");
        CenterGroup(cards,"Arrangement");
        var detached=CenterToggle(cards,"Move widgets independently",free);
        var fix=CenterToggle(cards,"Lock positions and sizes",locked);
        var align=CenterToggle(cards,"Snap to widgets and screen edges",magnet);
        var small=CenterToggle(cards,"Compact grouped layout",compact);
        var pass=CenterToggle(cards,"Click through widgets",through);
        CenterNote(cards,"Shift + drag to reorder grouped cards. Ctrl + wheel resizes detached cards. Click-through blocks hover recovery. Reopen settings from the tray.");
        var reset=CenterToggle(cards,"Reset positions, order and scale when saving",false);
        CenterGroup(cards,"Data sources");
        var netItems=new[]{"Auto",adapter}.Concat(adapters).Distinct().ToArray();
        var net=CenterChoice(cards,"Network adapter",netItems,Array.IndexOf(netItems,adapter));
        var units=CenterToggle(cards,"Network in bits per second",bits);
        var sort=CenterChoice(cards,"Rank processes by",new[]{"CPU","Memory","GPU engine","Process I/O"},rank);
        CenterNote(cards,"Process I/O includes non-disk transfers.");
        CenterGroup(cards,"Preferred drives");
        var pins=new Dictionary<string,CheckBox>();
        foreach(string disk in pinned.Concat(disks.Select(d=>d.id)).Distinct().OrderBy(x=>x))
            pins[disk]=CenterToggle(cards,"Pin "+disk,pinned.Contains(disk));
        CenterNote(cards,"Pinned drives appear first. The tray’s Preferred drives menu also manages this list.");

        var looks=sheets[1];
        if(test) {testAppearancePage=looks;testCardsPage=cards;}
        var preview=new Border {Padding=new Thickness(8),CornerRadius=new CornerRadius(11),
            Background=B("#14161B"),BorderBrush=B("#292C34"),BorderThickness=new Thickness(1)};
        centerSample=preview;
        sampleArea.Children.Add(preview);
        var caption=CenterText("",12.5,"#ADB6C4");
        caption.Margin=new Thickness(0,6,0,2);
        sampleArea.Children.Add(caption);
        var look=CenterChoice(looks,"Board theme",ThemeNames,boardTheme);
        centerLook=look;
        var themeActions=new Grid { Margin=new Thickness(0,2,0,4) };
        var keepThemes=new CheckBox {Content="Keep individual themes",HorizontalAlignment=HorizontalAlignment.Left,
            VerticalAlignment=VerticalAlignment.Center};
        AutomationProperties.SetName(keepThemes,"Keep individual themes");
        Action matchBoard=null;
        var match=CenterButton("Match all themes",()=>matchBoard());
        match.HorizontalAlignment=HorizontalAlignment.Right;
        match.Margin=new Thickness(0);
        themeActions.Children.Add(keepThemes);
        themeActions.Children.Add(match);
        looks.Children.Add(themeActions);
        CenterNote(looks,"Choose Keep before switching to preserve custom themes. Other widget settings stay independent.");
        var blackDraft=CenterToggle(looks,OledOption,oled);
        var boardGlass=CenterSlider(looks,"Glass transparency",0,100,true);
        boardGlass.Value=initialGlass;
        var glassNote=CenterNote(looks,"Higher values show more of the desktop. Lower this setting on bright backgrounds.");
        var tint=CenterChoice(looks,"Accent",new[]{"Theme default","Blue","Violet","Green","Amber","Rose","Ice"},tintIndex);
        var layout=CenterChoice(looks,"Layout",new[]{"Classic","Bento","Dock","Focus"},boardMode);
        var gaps=CenterChoice(looks,"Spacing",Enumerable.Range(8,17).Select(n=>n+" px").ToArray(),cardGap-8);
        var corners=CenterChoice(looks,"Corners",new[]{"Theme default","Soft","Square"},cornerStyle);
        var face=CenterChoice(looks,"Typeface",new[]{"System","Rounded","Mono"},faceStyle);
        var layoutNote=CenterNote(looks,"");
        string[] hints={"Pair matching meters in a vertical stack.","Arrange tiles in a grid. Set each tile’s size below.",
            "Place widgets in a horizontal strip that wraps to fit your screen.",
            "Show CPU, memory, GPU and VRAM on one card using the CPU material. Other selections are kept."};
        CenterGroup(looks,"Meter designs");
        var expansionNote=CenterNote(looks,"Alt + click a grouped meter to expand its history. Repeat to collapse.");
        var choices=new Dictionary<int,ComboBox>();
        int current=0, previewCard=-1;
        Func<int,int> draftTheme=id=>id>=0 && draftSkins[id]>=0?draftSkins[id]:look.SelectedIndex;
        var glassPreviewTimer=new System.Windows.Threading.DispatcherTimer {
            Interval=TimeSpan.FromMilliseconds(50)
        };
        Action refresh=()=>
        {
            glassPreviewTimer.Stop();
            if(!choices.ContainsKey(current) || look.SelectedIndex<0 || tint.SelectedIndex<0 ||
                choices[current].SelectedIndex<0) return;
            int skin=draftTheme(previewCard);
            int glass=ResolveGlass((int)boardGlass.Value,previewCard<0?-1:draftGlassCards[previewCard]);
            var surface=StyledPreview(skin,tint.SelectedIndex,current,choices[current].SelectedIndex,blackDraft.IsChecked==true,
                face.SelectedIndex,corners.SelectedIndex,glass);
            preview.Child=new Viewbox {Height=Math.Max(66,Math.Min(148,window.Height*.21)),Child=surface};
            caption.Text=(previewCard<0?"Board":CardTitle(previewCard))+"   ·   "+ThemeNames[skin]+"   ·   "+
                (skin==GlassTheme && !SystemParameters.HighContrast?glass+"% transparent   ·   ":"")+MeterName(current)+" sample";
        };
        // Limit thumb dragging to 20 sample renders/sec. A synchronous change
        // of selection or cancellation invalidates any pending update.
        glassPreviewTimer.Tick+=(s,e)=>refresh();
        Action previewGlass=()=>
        {
            if(!glassPreviewTimer.IsEnabled) glassPreviewTimer.Start();
        };
        foreach(int id in meterIds)
        {
            int key=id;
            var combo=CenterChoice(looks,MeterName(id),designs,meterStyles[id]);
            choices[key]=combo;
            combo.GotKeyboardFocus+=(s,e)=>{if(previewCard!=key){previewCard=current=key;refresh();}};
            combo.SelectionChanged+=(s,e)=>{previewCard=current=key;refresh();};
        }
        CenterGroup(looks,"Individual widgets");
        var selected=CenterChoice(looks,"Widget",ids.Select(CardTitle).ToArray(),Array.IndexOf(ids,0));
        var material=CenterChoice(looks,"Material",new[]{"Follow board"}.Concat(ThemeNames).ToArray(),0);
        var inheritGlass=CenterToggle(looks,"Follow board transparency",true);
        var widgetGlass=CenterSlider(looks,"Widget transparency",0,100,true);
        var inheritNote=CenterNote(looks,"Turn off Follow board transparency to set a separate percentage for this widget.");
        var tile=CenterChoice(looks,"Bento tile size",new[]{"Normal","Large","Small"},0);
        var alpha=(double[])opacity.Clone();
        var sizes=(double[])scale.Clone();
        var opacityBar=CenterSlider(looks,"Whole widget opacity",.45,1);
        var scaleBar=CenterSlider(looks,"Detached size",.65,1.6);
        var initialAlpha=(double[])alpha.Clone();
        var initialSizes=(double[])sizes.Clone();
        Action showOptions=()=>
        {
            bool grouped=detached.IsChecked!=true;
            int mode=layout.SelectedIndex;
            ShowCenterRow(small,grouped);
            ShowCenterRow(layout,grouped);
            ShowCenterRow(gaps,grouped && mode!=3);
            ShowCenterRow(tile,grouped && mode==1);
            ShowCenterRow(scaleBar,!grouped);
            ShowCenterRow(expansionNote,grouped && pass.IsChecked!=true);
            layoutNote.Text=!grouped?"Turn off “Move widgets independently” in Cards to use grouped layouts.":
                mode<0?"":hints[mode];

            bool clear=!SystemParameters.HighContrast;
            bool showBoard=clear && look.SelectedIndex==GlassTheme;
            bool showWidget=clear && selected.SelectedIndex>=0 && draftTheme(ids[selected.SelectedIndex])==GlassTheme;
            bool follow=inheritGlass.IsChecked==true;
            ShowCenterRow(blackDraft,SupportsOled(look.SelectedIndex));
            ShowCenterRow(boardGlass,showBoard);
            ShowCenterRow(glassNote,showBoard);
            ShowCenterRow(inheritGlass,showWidget);
            ShowCenterRow(inheritNote,showWidget && follow);
            ShowCenterRow(widgetGlass,showWidget && !follow);
        };
        detached.Checked+=(s,e)=>showOptions();
        detached.Unchecked+=(s,e)=>showOptions();
        pass.Checked+=(s,e)=>showOptions();
        pass.Unchecked+=(s,e)=>showOptions();
        layout.SelectionChanged+=(s,e)=>showOptions();
        bool loadingSliders=false;
        Action loadWidget=()=>{
            if(selected.SelectedIndex<0) return;
            int id=ids[selected.SelectedIndex];
            loadingSliders=true;
            try {
                material.SelectedIndex=draftSkins[id]+1;
                inheritGlass.IsChecked=draftGlassCards[id]<0;
                widgetGlass.IsEnabled=draftGlassCards[id]>=0;
                widgetGlass.Value=widgetGlass.IsEnabled?draftGlassCards[id]:boardGlass.Value;
                tile.SelectedIndex=draftTiles[id];
                opacityBar.Value=alpha[id]; scaleBar.Value=sizes[id];
            }
            finally {loadingSliders=false;}
            showOptions();
        };
        Action select=()=>{
            if(selected.SelectedIndex<0) return;
            int id=ids[selected.SelectedIndex];
            loadWidget();
            previewCard=id;
            current=SmallMeter(id)?id:0;
            refresh();
        };
        select();
        selected.SelectionChanged+=(s,e)=>{if(selected.SelectedIndex>=0) select();};
        material.SelectionChanged+=(s,e)=>
        {
            if(loadingSliders || selected.SelectedIndex<0 || material.SelectedIndex<0) return;
            int id=ids[selected.SelectedIndex];
            materialBaseline[id]=cardThemes[id];
            draftSkins[id]=material.SelectedIndex-1;
            select();
        };
        boardGlass.ValueChanged+=(s,e)=>
        {
            if(inheritGlass.IsChecked==true) widgetGlass.Value=boardGlass.Value;
            previewCard=-1;
            previewGlass();
        };
        RoutedEventHandler setInheritance=(s,e)=>
        {
            if(loadingSliders || selected.SelectedIndex<0) return;
            int id=ids[selected.SelectedIndex];
            draftGlassCards[id]=inheritGlass.IsChecked==true?-1:(int)widgetGlass.Value;
            select();
        };
        inheritGlass.Checked+=setInheritance;
        inheritGlass.Unchecked+=setInheritance;
        widgetGlass.ValueChanged+=(s,e)=>
        {
            if(loadingSliders || selected.SelectedIndex<0 || inheritGlass.IsChecked==true) return;
            previewCard=ids[selected.SelectedIndex];
            current=SmallMeter(previewCard)?previewCard:0;
            draftGlassCards[previewCard]=(int)widgetGlass.Value;
            previewGlass();
        };
        tile.SelectionChanged+=(s,e)=>
        {
            if(!loadingSliders && selected.SelectedIndex>=0 && tile.SelectedIndex>=0)
                draftTiles[ids[selected.SelectedIndex]]=tile.SelectedIndex;
        };
        opacityBar.ValueChanged+=(s,e)=>{if(!loadingSliders)alpha[ids[selected.SelectedIndex]]=opacityBar.Value;};
        scaleBar.ValueChanged+=(s,e)=>{if(!loadingSliders)sizes[ids[selected.SelectedIndex]]=scaleBar.Value;};
        CenterGroup(looks,"Display behavior");
        var animate=CenterToggle(looks,"Smooth chart updates",motion);
        var dim=CenterToggle(looks,"Dim idle cards until hover or an alert",autoDim);
        var heat=CenterToggle(looks,"Highlight high usage at card edges",heatEdges);
        matchBoard=()=>
        {
            // Clear the draft now, not in Save. A later per-widget choice wins.
            Array.Copy(cardThemes,materialBaseline,SlotCount);
            ResetMaterials(draftSkins);
            groupReset=true;
            loadWidget();
            previewCard=-1;
            refresh();
        };
        look.SelectionChanged+=(s,e)=>
        {
            if(look.SelectedIndex<0) return;
            if(keepThemes.IsChecked!=true) matchBoard();
            else {showOptions();previewCard=-1;refresh();}
        };
        tint.SelectionChanged+=(s,e)=>refresh();
        corners.SelectionChanged+=(s,e)=>refresh();
        face.SelectionChanged+=(s,e)=>refresh();
        blackDraft.Click+=(s,e)=>{previewCard=-1;refresh();};
        previewCard=-1;
        refresh();
        var diskWarnings=CenterToggle(sheets[2],"Disk health and 60 °C alerts, including when hidden",diskAlerts);
        AddAlertControls(sheets[2],pending);
        var hist=CenterToggle(sheets[3],"Remember one-minute averages for 24 hours",remember);
        var traffic=CenterToggle(sheets[3],"Remember daily and monthly transfer totals",rememberTraffic);
        CenterNote(sheets[3],"Disabling a history option removes its saved data when you save.");
        AddPrivacyControls(sheets[3],pending);
        bool runs=false,available=true;
        if(!test)
            try
            {
                using(var key=Registry.CurrentUser.OpenSubKey(RunKey))
                    runs=key!=null && StartupMatches(key.GetValue(AppId) as string,Exe);
            }
            catch(Exception) { available=false; }
        var run=CenterToggle(sheets[4],"Start at Windows sign-in",runs);
        centerStartup=run;
        run.IsEnabled=available;
        CenterNote(sheets[4],available?"Launch this edition after you sign in to Windows.":"Windows startup settings are unavailable.");
        CenterGroup(sheets[4],"Performance");
        var game=CenterToggle(sheets[4],"Reduce load in fullscreen games",autoGame);
        var saving=CenterToggle(sheets[4],"Power saver",powerSaver);
        CenterNote(sheets[4],"Power saver samples GPU, disk activity, thermal sensors and top processes less often.");
        var commitIntegrations=BuildIntegrationPage(window,sheets[5]);

        Action apply=()=>
        {
            if(originalProfile!=profile)
            {
                MessageBox.Show(window,"The profile changed. Reopen the control center to edit the current profile.");
                return;
            }
            if(look.SelectedIndex<0 || tint.SelectedIndex<0 || sort.SelectedIndex<0 || net.SelectedIndex<0 ||
               layout.SelectedIndex<0 || gaps.SelectedIndex<0 || corners.SelectedIndex<0 || face.SelectedIndex<0 ||
               choices.Values.Any(c=>c.SelectedIndex<0)) return;
            if(!commitIntegrations()) return;
            if(!test && available && run.IsChecked!=runs)
            {
                try
                {
                    using(var key=Registry.CurrentUser.CreateSubKey(RunKey))
                    {
                        if(run.IsChecked==true) key.SetValue(AppId,"\""+Exe+"\"");
                        else if(StartupMatches(key.GetValue(AppId) as string,Exe)) key.DeleteValue(AppId,false);
                    }
                }
                catch(Exception)
                {
                    MessageBox.Show(window,"Windows prevented the startup change. Pulse will keep that option unchanged and save the other settings.");
                }
            }
            mask=monitorMask=0;
            for(int i=0;i<6;i++)
            {
                if(flags[i].IsChecked==true) mask|=1<<i;
                bool chosen=trayBoxes[i].IsChecked==true;
                if(chosen!=((initialTray&(1<<i))!=0))
                {
                    if(chosen) tray|=1<<i;
                    else tray&=~(1<<i);
                }
            }
            if(flags[ClockId].IsChecked==true) mask|=ClockMask;
            if(flags[QualityId].IsChecked==true) mask|=QualityMask;
            top=flags[7].IsChecked==true;
            foreach(int id in ids)
                if(MonitorCard(id) && flags[id].IsChecked==true) monitorMask|=1<<MonitorIndex(id);
            ApplyRemoteVisibility();
            bool any=mask!=0 || top || monitorMask!=0;
            desktop=(show.IsChecked==initialDesktop?desktop:show.IsChecked==true) && any;
            if(!any) mask=63;
            free=detached.IsChecked==true;
            autoGame=game.IsChecked==true;
            bits=units.IsChecked==true;
            unified=single.IsChecked==true || !desktop && tray==0;
            if(look.SelectedIndex!=initialTheme) boardTheme=look.SelectedIndex;
            if((int)boardGlass.Value!=initialGlass) glassTransparency=(int)boardGlass.Value;
            if(layout.SelectedIndex!=initialMode) boardMode=layout.SelectedIndex;
            if(gaps.SelectedIndex+8!=initialGap) cardGap=gaps.SelectedIndex+8;
            if(corners.SelectedIndex!=initialCorners) cornerStyle=corners.SelectedIndex;
            if(face.SelectedIndex!=initialFace) faceStyle=face.SelectedIndex;
            adapter=(string)net.SelectedItem;
            locked=fix.IsChecked==true;
            through=pass.IsChecked==true;
            motion=animate.IsChecked==true;
            magnet=align.IsChecked==true;
            oled=blackDraft.IsChecked==true;
            autoDim=dim.IsChecked==true;
            heatEdges=heat.IsChecked==true;
            powerSaver=saving.IsChecked==true;
            compact=small.IsChecked==true;
            ChooseDiskAlerts(diskWarnings.IsChecked==true);
            sensorTile=flags[6].IsChecked==true;
            rank=sort.SelectedIndex;
            topCPU="";
            if(tint.SelectedIndex!=initialTint) tintIndex=tint.SelectedIndex;
            // Keep changes made on detached cards and in tray menus while the editor was open.
            foreach(int i in ids)
            {
                if(alpha[i]!=initialAlpha[i]) opacity[i]=alpha[i];
                if(sizes[i]!=initialSizes[i]) scale[i]=sizes[i];
                if((groupReset || draftSkins[i]!=initialSkins[i]) && cardThemes[i]==materialBaseline[i])
                    cardThemes[i]=draftSkins[i];
                if(draftGlassCards[i]!=initialGlassCards[i]) cardTransparency[i]=draftGlassCards[i];
                if(draftTiles[i]!=initialTiles[i]) tileSizes[i]=draftTiles[i];
            }
            ResetForgottenCards();
            foreach(int i in meterIds)
                if(choices[i].SelectedIndex!=initialMeters[i]) meterStyles[i]=choices[i].SelectedIndex;
            MarkMeterChoices();
            if(reset.IsChecked==true)
            {
                cardOrder=DefaultOrder;
                positions=new Anchor[SlotCount];
                missingTiles=new Anchor[SlotCount];
                scale=Enumerable.Repeat(1d,SlotCount).ToArray();
            }
            var preferred=pinned.ToList();
            foreach(var item in pins)
            {
                bool chosen=item.Value.IsChecked==true;
                if(chosen==initialPins.Contains(item.Key)) continue;
                if(chosen && !preferred.Contains(item.Key)) preferred.Add(item.Key);
                if(!chosen) preferred.Remove(item.Key);
            }
            if(!preferred.SequenceEqual(pinned)) {pinned=preferred.ToArray();page=0;SortDisks();}
            if(rememberTraffic!=(traffic.IsChecked==true)) SetTrafficSaving(traffic.IsChecked==true);
            if(remember && hist.IsChecked!=true)
            {
                remember=false;
                try
                {
                    lock(historyLock)
                        foreach(string suffix in new[]{"",".bak",".new"}) File.Delete(HistoryFile+suffix);
                }
                catch(Exception) { MessageBox.Show(window,"Could not remove all history files."); }
            }
            remember=hist.IsChecked==true;
            foreach(var commit in pending) commit();
            window.Close();
            Apply();
        };
        centerApply=CenterButton("Save changes",apply,true);
        centerApply.ToolTip="Save changes   Ctrl+S";
        centerCancel=CenterButton("Cancel",window.Close);
        centerCancel.ToolTip="Discard changes   Esc";
        DockChild(footer,centerApply,Dock.Right);
        DockChild(footer,centerCancel,Dock.Right);
        DockChild(footer,CenterButton("Import",()=>
        {
            if(!test && MessageBox.Show(window,"Import a saved layout? This will discard unsaved changes here.",
                "Import layout",MessageBoxButton.OKCancel,MessageBoxImage.Question)!=MessageBoxResult.OK) return;
            window.Close();
            if(!test) Export(true);
        }),Dock.Left);
        var export=CenterButton("Export",()=>{if(!test) Export(false);});
        export.ToolTip="Export the currently saved layout";
        DockChild(footer,export,Dock.Left);
        window.PreviewKeyDown+=(s,e)=>
        {
            if(Keyboard.Modifiers!=ModifierKeys.Control) return;
            if(e.Key==Key.S) {e.Handled=true;apply();}
            else if(e.Key>=Key.D1 && e.Key<=Key.D6)
            {
                e.Handled=true;
                int n=(int)e.Key-(int)Key.D1;
                centerPage(n);
                buttons[n].Focus();
            }
        };
        System.ComponentModel.PropertyChangedEventHandler contrastChanged=(s,e)=>
        {
            if(e.PropertyName!="HighContrast") return;
            window.Dispatcher.BeginInvoke(new Action(()=>
            {
                if(settingsWindow!=window) return;
                if(SystemParameters.HighContrast && (boardGlass.IsKeyboardFocusWithin ||
                    inheritGlass.IsKeyboardFocusWithin || widgetGlass.IsKeyboardFocusWithin))
                    (boardGlass.IsKeyboardFocusWithin?look:material).Focus();
                showOptions();
                refresh();
            }));
        };
        window.Closed+=(s,e)=>
        {
            SystemParameters.StaticPropertyChanged-=contrastChanged;
            glassPreviewTimer.Stop();
            settingsWindow=gallery=null;
            centerPage=null;
            centerLook=null;
            centerApply=centerCancel=null;
            centerSample=null;
            testAppearancePage=testCardsPage=null;
            centerStartup=null;
            centerUsagePause=null;
            testIntegrationPage=null;
        };
        settingsWindow=gallery=window;
        centerPage(first);
        window.Show();
        SystemParameters.StaticPropertyChanged+=contrastChanged;
        window.Activate();
    }
    void CheckSurfaceDraft()
    {
        if(!test) return;
        var original=EncodeJson(CaptureProfile(false));
        OpenCenter(1);
        try
        {
            var controls=testAppearancePage.Children.OfType<Grid>().SelectMany(g=>g.Children.OfType<ComboBox>()).ToArray();
            Func<string,ComboBox> field=name=>controls.Single(c=>AutomationProperties.GetName(c)==name);
            var widget=field("Widget");
            var material=field("Material");
            var tile=field("Bento tile size");
            int cpu=widget.SelectedIndex;
            var detached=testCardsPage.Children.OfType<CheckBox>().Single(c=>AutomationProperties.GetName(c)=="Move widgets independently");
            var compactBox=testCardsPage.Children.OfType<CheckBox>().Single(c=>AutomationProperties.GetName(c)=="Compact grouped layout");
            var layout=field("Layout");
            var gaps=field("Spacing");
            var scaleBar=AppearanceField<Slider>("Detached size");
            var oledBox=AppearanceField<CheckBox>(OledOption);
            var board=AppearanceField<Slider>("Glass transparency");
            var inherit=AppearanceField<CheckBox>("Follow board transparency");
            var slider=AppearanceField<Slider>("Widget transparency");
            inherit.IsChecked=true;
            for(int i=0;i<ThemeNames.Length;i++)
            {
                centerLook.SelectedIndex=i;
                material.SelectedIndex=0;
                bool glass=i==4 && !SystemParameters.HighContrast;
                if(board.IsVisible!=glass || inherit.IsVisible!=glass || slider.IsVisible ||
                    oledBox.IsVisible!=(i==3 || i==7) || !AppearanceField<Slider>("Whole widget opacity").IsVisible)
                    throw new InvalidDataException("Theme controls for "+ThemeNames[i]);
                detached.IsChecked=false;
                for(int mode=0;mode<4;mode++)
                {
                    layout.SelectedIndex=mode;
                    if(!layout.IsVisible || gaps.IsVisible!=(mode!=3) || tile.IsVisible!=(mode==1) ||
                        scaleBar.IsVisible || compactBox.Visibility!=Visibility.Visible)
                        throw new InvalidDataException("Grouped controls for "+layout.SelectedItem);
                }
                layout.SelectedIndex=1;
                detached.IsChecked=true;
                if(layout.IsVisible || gaps.IsVisible || tile.IsVisible || !scaleBar.IsVisible ||
                    compactBox.Visibility!=Visibility.Collapsed)
                    throw new InvalidDataException("Detached controls");
            }
            detached.IsChecked=false;
            if(!tile.IsVisible || layout.SelectedIndex!=1) throw new InvalidDataException("Restoring Bento");
            Console.WriteLine("Theme and layout controls for all eight themes, detached and grouped passed");
            tile.SelectedIndex=2;
            int next=material.SelectedIndex==5?6:5;
            var before=centerSample.Child;
            material.SelectedIndex=next;
            if (before==centerSample.Child) throw new InvalidDataException("Material preview missing");
            widget.SelectedIndex=cpu==0?1:0;
            widget.SelectedIndex=cpu;
            if(material.SelectedIndex!=next || tile.SelectedIndex!=2)
                throw new InvalidDataException("Draft widget selection");
            foreach(int index in new[]{4,5,6,7})
            {
                centerLook.SelectedIndex=index;
                var card=CenterPreview(index,0,0,0,false);
                card.Measure(new Size(442,164));
                card.Arrange(new Rect(0,0,442,164));
                if(card.Children.Count<4) throw new InvalidDataException("Missing appearance preview");
            }
            centerCancel.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if(settingsWindow!=null || original!=EncodeJson(CaptureProfile(false)))
                throw new InvalidDataException("Appearance draft changed active layout");
            Console.WriteLine("Material preview, independent tile drafts and cancel passed");
        }
        finally { if(settingsWindow!=null) settingsWindow.Close(); }
        CheckMaterialDraft();
    }
    T AppearanceField<T>(string label) where T:FrameworkElement
    {
        return testAppearancePage.Children.OfType<T>().Concat(testAppearancePage.Children.OfType<Grid>()
            .SelectMany(g=>g.Children.OfType<T>())).Single(c=>AutomationProperties.GetName(c)==label);
    }
    void CheckMaterialDraft()
    {
        var prior=CaptureProfile(false);
        var prefs=CapturePreferences();
        var designsBefore=new Dictionary<int,int>(meterStyles);
        try
        {
            SetGroupTheme(3);
            cardThemes[0]=5;
            cardThemes[1]=6;
            glassTransparency=24;
            cardTransparency[0]=-1;
            OpenCenter(1);
            var board=AppearanceField<Slider>("Glass transparency");
            var widget=AppearanceField<Slider>("Widget transparency");
            var inherit=AppearanceField<CheckBox>("Follow board transparency");
            var material=AppearanceField<ComboBox>("Material");
            var keep=AppearanceField<CheckBox>("Keep individual themes");
            var match=AppearanceField<Button>("Match all themes");
            var oledBox=AppearanceField<CheckBox>(OledOption);
            oledBox.IsChecked=!oled;
            bool clear=!SystemParameters.HighContrast;
            if(!oledBox.IsVisible || board.IsVisible || inherit.IsVisible || widget.IsVisible)
                throw new InvalidDataException("Onyx board with Carbon widget");
            keep.IsChecked=true;
            centerLook.SelectedIndex=4;
            if(material.SelectedIndex!=6 || inherit.IsVisible || oledBox.IsVisible || board.IsVisible!=clear)
                throw new InvalidDataException("Keep individual material");
            settingsWindow.UpdateLayout();
            var track=clear?board.Template.FindName("PART_Track",board) as Track:null;
            if(clear && (track==null || track.Thumb==null || track.ActualWidth<60 || !track.IsHitTestVisible))
                throw new InvalidDataException("Glass slider missing track");
            match.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if(material.SelectedIndex!=0 || inherit.IsVisible!=clear || widget.IsVisible)
                throw new InvalidDataException("Match current board");
            board.Value=82;
            if(widget.IsEnabled || widget.Value!=82 || (clear && track.Value!=82))
                throw new InvalidDataException("Inherited glass slider");
            inherit.IsChecked=false;
            widget.Value=43;
            board.Value=98;
            if(!widget.IsEnabled || widget.Value!=43 || widget.IsVisible!=clear) throw new InvalidDataException("Independent glass slider");
            material.SelectedIndex=5;
            centerLook.SelectedIndex=5;
            if(board.IsVisible || widget.IsVisible!=clear || inherit.IsVisible!=clear || oledBox.IsVisible)
                throw new InvalidDataException("Carbon board with Glass widget");
            var selected=AppearanceField<ComboBox>("Widget");
            int cpu=selected.SelectedIndex;
            selected.SelectedIndex=cpu==0?1:0;
            if(inherit.IsVisible || widget.IsVisible) throw new InvalidDataException("Stale widget controls");
            selected.SelectedIndex=cpu;
            if(widget.IsVisible!=clear || widget.Value!=43) throw new InvalidDataException("Lost widget transparency");
            inherit.IsChecked=true;
            if(widget.IsEnabled || widget.IsVisible || widget.Value!=98) throw new InvalidDataException("Follow glass restored");
            centerLook.SelectedIndex=7;
            if(!oledBox.IsVisible || oledBox.IsChecked==oled) throw new InvalidDataException("Lost OLED draft");
            centerCancel.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if(boardTheme!=3 || cardThemes[0]!=5 || cardThemes[1]!=6 || glassTransparency!=24 || cardTransparency[0]!=-1 || oled!=prefs.oled)
                throw new InvalidDataException("Cancelled material draft leaked");
            OpenCenter(1);
            centerLook.SelectedIndex=4;
            material=AppearanceField<ComboBox>("Material");
            if(material.SelectedIndex!=0) throw new InvalidDataException("Board did not reset CPU material");
            AppearanceField<Slider>("Glass transparency").Value=56;
            AppearanceField<CheckBox>("Follow board transparency").IsChecked=false;
            AppearanceField<Slider>("Widget transparency").Value=81;
            material.SelectedIndex=6; // Reapply the original CPU override after setting its Glass draft.
            if(AppearanceField<Slider>("Widget transparency").IsVisible)
                throw new InvalidDataException("Glass controls retained on Carbon");
            cardThemes[3]=7; // Another live edit while the form is open.
            centerApply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if(boardTheme!=4 || cardThemes[0]!=5 || cardThemes[1]!=-1 || cardThemes[3]!=7 ||
                glassTransparency!=56 || cardTransparency[0]!=81 || opacity[0]!=prefs.opacity[keys[0]] ||
                designsBefore.Any(x=>meterStyles[x.Key]!=x.Value))
                throw new InvalidDataException("Material merge changed choices");
            OpenCenter(1);
            SetGroupTheme(6); // Simulated tray reset while editing only transparency.
            AppearanceField<Slider>("Glass transparency").Value=21;
            centerApply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if(boardTheme!=6 || cardThemes.Any(t=>t!=-1) || glassTransparency!=21 || cardTransparency[0]!=81)
                throw new InvalidDataException("Tray changes overwritten by unrelated save");
            Console.WriteLine("Theme matching, saved overrides, glass sliders, cancellation and tray merges passed");
        }
        finally
        {
            if(settingsWindow!=null) settingsWindow.Close();
            RestorePreferences(prefs);
            RestoreProfile(prior,false);
            Apply();
        }
    }
}

