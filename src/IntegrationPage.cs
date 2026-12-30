using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

partial class Pulse
{
    StackPanel testIntegrationPage;

    // The page owns only a draft. Selecting a widget, opening this page and
    // typing connection details must never start a probe or grant consent.
    sealed class IntegrationRow
    {
        internal readonly StackPanel Body=new StackPanel();
        internal readonly Button Probe;
        internal readonly CheckBox Enabled;
        internal readonly TextBlock Result;
        internal int Revision;

        internal IntegrationRow(StackPanel page,string title,string note,bool? on)
        {
            var holder=new Border {Background=B("#16191F"),BorderBrush=B("#282D36"),
                BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(10),
                Margin=new Thickness(0,0,0,8),Padding=new Thickness(14,10,14,10),Child=Body};
            page.Children.Add(holder);
            var head=new DockPanel();
            Body.Children.Add(head);
            Probe=IntegrationButton("Test","Test "+title);
            Probe.ToolTip="Send a one-time request, even if the integration is off";
            DockChild(head,Probe,Dock.Right);
            if(on.HasValue)
            {
                Enabled=new CheckBox {IsChecked=on.Value,VerticalAlignment=VerticalAlignment.Center,
                    Margin=new Thickness(12,0,8,0),Width=79,Content=on.Value?"On":"Off"};
                AutomationProperties.SetName(Enabled,"Enable "+title);
                DockChild(head,Enabled,Dock.Right);
            }
            head.Children.Add(CenterText(title,15,"#F0F4FA",true));
            CenterNote(Body,note).Margin=new Thickness(0,5,0,1);
            Result=CenterText("",13,"#A6CCFF");
            Result.Margin=new Thickness(0,8,0,0);
            Result.Visibility=Visibility.Collapsed;
            AutomationProperties.SetName(Result,title+" test result");
            Body.Children.Add(Result);
        }
        internal void Status(string text)
        {
            Result.Text=text;
            Result.Visibility=string.IsNullOrEmpty(text)?Visibility.Collapsed:Visibility.Visible;
        }
        internal void Edited()
        {
            Revision++;
            Status("");
        }
    }
    static Button IntegrationButton(string label,string name)
    {
        var button=CenterButton(label,()=>{});
        button.Padding=new Thickness(12,5,12,5);
        button.Margin=new Thickness(0);
        button.FontSize=13;
        AutomationProperties.SetName(button,name);
        return button;
    }
    static TextBox IntegrationInput(StackPanel panel,string label,string value,int length)
    {
        var line=new DockPanel {Margin=new Thickness(0,4,0,4)};
        var title=CenterText(label,13,"#D2D9E3");
        title.Width=142;
        DockChild(line,title,Dock.Left);
        var box=new TextBox {Text=value??"",MaxLength=length,Height=32,
            VerticalContentAlignment=VerticalAlignment.Center,Padding=new Thickness(8,1,8,1),
            Background=B("#0E1015"),Foreground=B("#F2F6FC"),CaretBrush=Brushes.White,
            BorderBrush=B("#424957"),SelectionBrush=B("#3368AA"),IsUndoEnabled=false};
        AutomationProperties.SetName(box,label);
        line.Children.Add(box);
        panel.Children.Add(line);
        return box;
    }

    static bool SameIntegrationDraft(IntegrationDraft a,IntegrationDraft b)
    {
        return a.AiOn==b.AiOn && a.CodexOn==b.CodexOn &&
            a.ClaudeOn==b.ClaudeOn && (!a.ClaudeOn || a.ClaudeBuildId==b.ClaudeBuildId) && a.IpOn==b.IpOn && a.WeatherMode==b.WeatherMode &&
            (b.WeatherMode!=2 || a.City==b.City || a.City!=null && b.City!=null &&
                a.City.Title==b.City.Title && a.City.latitude==b.City.latitude && a.City.longitude==b.City.longitude) &&
            a.Devices.Length==b.Devices.Length && a.Devices.Select((device,i)=>device.Same(b.Devices[i])).All(same=>same);
    }

    // Keep the selected slot independent of the draft objects. Replacing a forgotten
    // device clears all its fields without moving the other devices to new card IDs.
    int remoteSelection;
    Action<int> selectRemote;

