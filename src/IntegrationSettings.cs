using System;
using System.IO;
using System.Linq;
using System.Globalization;
using System.Threading.Tasks;
using System.Threading;

partial class Pulse
{
    bool codexOn,claudeOn,consentReadFailed;
    string approvedClaudeBuild;
    volatile CancellationTokenSource modelReads=new CancellationTokenSource();
    volatile bool aiOn;
    bool UsageEnabled(string key)
    {
        return key=="codex" ? codexOn : key=="claude" && claudeOn;
    }

    sealed class IntegrationDraft
    {
        internal RemoteDraft[] Devices;
        internal bool AiOn,CodexOn,ClaudeOn,IpOn,ClaudeTested;
        internal string ClaudeBuildId;
        internal int WeatherMode;
        internal WeatherPlace City;
        internal IntegrationDraft Original;
        internal IntegrationDraft Copy()
        {
            var next=(IntegrationDraft)MemberwiseClone();
            next.Original=Original ?? this;
            next.Devices=Devices.Select(x=>x.Copy()).ToArray();
            return next;
        }
        internal string Error()
        {
            if(Devices==null || Devices.Length!=DeviceCount) return "Invalid device list.";
            for(int slot=0;slot<DeviceCount;slot++)
            {
                string issue=Devices[slot].Error();
                if(issue!=null) return RemoteTitle(slot)+" · "+issue;
            }
            if(WeatherMode<0 || WeatherMode>2 || (WeatherMode==2 && (City==null || !City.Valid())))
                return "Choose a valid city or switch weather off.";
            return null;
        }
    }

    IntegrationDraft IntegrationSettings()
    {
        return new IntegrationDraft {
            ClaudeBuildId=approvedClaudeBuild,AiOn=aiOn,CodexOn=codexOn,ClaudeOn=claudeOn,IpOn=showPublicIp,
            Devices=devices.Select(x=>x.Copy()).ToArray(),
            WeatherMode=!weatherEnabled?0:fixedPlace==null?1:2,City=fixedPlace
        };
    }

    static Nas.Connection SavedConnection(PersonalPreferences p)
    {
        return p.host==null ? null : new Nas.Connection(p.host,p.user,p.port,p.first,p.second);
    }
    static bool ValidConnectionData(PersonalPreferences p)
    {
        var n=SavedConnection(p);
        if(n==null ? p.nas || p.user!=null || p.first!=null || p.second!=null || p.port!=0 : !n.Valid()) return false;
        return p.weather=="city" || (p.city==null && !p.latitude.HasValue && !p.longitude.HasValue);
    }
    void DisableConnections()
    {
        aiOn=codexOn=claudeOn=showPublicIp=weatherEnabled=false;
        approvedClaudeBuild=null;
        devices=EmptyDevices();
        fixedPlace=null;
        limitMode=0;
        limitStates.Clear();
    }

