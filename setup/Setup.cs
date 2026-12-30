using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using IOPath = System.IO.Path;

[assembly:System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]
[assembly:AssemblyTitle("Nyx Pulse Setup")]
[assembly:AssemblyProduct("Nyx Pulse Setup")]
[assembly:AssemblyVersion("0.9.0.0")]
[assembly:DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

// No switches opens the wizard. --remove is the interactive Installed Apps
// entry. --install, --rollback and --uninstall operate without opening Pulse.
// 0 success, 1 setup failed, 2 invalid invocation, 3 close Pulse first.
internal static class SetupProgram
{
    internal static Task<int> Run(string action)
    {
        var done=new TaskCompletionSource<int>();
        var worker=new Thread(()=>{
            try { done.SetResult(SetupEngine.Apply(action)); }
            catch(Exception) { done.SetResult(1); }
        });
        worker.SetApartmentState(ApartmentState.STA);
        worker.Start();
        return done.Task;
    }

    [STAThread]
    static int Main(string[] args)
    {
        try {
            string action=args.Length==0?"":args[0];
            if(args.Length>1 || (action!="" && action!="--remove" && action!="--repair" && action!="--install" &&
                action!="--rollback" && action!="--uninstall")) return 2;
            // Unattended operations explicitly address the caller's account and never launch Pulse.
            if(action=="" || action=="--remove") {
                using(var identity=System.Security.Principal.WindowsIdentity.GetCurrent())
                    if(new System.Security.Principal.WindowsPrincipal(identity).IsInRole(
                        System.Security.Principal.WindowsBuiltInRole.Administrator)) {
                        MessageBox.Show("Open Setup from a normal Windows session without administrator privileges.",
                            "Nyx Pulse Setup",MessageBoxButton.OK,MessageBoxImage.Warning);
                        return 1;
                    }
            }
            SetupEngine.WaitForParent();
            bool self=SetupEngine.SamePath(SetupEngine.Self,SetupEngine.Setup);
            if(self && (action=="--remove" || action=="--uninstall")) {
                // Windows holds the running image open. Continue from the
                // verified temporary maintenance copy before removing Setup.
                SetupEngine.HandOff(action);
                return 0;
            }
            if(action!="" && action!="--remove") return SetupEngine.Apply(action);
            var app=new Application();
            var wizard=new SetupWindow(action=="--remove");
            app.Run(wizard);
            return wizard.Result;
        }
        catch(Exception) {
            if(args.Length==0 || args[0]=="--remove")
                MessageBox.Show("Close Pulse and run a verified copy of Nyx Pulse Setup again.",
                    "Nyx Pulse Setup",MessageBoxButton.OK,MessageBoxImage.Warning);
            return 1;
        }
    }
}

internal sealed class SetupWindow : Window
{
    static SolidColorBrush ColorOf(string value)
    {
        var brush=(SolidColorBrush)new BrushConverter().ConvertFromString(value);
        brush.Freeze();
        return brush;
    }
    static readonly Brush Paper=ColorOf("#111820"), TextInk=ColorOf("#F3F7FA"),
        Muted=ColorOf("#B1C0D0"), Mint=ColorOf("#64EAD9"), Surface=ColorOf("#1B2734"),
        Alert=ColorOf("#FFBEAA");
    readonly StackPanel panel=new StackPanel { Margin=new Thickness(30,25,30,26) };
    readonly bool remove;
    bool busy;
    internal int Result;

    internal SetupWindow(bool uninstall)
    {
        remove=uninstall;
        Title="Nyx Pulse Setup";
        FontFamily=new FontFamily("Segoe UI");
        Background=Paper;
        Foreground=TextInk;
        Width=Math.Min(562,SystemParameters.WorkArea.Width-20);
        MaxHeight=SystemParameters.WorkArea.Height-30;
        WindowStartupLocation=WindowStartupLocation.CenterScreen;
        SizeToContent=SizeToContent.Height;
        ResizeMode=ResizeMode.CanMinimize;
        Content=new ScrollViewer { Content=panel,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled };
        Closing+=(s,e)=>{if(busy) e.Cancel=true;};
        Welcome();
    }
    static TextBlock Copy(string text,double size,Brush color,bool bold=false)
    {
        return new TextBlock { Text=text, FontSize=size, Foreground=color,
            FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal, TextWrapping=TextWrapping.Wrap };
    }
    void Line(string text,double size,Brush color,double margin,bool bold=false)
    {
        var block=Copy(text,size,color,bold);
        block.Margin=new Thickness(0,margin,0,0);
        panel.Children.Add(block);
    }
    void Header(string title,string description)
    {
        panel.Children.Clear();
        var bar=new DockPanel();
        var mark=new System.Windows.Shapes.Path { Data=Geometry.Parse("M1,14 L11,14 16,5 23,24 29,10 33,14 44,14"),
            Stroke=Mint,StrokeThickness=2.6,StrokeLineJoin=PenLineJoin.Round,StrokeStartLineCap=PenLineCap.Round,
            StrokeEndLineCap=PenLineCap.Round,Width=47,Height=28,Margin=new Thickness(0,0,11,0) };
        bar.Children.Add(mark);
        var product=Copy("Nyx Pulse",18,TextInk,true);
        product.VerticalAlignment=VerticalAlignment.Center;
        bar.Children.Add(product);
        var label=Copy(BuildStamp.Version,13,Mint);
        label.VerticalAlignment=VerticalAlignment.Center;
        label.HorizontalAlignment=HorizontalAlignment.Right;
        bar.Children.Add(label);
        panel.Children.Add(bar);
        Line(title,28,TextInk,25,true);
        Line(description,15,Muted,7);
    }
    void Card(string title,string description)
    {
        var group=new StackPanel();
        group.Children.Add(Copy(title,14,TextInk,true));
        var value=Copy(description,14,Muted);
        value.Margin=new Thickness(0,5,0,0);
        group.Children.Add(value);
        panel.Children.Add(new Border { Background=Surface,CornerRadius=new CornerRadius(9),
            Margin=new Thickness(0,18,0,0),Padding=new Thickness(16,13,16,14),Child=group });
    }
    Button ActionButton(string label,Action click,bool primary,Brush accent=null)
    {
        var button=new Button {Content=label,FontSize=14,FontWeight=FontWeights.SemiBold,MinHeight=38,
            Margin=new Thickness(8,6,0,0),Padding=new Thickness(16,6,16,7),
            Background=primary?(accent??Mint):Surface,Foreground=primary?Paper:TextInk,
            IsDefault=primary,HorizontalContentAlignment=HorizontalAlignment.Center};
        var border=new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.CornerRadiusProperty,new CornerRadius(7));
        border.SetValue(Border.BackgroundProperty,new TemplateBindingExtension(Button.BackgroundProperty));
        border.SetValue(Border.PaddingProperty,new TemplateBindingExtension(Button.PaddingProperty));
        var text=new FrameworkElementFactory(typeof(ContentPresenter));
        text.SetValue(ContentPresenter.HorizontalAlignmentProperty,HorizontalAlignment.Center);
        text.SetValue(ContentPresenter.VerticalAlignmentProperty,VerticalAlignment.Center);
        text.SetValue(ContentPresenter.RecognizesAccessKeyProperty,true);
        border.AppendChild(text);
        var template=new ControlTemplate(typeof(Button)){VisualTree=border};
        foreach(var prop in new[]{Button.IsMouseOverProperty,Button.IsKeyboardFocusedProperty}) {
            var hover=new Trigger { Property=prop,Value=true };
            hover.Setters.Add(new Setter(Button.BackgroundProperty,primary?Brushes.White:ColorOf("#34485D")));
            template.Triggers.Add(hover);
        }
        button.Template=template;
        button.Click+=(s,e)=>click();
        return button;
    }
    void Actions(params Button[] buttons)
    {
        var row=new WrapPanel {Margin=new Thickness(-8,19,0,0),HorizontalAlignment=HorizontalAlignment.Right};
        foreach(var button in buttons) if(button!=null) row.Children.Add(button);
        panel.Children.Add(row);
    }
    Button Cancel()
    {
        var cancel=ActionButton("_Cancel",Close,false);
        cancel.IsCancel=true;
        return cancel;
    }
    void Welcome()
    {
        if(remove) {
            Header("Remove Nyx Pulse?", "This removes the installed app, previous build, Start menu shortcut and its sign-in entry.");
            Card("Your data stays on this PC","Settings, local history and saved connections remain in %LOCALAPPDATA%\\NyxPulseBeta.");
            Line("Exit Pulse from the tray before continuing.",14,Muted,14);
            Actions(Cancel(),ActionButton("_Uninstall",()=>Apply("--uninstall"),true,Alert));
            return;
        }
        bool installed=SetupEngine.Installed;
        Header(installed?"Update Nyx Pulse":"Install Nyx Pulse",
            installed?"Keep your layouts and connections. Exit Pulse from the tray before updating.":
            "Monitor your desktop from the board or the system tray. Optional integrations start off on a new profile.");
        Card("For your Windows account","%LOCALAPPDATA%\\Programs\\NyxPulse\nIncludes a Start menu shortcut and Windows uninstall entry.");
        Line("Setup keeps your Windows sign-in preference. Change it later in Pulse settings.",14,Muted,15);
        if(SetupEngine.OtherStartup())
            Line("Another copy is set to start at sign-in. Disable startup in that copy, then enable it in the installed app.",14,Alert,9);
        var license=ActionButton("_License",ShowLicense,false);
        var rollback=SetupEngine.CanRollback?ActionButton("_Roll back",ConfirmRollback,false):null;
        Actions(license,rollback,Cancel(),ActionButton(installed?"_Update":"_Install",()=>Apply("--install"),true));
    }
    void ShowLicense()
    {
        Header("License","Nyx Pulse is released under the MIT license.");
        var terms=Copy(Encoding.UTF8.GetString(SetupEngine.Resource("LICENSE")).TrimStart('\uFEFF'),14,Muted);
        panel.Children.Add(new ScrollViewer { Content=terms,Margin=new Thickness(0,15,0,0),
            Height=225,VerticalScrollBarVisibility=ScrollBarVisibility.Auto });
        Actions(ActionButton("_Back",Welcome,true));
    }
    void ConfirmRollback()
    {
        Header("Restore the previous version?", "This replaces the current app and restores the saved display preferences and layouts from before the last update.");
        Card("Recent layout changes may be lost","Connection permissions and history stay on this PC. Earlier layouts cannot turn ping or history recording back on. You have one rollback.");
        Line("Exit Pulse from the tray before continuing.",14,Muted,14);
        Actions(ActionButton("_Back",Welcome,false),ActionButton("_Roll back",()=>Apply("--rollback"),true,Alert));
    }
    void ConfirmRepair()
    {
        Header("Repair setup records?", "Use the exact installer for this version. Pulse verifies the installed files and Windows entry first.");
        Card("This retires the rollback copy","Your app, connections and preferences stay in place. Retired setup records remain in the install folder.");
        Actions(Cancel(),ActionButton("_Repair",()=>Apply("--repair"),true));
    }
    async void Apply(string action)
    {
        if(busy) return;
        busy=true;
        Header("Working on Nyx Pulse","Checking the installation and applying your changes…");
        panel.Children.Add(new ProgressBar {IsIndeterminate=true,Height=4,Foreground=Mint,Margin=new Thickness(0,20,0,0)});
        Result=await SetupProgram.Run(action);
        busy=false;
        if(Result!=0) {
            Header(Result==3?"Pulse is still running":"Setup could not finish",
                Result==3?"Choose Exit from the Pulse tray menu, then try again.":
                "Close Pulse and retry with the latest verified setup file. Check that the install folder is writable and contains the expected files.");
            Actions(Cancel(),Result==1 && SetupEngine.Installed && action!="--repair" ?
                ActionButton("_Repair records",ConfirmRepair,false):null,ActionButton("_Back",Welcome,true));
        } else if(action=="--uninstall") {
            Header("Nyx Pulse was removed","Your settings and history remain on this PC.");
            Actions(ActionButton("_Close",Close,true));
        } else {
            Header(action=="--rollback"?"Previous version restored":"Nyx Pulse is ready","Open Pulse now or find it later in the Start menu.");
            Actions(ActionButton("_Close",Close,false),ActionButton("_Open Pulse",()=>{
                try { Process.Start(new ProcessStartInfo(SetupEngine.App){UseShellExecute=false,WorkingDirectory=SetupEngine.Root}); Close(); }
                catch(Exception) { Line("Open Nyx Pulse from the Start menu.",14,Alert,12); }
            },true));
        }
    }
}