    IntegrationRow BuildRemoteEditor(StackPanel page,IntegrationDraft draft,Action edited,out Action<int> showProblem)
    {
        int selected=remoteSelection;
        var devices=draft.Devices;
        var row=new IntegrationRow(page,"Remote devices",
            "Choose a computer or NAS. Turning it off pauses checks and alerts while keeping the setup.",devices[selected].Enabled);
        var strip=new System.Windows.Controls.Primitives.UniformGrid {Rows=1,Columns=devices.Length,Margin=new Thickness(-3,9,-3,0)};
        row.Body.Children.Add(strip);
        var buttons=new Button[devices.Length];
        var names=new TextBlock[devices.Length];
        var states=new TextBlock[devices.Length];
        for(int i=0;i<devices.Length;i++)
        {
            string label="Device "+(i+1);
            var button=buttons[i]=IntegrationButton("",label);
            var lines=new StackPanel();
            names[i]=CenterText(label,13,"#F1F5FC",true);
            names[i].TextWrapping=TextWrapping.NoWrap;
            names[i].TextTrimming=TextTrimming.CharacterEllipsis;
            lines.Children.Add(names[i]);
            states[i]=CenterText("",12,"#B7C3D1");
            lines.Children.Add(states[i]);
            button.Content=lines;
            button.Margin=new Thickness(3,0,3,0);
            button.Padding=new Thickness(7,6,7,6);
            button.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            strip.Children.Add(button);
        }
        var line=new DockPanel {Margin=new Thickness(0,9,0,0)};
        row.Body.Children.Add(line);
        var setup=IntegrationButton("Set up","Configure device");
        DockChild(line,setup,Dock.Right);
        var summary=CenterText("",13,"#ABC7EF");
        summary.Margin=new Thickness(0,0,6,0);
        line.Children.Add(summary);
        var fields=new StackPanel {Visibility=Visibility.Collapsed,Margin=new Thickness(0,7,0,0)};
        row.Body.Children.Add(fields);
        CenterNote(fields,"Verify the host key in Windows OpenSSH first. Use a read-only account and your default SSH key. Never enter a password or key here.");
        var alias=IntegrationInput(fields,"Name (optional)","",16);
        var host=IntegrationInput(fields,"Host or IP address","",253);
        var account=IntegrationInput(fields,"Username","",64);
        var port=IntegrationInput(fields,"SSH port","",5);
        var platforms=new[]{"auto","linux","mac","windows"};
        var systems=new[]{"Automatic","Linux, NAS or Pi","macOS","Windows"};
        var platform=CenterChoice(fields,"Operating system",systems,0);
        var first=IntegrationInput(fields,"Volume path","",256);
        var second=IntegrationInput(fields,"Second path (optional)","",256);
        var paths=CenterNote(fields,"");
        var view=CenterChoice(fields,"Widget view",new[]{"Overview","Storage"},0);
        var description=CenterNote(fields,"");
        var cadence=CenterChoice(fields,"Refresh while visible",new[]{"15 seconds","30 seconds"},1);
        var alerts=CenterToggle(fields,"Alert after two failed checks",true);
        CenterNote(fields,"Switch on the device and save to start monitoring. Customize its theme in Appearance and visibility in Cards.");
        var forget=IntegrationButton("Forget device","Forget device");
        forget.HorizontalAlignment=HorizontalAlignment.Left;
        forget.ToolTip="Remove this device when you save changes";
        fields.Children.Add(forget);

        bool loading=false;
        Action refresh=()=>{
            for(int i=0;i<devices.Length;i++)
            {
                var d=devices[i];
                bool active=i==selected;
                bool empty=string.IsNullOrEmpty(d.Host);
                string label="Device "+(i+1);
                names[i].Text=string.IsNullOrEmpty(d.Alias)?label:d.Alias;
                states[i].Text=empty?(d.Enabled?"Setup required":"Empty"):d.Enabled?"On":"Paused";
                states[i].Foreground=B(!empty && d.Enabled?"#9CE1C0":"#B7C3D1");
                buttons[i].Background=B(active?"#203554":"#1D2025");
                buttons[i].BorderBrush=B(active?"#79A9ED":"#31353C");
                buttons[i].ToolTip=string.IsNullOrEmpty(d.Alias)?label:label+"   ·   "+d.Alias;
                AutomationProperties.SetItemStatus(buttons[i],(active?"Selected, ":"")+states[i].Text);
            }
            var device=devices[selected];
            string title="Device "+(selected+1);
            bool configured=!string.IsNullOrEmpty(device.Host);
            row.Enabled.Content=device.Enabled?"On":configured?"Paused":"Off";
            summary.Text=title+(configured?"   ·   "+(device.Storage?"Storage":"Overview")+"   ·   "+device.Seconds+" s":"   ·   Setup required");
            setup.Content=fields.Visibility==Visibility.Visible?"Hide setup":configured?"Edit":"Set up";
            paths.Text=device.Platform=="windows"?"Use / for the system drive or enter a drive letter (C: or D:).":
                device.Platform=="auto"?"Use / for the main volume. For Windows drive letters, select Windows above.":
                "Use exact mount points such as / or /volume1. Subfolders will show no capacity.";
            description.Text=device.Storage?"Volume usage and available temperature readings.":"CPU, memory and primary volume usage.";
        };
        Action<int> load=index=>{
            loading=true;
            remoteSelection=selected=index;
            var device=devices[index];
            fields.Visibility=Visibility.Collapsed;
            row.Enabled.IsChecked=device.Enabled;
            alias.Text=device.Alias;
            host.Text=device.Host;
            account.Text=device.User;
            port.Text=device.Port;
            first.Text=device.Volume1;
            second.Text=device.Volume2;
            platform.SelectedIndex=Array.IndexOf(platforms,device.Platform);
            view.SelectedIndex=device.Storage?1:0;
            cadence.SelectedIndex=device.Seconds==15?0:1;
            alerts.IsChecked=device.Alerts;
            loading=false;
            refresh();
        };
        Action change=()=>{
            if(loading) return;
            var device=devices[selected];
            device.Enabled=row.Enabled.IsChecked==true;
            device.Alias=alias.Text.Trim();
            device.Host=host.Text.Trim();
            device.User=account.Text.Trim();
            device.Port=port.Text.Trim();
            device.Volume1=first.Text.Trim();
            device.Volume2=second.Text.Trim();
            if(platform.SelectedIndex>=0) device.Platform=platforms[platform.SelectedIndex];
            device.Seconds=cadence.SelectedIndex==0?15:30;
            device.Alerts=alerts.IsChecked==true;
            device.Storage=view.SelectedIndex==1;
            refresh();
            edited();
        };
        load(selected);
        selectRemote=index=>{
            if(index==selected || index<0 || index>=devices.Length) return;
            load(index);
            edited();
        };
        for(int i=0;i<buttons.Length;i++)
        {
            int index=i;
            buttons[i].Click+=(s,e)=>selectRemote(index);
        }
        showProblem=index=>{
            selectRemote(index);
            fields.Visibility=Visibility.Visible;
            refresh();
        };
        row.Enabled.Checked+=(s,e)=>{
            if(!loading && string.IsNullOrWhiteSpace(host.Text)) fields.Visibility=Visibility.Visible;
            change();
        };
        row.Enabled.Unchecked+=(s,e)=>change();
        setup.Click+=(s,e)=>{
            fields.Visibility=fields.Visibility==Visibility.Visible?Visibility.Collapsed:Visibility.Visible;
            refresh();
            if(fields.Visibility==Visibility.Visible) host.Focus();
        };
        foreach(var box in new[]{alias,host,account,port,first,second}) box.TextChanged+=(s,e)=>change();
        foreach(var choice in new[]{platform,view,cadence}) choice.SelectionChanged+=(s,e)=>change();
        alerts.Checked+=(s,e)=>change();
        alerts.Unchecked+=(s,e)=>change();
        forget.Click+=(s,e)=>{
            devices[selected]=new RemoteDraft();
            load(selected);
            edited();
            setup.Focus();
        };
        return row;
    }

