using System;
using System.IO;
using System.Collections.Generic;
using System.Runtime.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Media;

partial class Pulse
{
    [DataContract]
    sealed class RuleSettings
    {
        [DataMember] public int cpu=95, ram=92, vram=95, spacing=10;
        [DataMember] public bool network=true, storage=true;
        [DataMember] public long snoozeUntil;

        public static RuleSettings Validate(RuleSettings value)
        {
            if(value==null || !Threshold(value.cpu) || !Threshold(value.ram) || !Threshold(value.vram) ||
                value.spacing<10 || value.spacing>300) return new RuleSettings();
            if(value.snoozeUntil<0 || value.snoozeUntil>DateTime.UtcNow.AddHours(1).Ticks) value.snoozeUntil=0;
            return value;
        }
        static bool Threshold(int v) {return v==0 || (v>=50 && v<=100);}
    }
    RuleSettings rules=new RuleSettings();

    internal static bool CanSend(long now,long last,long snoozeUntil,int spacing)
    {
        return now>=snoozeUntil && (now<last || now-last>=TimeSpan.TicksPerSecond*(long)spacing);
    }
    internal static bool ThresholdMet(double value,int threshold)
    {
        return threshold>0 && value>=threshold;
    }
    static string LoadTitle(string name,int limit)
    {
        return name+" at "+limit+"% or higher for two minutes";
    }
    void ObserveLoad(string name,double value,int limit)
    {
        if(limit>0) Observe(LoadTitle(name,limit),ThresholdMet(value,limit),120);
    }
    void ClearRule(string title)
    {
        Observe(title,false,0);
        held.RemoveAll(x=>x.message==title);
    }
    void UpdateRules(RuleSettings value)
    {
        if(rules.cpu!=value.cpu) ClearRule(LoadTitle("CPU",rules.cpu));
        if(rules.ram!=value.ram) ClearRule(LoadTitle("Memory",rules.ram));
        if(rules.vram!=value.vram) ClearRule(LoadTitle("Video memory",rules.vram));
        if(!value.network) ClearRule("Network adapter offline");
        if(!value.storage)
            foreach(char letter in "ABCDEFGHIJKLMNOPQRSTUVWXYZ")
                ClearRule(letter+": has under 5 GB free and is over 90% full");
        rules=value;
    }
    CheckBox RuleOption(Panel panel,string label,bool value)
    {
        var box=new CheckBox {Content=label,Foreground=B("#F4F5F8"),IsChecked=value,Margin=new Thickness(0,6,0,6)};
        AutomationProperties.SetName(box,label);
        panel.Children.Add(box);
        return box;
    }
    Func<int> RuleSlider(StackPanel panel,string label,int selected,int fallback,bool allowOff)
    {
        var row=new Grid {Margin=new Thickness(0,4,0,6)};
        panel.Children.Add(row);
        var enabled=RuleOption(row,label,selected!=0);
        enabled.HorizontalAlignment=HorizontalAlignment.Left;
        enabled.VerticalAlignment=VerticalAlignment.Center;
        var value=new TextBlock {Foreground=B("#F4F5F8"),VerticalAlignment=VerticalAlignment.Center,
            HorizontalAlignment=HorizontalAlignment.Right,FontWeight=FontWeights.SemiBold};
        row.Children.Add(value);
        if(!allowOff)
        {
            enabled.Visibility=Visibility.Collapsed;
            row.Children.Add(new TextBlock {Text=label,Foreground=B("#F4F5F8"),VerticalAlignment=VerticalAlignment.Center});
        }
        var slider=new Slider {Minimum=allowOff?50:10,Maximum=allowOff?100:300,TickFrequency=allowOff?1:5,
            IsSnapToTickEnabled=true,Value=selected==0?fallback:selected,Margin=new Thickness(158,6,55,6)};
        AutomationProperties.SetName(slider,label+(allowOff?" percent":" seconds"));
        row.Children.Add(slider);
        Action paint=()=>{
            slider.IsEnabled=enabled.IsChecked==true;
            value.Text=slider.IsEnabled?((int)slider.Value).ToString()+(allowOff?"%":" s"):"Off";
        };
        slider.ValueChanged+=(a,b)=>paint();
        enabled.Click+=(a,b)=>paint();
        paint();
        return ()=>enabled.IsChecked==true?(int)slider.Value:0;
    }
    partial void AddLocalAlerts(StackPanel panel,List<Action> save);
    partial void AddLocalPrivacy(StackPanel panel,List<Action> save);
    void AddAlertControls(StackPanel panel,List<Action> save)
    {
        panel.Children.Add(new TextBlock {Text="Sustained load  /  2 minutes",Foreground=B("#F4F5F8"),
            FontSize=15,FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,14,0,8)});
        var cpu=RuleSlider(panel,"CPU",rules.cpu,95,true);
        var ram=RuleSlider(panel,"Memory",rules.ram,92,true);
        var vram=RuleSlider(panel,"Video memory",rules.vram,95,true);
        var spacing=RuleSlider(panel,"Minimum spacing",rules.spacing,10,false);
        var network=RuleOption(panel,"Network offline for 30 seconds",rules.network);
        var storage=RuleOption(panel,"Drive over 90% full with less than 5 GB free",rules.storage);
        long prior=rules.snoozeUntil;
        bool paused=prior>DateTime.UtcNow.Ticks;
        string pauseText=paused?"Snoozed until "+new DateTime(prior,DateTimeKind.Utc).ToLocalTime().ToString("HH:mm")+
            "  (uncheck to resume)":"Snooze all notifications, including disk alerts, for one hour";
        var snooze=RuleOption(panel,pauseText,paused);
        save.Add(()=>UpdateRules(new RuleSettings {cpu=cpu(),ram=ram(),vram=vram(),spacing=spacing(),
            network=network.IsChecked==true,storage=storage.IsChecked==true,
            snoozeUntil=snooze.IsChecked!=true?0:paused?prior:DateTime.UtcNow.AddHours(1).Ticks}));
        AddLocalAlerts(panel,save);
    }
    void AddPrivacyControls(StackPanel panel,List<Action> save)
    {
        AddLocalPrivacy(panel,save);
    }
    void CheckRules()
    {
        var p=CapturePreferences();
        p.rules=new RuleSettings {cpu=0,ram=75,spacing=20,network=false,snoozeUntil=DateTime.UtcNow.AddMinutes(30).Ticks};
        var check=RuleSettings.Validate(DecodeJson<Preferences>(EncodeJson(p)).rules);
        long t=DateTime.UtcNow.Ticks;
        if(check.cpu!=0 || check.ram!=75 || check.network || check.spacing!=20 || ThresholdMet(100,check.cpu)
            || !ThresholdMet(75,check.ram) || ThresholdMet(74.9,check.ram) || CanSend(t,0,check.snoozeUntil,20)
            || CanSend(t+19*TimeSpan.TicksPerSecond,t,0,20) || !CanSend(t+20*TimeSpan.TicksPerSecond,t,0,20)
            || RuleSettings.Validate(new RuleSettings {cpu=999}).cpu!=95 || RuleSettings.Validate(null).ram!=92)
            throw new InvalidDataException("Notification rules");
        Console.WriteLine("Alert thresholds, disabled rule, cooldown, snooze, defaults and restore passed");
    }
}