    // The reader and its connection belong to the same generation. A queued
    // task cannot borrow a replacement server's credentials or rate counters.
    void UpdateProviderCards()
    {
        for(int slot=0;slot<DeviceCount;slot++) BindRemote(slot);
        UpdateComputeCard();
    }
    void UpdateComputeCard()
    {
        var compute=monitors[1];
        compute.hint=aiOn?"Models & compute":"Apps, VRAM & power";
        compute.labels[0]=aiOn?"Models loaded":"Compute apps";
    }
    static void InvalidateProvider(Monitor monitor,bool closeDetails=true)
    {
        if(closeDetails && monitor.window!=null) monitor.window.Close();
        monitor.generation++;
        monitor.next=monitor.updated=DateTime.MinValue;
        monitor.data=null;
        monitor.retries.Reset();
        // A cancelled SSH worker keeps its slot until its dispatcher callback.
        // A native worker may be stuck. Keep its permit but allow one replacement.
        if(monitor.deadline!=null)
        {
            monitor.deadline.Invalidate();
            monitor.busy=false;
        }
    }
    bool SaveIntegrations(IntegrationDraft d)
    {
        if(d==null || d.Error()!=null) return false;
        var initial=d.Original;
        if(initial!=null)
        {
            if(d.IpOn==initial.IpOn) d.IpOn=showPublicIp;
            if(d.WeatherMode==initial.WeatherMode && d.City==initial.City)
            {
                d.WeatherMode=!weatherEnabled?0:fixedPlace==null?1:2;
                d.City=fixedPlace;
            }
        }
        if(!d.ClaudeTested && d.ClaudeOn && claudeOn) d.ClaudeBuildId=approvedClaudeBuild;
        if(d.ClaudeOn && !claudeOn && string.IsNullOrEmpty(d.ClaudeBuildId)) return false;
        bool usageChanged=codexOn!=d.CodexOn || claudeOn!=d.ClaudeOn || (d.ClaudeOn && d.ClaudeBuildId!=approvedClaudeBuild);
        bool ipChanged=showPublicIp!=d.IpOn;
        bool weatherChanged=weatherEnabled!=(d.WeatherMode!=0) || fixedPlace!=(d.WeatherMode==2?d.City:null);
        bool aiChanged=aiOn!=d.AiOn;
        var previous=devices;
        var p=PersonalData();
        p.claudeBuild=d.ClaudeOn?d.ClaudeBuildId:null;
        p.ai=d.AiOn; p.codex=d.CodexOn; p.claude=d.ClaudeOn;
        p.devices=StoredDevices(d.Devices);
        p.publicAddress=d.IpOn;
        p.weather=d.WeatherMode==0?"off":d.WeatherMode==1?"auto":"city";
        var city=d.WeatherMode==2?d.City:null;
        p.city=city==null?null:city.Title;
        p.latitude=city==null?null:city.latitude;
        p.longitude=city==null?null:city.longitude;
        p.alerted=p.alerted.Where(a=>a.key=="codex"?p.codex:p.claude).ToArray();
        try {
            if(!test) {
                SaveConnectionsFile(p);
                if(d.ClaudeTested && !string.IsNullOrEmpty(p.claudeBuild)) File.Delete(UsageSuspension);
            }
        }
        catch(Exception ex) { Log.Fail("integrations.save",ex); return false; }
        consentReadFailed=false;
        RestorePersonal(p);
        if(usageChanged) UsageConsentChanged();
        ChangeRemotes(previous);
        if(aiChanged) {
            var cancelled=modelReads;
            modelReads=new CancellationTokenSource();
            cancelled.Cancel();
            cancelled.Dispose();
            InvalidateProvider(monitors[1]);
        }
        if(aiChanged) UpdateComputeCard();
        if(ipChanged)
        {
            ResetPublicIp();
            if(addressOption!=null) addressOption.Checked=showPublicIp;
            if(redrawIp!=null) redrawIp();
            if(quick!=null && focus==2) RefreshQuick();
        }
        if(weatherChanged)
        {
            if(forecastWindow!=null) forecastWindow.Close();
            ResetWeather();
            WeatherChoices();
        }
        return true;
    }