    Func<bool> BuildIntegrationPage(Window window,StackPanel page)
    {
        if(test) testIntegrationPage=page;
        IntegrationDraft initial=IntegrationSettings(), draft=initial.Copy();
        var intro=new DockPanel();
        page.Children.Add(intro);
        var widgets=IntegrationButton("Choose widgets","Choose widgets");
        widgets.Margin=new Thickness(12,0,0,0);
        widgets.Click+=(s,e)=>centerPage(0);
        DockChild(intro,widgets,Dock.Right);
        intro.Children.Add(CenterText("Choose which services Pulse can use. Show their widgets separately in Cards.",14,"#DBE4F0"));
        CenterNote(page,"Changes take effect on Save. Test sends a one-time request even when a service is off. Connection settings stay on this PC.");
        if(consentReadFailed) CenterNote(page,"Saved connections could not be opened. All are off. Saving new connection choices will replace the unreadable settings.");
        var error=CenterText("",13,"#FFAC9E",true);
        error.Margin=new Thickness(0,0,0,10);
        error.Visibility=Visibility.Collapsed;
        page.Children.Add(error);

        CancellationTokenSource probe=null;
        IntegrationRow remote=null;
        Action<int> showProblem;
        Action cancelProbe=()=>{
            if(probe==null) return;
            probe.Cancel();
            remote.Edited();
        };
        window.Closed+=(s,e)=>{cancelProbe();selectRemote=null;};
        remote=BuildRemoteEditor(page,draft,()=>{
            if(probe==null) remote.Edited();
            else cancelProbe();
            error.Visibility=Visibility.Collapsed;
        },out showProblem);
        var ai=new IntegrationRow(page,"Local AI workloads",
            "Read loaded models from Ollama on this PC. GPU readings work independently.",draft.AiOn);
        CenterGroup(page,"Plan usage");
        CenterNote(page,"Pulse uses your signed-in command line clients. Turning off a provider clears its Pulse history. To pause both and keep history, use Privacy.");
        var codex=new IntegrationRow(page,"ChatGPT via Codex","Read account limits through the local Codex client.",draft.CodexOn);
        var claude=new IntegrationRow(page,"Claude Code","Test before enabling or after a client update. Pulse runs /usage and requires a zero-turn reply. An incompatible client could use a model turn during Test.",draft.ClaudeOn);
        if(initial.ClaudeOn && initial.ClaudeBuildId==null)
            claude.Status("Automatic checks suspended. Test the installed client, then save.");
        var pauseNote=CenterNote(page,"Plan updates and tests are paused in Privacy.");
        CenterGroup(page,"Clock and network");
        var weatherRow=new IntegrationRow(page,"Weather",
            "Open-Meteo handles city search and forecasts. Automatic location also uses ipwho.is to estimate your city from your public IP.",null);
        var source=CenterChoice(weatherRow.Body,"Location",new[]{"Off","Automatic by IP","Choose a city"},draft.WeatherMode);
        var cityLine=new DockPanel {Margin=new Thickness(0,2,0,2)};
        weatherRow.Body.Children.Add(cityLine);
        var picker=IntegrationButton("Choose city","Choose weather city");
        DockChild(cityLine,picker,Dock.Right);
        var cityName=CenterText("",13,"#B1CCED");
        cityName.Margin=new Thickness(0,0,10,0);
        cityLine.Children.Add(cityName);
        var ip=new IntegrationRow(page,"Public IP","Ask ipify for your public address and show it on Network. A VPN may change the result.",draft.IpOn);

        var rows=new Dictionary<string,IntegrationRow> {
            {"remote",remote},{"ai",ai},{"codex",codex},{"claude",claude},{"weather",weatherRow},{"ip",ip}
        };
        bool testing=false;
        Func<bool> paused=()=>hideUsage || centerUsagePause.IsChecked==true;
        Action update=()=>
        {
            cityLine.Visibility=draft.WeatherMode==2?Visibility.Visible:Visibility.Collapsed;
            cityName.Text=draft.City==null?"Select a city to continue":draft.City.Title;
            pauseNote.Visibility=paused()?Visibility.Visible:Visibility.Collapsed;
            foreach(var row in rows.Values)
            {
                bool usage=row==codex || row==claude;
                bool ready=row!=weatherRow || draft.WeatherMode==1 || (draft.WeatherMode==2 && draft.City!=null);
                row.Probe.IsEnabled=!test && !testing && ready && (!usage || !paused());
                row.Probe.Opacity=row.Probe.IsEnabled?1:.5;
            }
        };
        Action<IntegrationRow> changed=row=>{
            row.Edited();
            error.Visibility=Visibility.Collapsed;
            update();
        };
        Action<IntegrationRow,Action<bool>> bind=(row,write)=>{
            RoutedEventHandler edit=(s,e)=>{
                bool on=row.Enabled.IsChecked==true;
                write(on);
                row.Enabled.Content=on?"On":"Off";
                changed(row);
            };
            row.Enabled.Checked+=edit;
            row.Enabled.Unchecked+=edit;
        };
        bind(ai,on=>draft.AiOn=on);
        bind(codex,on=>draft.CodexOn=on);
        bind(claude,on=>draft.ClaudeOn=on);
        bind(ip,on=>draft.IpOn=on);
        source.SelectionChanged+=(s,e)=>{
            draft.WeatherMode=source.SelectedIndex;
            changed(weatherRow);
        };
        picker.IsEnabled=!test;
        picker.Click+=(s,e)=>{
            if(test || settingsWindow!=window || draft.WeatherMode!=2) return;
            int revision=weatherRow.Revision;
            PickWeatherCity(city=>{
                if(settingsWindow!=window || revision!=weatherRow.Revision || city==null || !city.Valid()) return;
                draft.City=city;
                changed(weatherRow);
            });
        };
        RoutedEventHandler pauseChanged=(s,e)=>{codex.Edited();claude.Edited();update();};
        centerUsagePause.Checked+=pauseChanged;
        centerUsagePause.Unchecked+=pauseChanged;
        foreach(var pair in rows)
        {
            string key=pair.Key;
            var row=pair.Value;
            row.Probe.Click+=async (s,e)=>{
                if(test || testing || settingsWindow!=window || !row.Probe.IsEnabled ||
                   ((row==codex || row==claude) && paused())) return;
                var request=draft.Copy();
                if(row==remote)
                {
                    var device=request.Devices[remoteSelection];
                    device.Enabled=true;
                    string problem=device.Error();
                    if(!string.IsNullOrEmpty(problem))
                    {
                        showProblem(remoteSelection);
                        row.Status(problem);
                        return;
                    }
                    probe=new CancellationTokenSource();
                }
                int revision=row.Revision;
                testing=true;
                update();
                row.Status("Testing…");
                string result;
                try {
                    result=row==remote?await TestDevice(request.Devices[remoteSelection],probe.Token):
                        await TestIntegration(key,request);
                }
                catch(UsageApprovalException) {
                    RevokeClaudeApproval();
                    request.ClaudeBuildId=draft.ClaudeBuildId=null;
                    result="Usage checks suspended. Verify that your client supports /usage.";
                }
                catch(Exception) { result="Test unavailable. Check the setup and try again."; }
                finally {
                    if(row==remote) { probe.Dispose(); probe=null; }
                }
                if(settingsWindow!=window) return;
                testing=false;
                update();
                if(row.Revision==revision) {
                    if(key=="claude" && request.ClaudeBuildId!=null) { draft.ClaudeBuildId=request.ClaudeBuildId; draft.ClaudeTested=true; }
                    row.Status(result);
                }
            };
        }
        update();
        return ()=>{
            cancelProbe();
            if(SameIntegrationDraft(initial,draft) && !(draft.ClaudeTested && draft.ClaudeOn && approvedClaudeBuild!=draft.ClaudeBuildId)) return true;
            string issue=draft.Error();
            if(!initial.ClaudeOn && draft.ClaudeOn && string.IsNullOrEmpty(draft.ClaudeBuildId))
                issue="Test Claude Code successfully before enabling plan reads.";
            if(string.IsNullOrEmpty(issue))
            {
                if(SaveIntegrations(draft)) return true;
                issue="Could not save integration settings. Review your changes and try again.";
            }
            centerPage(5);
            int invalid=Array.FindIndex(draft.Devices,d=>!string.IsNullOrEmpty(d.Error()));
            if(invalid>=0) showProblem(invalid);
            error.Text=issue;
            error.Visibility=Visibility.Visible;
            update();
            window.UpdateLayout();
            error.BringIntoView();
            return false;
        };
    }

    static IEnumerable<FrameworkElement> IntegrationElements(FrameworkElement root)
    {
        yield return root;
        var panel=root as Panel;
        var border=root as Border;
        if(panel!=null)
            foreach(var child in panel.Children.OfType<FrameworkElement>())
                foreach(var element in IntegrationElements(child)) yield return element;
        if(border!=null && border.Child is FrameworkElement)
            foreach(var element in IntegrationElements((FrameworkElement)border.Child)) yield return element;
    }
    void CheckIntegrationPage()
    {
        if(!test) throw new InvalidOperationException("Sandbox checks only");
        var before=IntegrationSettings();
        bool privacy=hideUsage;
        OpenCenter(5);
        try
        {
            var fields=IntegrationElements(testIntegrationPage).ToArray();
            Func<string,FrameworkElement> field=name=>fields.Single(c=>AutomationProperties.GetName(c)==name);
            var tests=fields.OfType<Button>().Where(c=>c.Content as string=="Test").ToArray();
            if(!testIntegrationPage.IsVisible || tests.Length!=6 || tests.Any(c=>c.IsEnabled))
                throw new InvalidDataException("Integration probes must be inert during offline checks");
            var enabled=(CheckBox)field("Enable Remote devices");
            var host=(TextBox)field("Host or IP address");
            var alias=(TextBox)field("Name (optional)");
            var system=(ComboBox)field("Operating system");
            var widget=(ComboBox)field("Widget view");
            var alerts=(CheckBox)field("Alert after two failed checks");
            var rate=(ComboBox)field("Refresh while visible");
            Action<string> click=title=>((Button)field(title)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            click("Device 1");
            if(host.IsVisible) throw new InvalidDataException("Device details exposed before setup");
            click("Configure device");
            if(!host.IsVisible) throw new InvalidDataException("Missing device setup");
            host.Text="storage.invalid";
            alias.Text="Library";
            ((TextBox)field("Username")).Text="viewer";
            ((TextBox)field("SSH port")).Text="22";
            ((TextBox)field("Volume path")).Text="/data";
            system.SelectedIndex=1;
            widget.SelectedIndex=1;
            rate.SelectedIndex=0;
            alerts.IsChecked=false;
            enabled.IsChecked=true;
            enabled.IsChecked=false;
            if(host.Text!="storage.invalid") throw new InvalidDataException("Pause discarded device settings");
            click("Device 4");
            if(host.IsVisible || host.Text!="" || alias.Text!="" || enabled.IsChecked==true ||
                system.SelectedIndex!=0 || rate.SelectedIndex!=1 || widget.SelectedIndex!=0 || alerts.IsChecked!=true)
                throw new InvalidDataException("Settings leaked between device slots");
            enabled.IsChecked=true;
            if(!host.IsVisible) throw new InvalidDataException("Missing new device editor");
            host.Text="-bad";
            click("Device 2");
            centerApply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if(settingsWindow==null || !host.IsVisible || host.Text!="-bad" || remoteSelection!=3)
                throw new InvalidDataException("Invalid device should reopen its own editor");
            click("Forget device");
            if(host.Text.Length!=0 || host.IsVisible || enabled.IsChecked==true)
                throw new InvalidDataException("Forget device");
            click("Device 1");
            if(host.IsVisible || host.Text!="storage.invalid" || alias.Text!="Library" ||
                system.SelectedIndex!=1 || rate.SelectedIndex!=0 || widget.SelectedIndex!=1 || alerts.IsChecked!=false)
                throw new InvalidDataException("Device draft lost on switching or forgetting another slot");
            var source=(ComboBox)field("Location");
            var choose=(Button)field("Choose weather city");
            source.SelectedIndex=2;
            if(!choose.IsVisible || choose.IsEnabled) throw new InvalidDataException("Offline city setup");
            source.SelectedIndex=1;
            if(choose.IsVisible) throw new InvalidDataException("Stale city controls");
            centerUsagePause.IsChecked=true;
            var note=fields.OfType<TextBlock>().Single(c=>c.Text=="Plan updates and tests are paused in Privacy.");
            if(!note.IsVisible) throw new InvalidDataException("Missing plan pause notice");
            foreach(var item in fields.OfType<CheckBox>().Where(c=>c!=enabled)) item.IsChecked=item.IsChecked!=true;
            centerPage(0);
            centerPage(5);
            if(source.SelectedIndex!=1 || !SameIntegrationDraft(before,IntegrationSettings()) || hideUsage!=privacy)
                throw new InvalidDataException("Integration edit escaped draft");
            centerCancel.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if(settingsWindow!=null || !SameIntegrationDraft(before,IntegrationSettings()) || hideUsage!=privacy)
                throw new InvalidDataException("Integration cancel changed consent");
            Console.WriteLine("Remote slot isolation, validation, pause, forget, offline probes, draft privacy and cancellation passed");
        }
        finally { if(settingsWindow!=null) settingsWindow.Close(); }
    }
}