    static Task<string> TestIntegration(string key,IntegrationDraft d)
    {
        return Task.Run(()=>
        {
            try
            {
                switch(key)
                {
                    case "ai":
                        return "Ollama responded. Loaded models: "+Health.LoadedModels(Health.ModelJson()).Count;
                    case "claude": case "codex":
                        var build=key=="claude"?ClaudeBuild():null;
                        bool ok=ProbeUsage(key,build);
                        if(key=="claude") d.ClaudeBuildId=ok?build:null;
                        return ok?"Usage data available.":"Check your local client and sign-in.";
                    case "ip":
                        return FetchPublicIp()!=null?"Public address available.":"Address unavailable.";
                    case "weather":
                        if(d.WeatherMode!=1 && (d.WeatherMode!=2 || d.City==null || !d.City.Valid())) return "Choose a location.";
                        return FetchWeather(d.WeatherMode==1?null:d.City)!=null?"Forecast available.":"Forecast unavailable.";
                }
            }
            catch(UsageApprovalException) { throw; }
            catch(Exception) { }
            return key=="ai"?"Check that Ollama is running locally.":"Connection unavailable. Check your setup.";
        });
    }
    void CheckConnectionPrivacy()
    {
        if(!test || !System.IO.Path.GetFullPath(Home).StartsWith(
            System.IO.Path.Combine(System.IO.Path.GetTempPath(),"NyxPulse-"),StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Expected isolated storage");
        var before=PersonalData();
        var savedHome=Home;
        var priorStyle=styleChanged;
        try {
            if(ipReader!=null || weatherReader!=null || readLimits!=null)
                throw new InvalidDataException("Active reader in offline fixture");
            Home=System.IO.Path.Combine(savedHome,"connections");
            if(!LegacyConnections)
            {
                LoadPersonal();
                if(UsageEnabled("codex") || UsageEnabled("claude") || nasOn || aiOn || weatherEnabled || showPublicIp || limitMode!=0)
                    throw new InvalidDataException("New user must opt in");
            }
            CheckRemotePrivacy();
            var a=IntegrationSettings().Copy();
            a.Devices[0].Host="fixture-a.invalid"; a.Devices[0].User="fixture_a"; a.Devices[0].Port="2222"; a.Devices[0].Volume1="/data"; a.Devices[0].Volume2="";
            a.Devices[0].Enabled=a.CodexOn=a.AiOn=a.IpOn=true; a.ClaudeOn=false; a.WeatherMode=2;
            a.City=new WeatherPlace { name="FixtureCity",latitude=12.5,longitude=21 };
            if(!SaveIntegrations(a) || !nasOn || !codexOn || claudeOn || !showPublicIp || !weatherEnabled)
                throw new InvalidDataException("Save provider choices");
            PersistPersonal();
            string exported=EncodeJson(CaptureProfile(true))+EncodeJson(CapturePreferences());
            if(exported.Contains(a.Devices[0].Host) || exported.Contains(a.Devices[0].User) || exported.Contains(a.City.Title) ||
                System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(PersonalFile)).Contains(a.Devices[0].Host))
                throw new InvalidDataException("Profile disclosed settings");
            var guarded=IntegrationSettings().Copy();
            guarded.ClaudeOn=true;
            if(SaveIntegrations(guarded)) throw new InvalidDataException("Untested client enabled");
            guarded.ClaudeBuildId="offline-build";
            guarded.ClaudeTested=true;
            if(!SaveIntegrations(guarded)) throw new InvalidDataException("Tested client was blocked");
            var sealedData=File.ReadAllBytes(PersonalFile);
            PersistPersonal();
            SuspendUsageOnDisk(); // simulate process shutdown before dispatcher callback
            LoadPersonal();
            if(!claudeOn || approvedClaudeBuild!=null) throw new InvalidDataException("Suspension lost at restart");
            File.Delete(UsageSuspension);
            LoadPersonal();
            if(approvedClaudeBuild!="offline-build") throw new InvalidDataException("Approved client missing");
            RevokeClaudeApproval();
            if(approvedClaudeBuild!=null || !claudeOn || PersonalData().claudeBuild!=null) throw new InvalidDataException("Usage approval not suspended");
            PersistPersonal();
            LoadPersonal();
            if(approvedClaudeBuild!=null || !claudeOn) throw new InvalidDataException("Revocation not persisted");
            File.WriteAllBytes(PersonalFile,sealedData);
            DisableConnections();
            LoadPersonal();
            if(!SameIntegrationDraft(a,IntegrationSettings())) throw new InvalidDataException("Provider preferences round trip");
            var bad=a.Copy();
            bad.Devices[0].User="-F";
            if(SaveIntegrations(bad) || nasConfig.User!=a.Devices[0].User) throw new InvalidDataException("Invalid connection applied");
            var p=PersonalData();
            p.edition="different-edition";
            if(ValidPersonal(p)) throw new InvalidDataException("Foreign connection settings accepted");
            Home=System.IO.Path.Combine(savedHome,"second-user");
            DisableConnections();
            if(!LegacyConnections) LoadPersonal();
            if(nasConfig!=null || codexOn || aiOn || showPublicIp || weatherEnabled) throw new InvalidDataException("Cross-profile state");
            var b=IntegrationSettings().Copy();
            b.Devices[0].Host="fixture-b.invalid"; b.Devices[0].User="fixture_b"; b.Devices[0].Volume1="/mnt/storage"; b.Devices[0].Enabled=true;
            if(!SaveIntegrations(b)) throw new InvalidDataException("Second connection");
            PersistPersonal();
            LoadPersonal();
            if(nasConfig.Host!=b.Devices[0].Host || codexOn) throw new InvalidDataException("Provider isolation");
            File.WriteAllBytes(PersonalFile+".bak",sealedData);
            File.WriteAllText(PersonalFile,"corrupt");
            LoadPersonal();
            if(nasConfig!=null || aiOn || codexOn || claudeOn || showPublicIp || weatherEnabled)
                throw new InvalidDataException("Damaged consent reactivated a provider");
            Console.WriteLine("Protected settings, bad inputs, separate user stores, export privacy and fail-closed consent passed");
        }
        finally
        {
            showDevices=forgottenDevices=0;
            Home=savedHome;
            consentReadFailed=false;
            RestorePersonal(before);
            UsageConsentChanged();
            UpdateProviderCards();
            WeatherChoices();
            addressOption.Checked=showPublicIp;
            styleChanged=priorStyle;
        }
    }
}
