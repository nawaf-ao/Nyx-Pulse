using System;
using System.Collections.Generic;
using System.Globalization;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Threading;
using System.Threading.Tasks;

partial class Pulse
{
    const int DeviceCount=4;
    static int RemoteIndex(int slot) { return slot==0 ? 2 : slot+3; }
    static int RemoteSlot(int index) { return index==2 ? 0 : index>=4 && index<7 ? index-3 : -1; }

    [DataContract]
    sealed class RemoteDraft
    {
        [DataMember(IsRequired=true)] internal string Host="", User="", Port="22", Volume1="/", Volume2="", Alias="", Platform="auto";
        [DataMember(IsRequired=true)] internal int Seconds=30;
        [DataMember(IsRequired=true)] internal bool Enabled, Alerts=true, Storage;
        internal RemoteDraft Copy() { return (RemoteDraft)MemberwiseClone(); }
        internal bool Same(RemoteDraft b)
        {
            return b!=null && Host==b.Host && User==b.User && Port==b.Port && Volume1==b.Volume1 &&
                Volume2==b.Volume2 && Alias==b.Alias && Platform==b.Platform && Seconds==b.Seconds &&
                Enabled==b.Enabled && Alerts==b.Alerts && Storage==b.Storage;
        }
        internal Nas.Connection Connection()
        {
            int port;
            if(!int.TryParse(Port,NumberStyles.None,CultureInfo.InvariantCulture,out port)) return null;
            var c=new Nas.Connection(Host,User,port,Volume1,Volume2,Platform);
            return c.Valid()?c:null;
        }
        internal string Error()
        {
            if(Seconds!=15 && Seconds!=30 || !(new[]{"auto","linux","mac","windows"}).Contains(Platform))
                return "Choose a platform and a refresh interval.";
            if(Alias==null || Alias.Length>16 || Alias.Any(x=>char.IsControl(x) || char.IsSurrogate(x) ||
                char.GetUnicodeCategory(x)==UnicodeCategory.Format || x=='\u2028' || x=='\u2029'))
                return "Use a short device name without control characters.";
            if(Host==null || User==null || Port==null || Volume1==null || Volume2==null)
                return "Missing device settings.";
            if(!Enabled && Host=="" && User=="" && Alias=="") return null;
            if(Connection()==null)
                return "Check the host, SSH user, port (1–65535) and volume paths, or forget this device.";
            return null;
        }
        internal static RemoteDraft Legacy(Nas.Connection n,bool enabled)
        {
            if(n==null) return new RemoteDraft();
            return new RemoteDraft { Enabled=enabled, Storage=true, Platform="linux", Host=n.Host, User=n.User,
                Volume1=n.Volume1, Volume2=n.Volume2, Port=n.Port.ToString(CultureInfo.InvariantCulture) };
        }
    }

    static RemoteDraft[] EmptyDevices()
    {
        return Enumerable.Range(0,DeviceCount).Select(i=>new RemoteDraft()).ToArray();
    }
    RemoteDraft[] devices=EmptyDevices();
    // The legacy edition's private migration adapter only knows these two properties.
    bool nasOn { get { return devices[0].Enabled; } set { devices[0].Enabled=value; } }
    Nas.Connection nasConfig {
        get { return devices[0].Connection(); }
        set { devices[0]=RemoteDraft.Legacy(value,nasOn); }
    }
    static bool ValidDevices(RemoteDraft[] data)
    {
        return data!=null && data.Length==DeviceCount &&
            data.All(d=>d==null || (d.Error()==null && d.Host!=""));
    }
    static RemoteDraft[] StoredDevices(RemoteDraft[] drafts)
    {
        return drafts.Select(x=>x.Host=="" ? null : x.Copy()).ToArray();
    }

    sealed class RemoteState
    {
        internal CancellationTokenSource Reads=new CancellationTokenSource();
        internal int Failures;
        internal DateTime LastFailure;
    }
    readonly RemoteState[] remoteStates=Enumerable.Range(0,DeviceCount).Select(i=>new RemoteState()).ToArray();
    bool DeviceConfigured(int index)
    {
        int slot=RemoteSlot(index);
        return slot<=0 || test || devices[slot].Host!="";
    }
    static string RemoteTitle(int slot) { return "Device "+(slot+1); }
    const string NasUnavailable="Device 1 unreachable on two consecutive checks";
    static string RemoteAlert(int slot) { return slot==0?NasUnavailable:RemoteTitle(slot)+" unreachable on two consecutive checks"; }
    void AssessNas(Snapshot sample) { AssessRemote(0,sample); }
    void AssessRemote(int slot,Snapshot sample)
    {
        var state=remoteStates[slot];
        string alert=RemoteAlert(slot);
        if(!sample.failed || !devices[slot].Alerts)
        {
            state.Failures=0;
            Observe(alert,false,0);
            return;
        }
        DateTime now=DateTime.UtcNow;
        if(!sent.Contains(alert) && (now-state.LastFailure).TotalMinutes>3) state.Failures=0;
        state.LastFailure=now;
        if(++state.Failures>=2) Observe(alert,true,0);
    }
    void AddRemote(int slot)
    {
        monitors.Add(new Monitor {
            remote=slot, color=0, icon="M3 3h18v8H3z M3 13h18v8H3z M6 7h1m2 0h1 M6 17h1m2 0h1",
            finish=sample=>AssessRemote(slot,sample)
        });
    }
    void BindRemote(int slot)
    {
        var m=monitors[RemoteIndex(slot)];
        var d=devices[slot];
        var c=d.Connection();
        var reader=new Nas.Reader();
        var token=remoteStates[slot].Reads.Token;
        int generation=m.generation;
        m.title=d.Alias!=""?d.Alias:slot==0 && (c==null || d.Storage)?"NAS":RemoteTitle(slot);
        m.interval=d.Seconds;
        m.hint=c==null?"Set up in Integrations":d.Enabled?"SSH · every "+d.Seconds+" s":"SSH · Paused";
        m.labels=d.Storage?new[]{"Volume 1 used","Volume 2 used","CPU temp"}:new[]{"CPU","Memory","Disk used"};
        m.read=()=>{
            if(test || !d.Enabled || token.IsCancellationRequested || generation!=m.generation)
                throw new OperationCanceledException();
            var result=reader.Sample(c,token);
            token.ThrowIfCancellationRequested();
            if(d.Storage && result.storageValues!=null) result.values=result.storageValues;
            return result;
        };
        if(m.link!=null) {
            m.link.Text=m.title.Replace("&","&&")+"…";
            m.link.Available=DeviceConfigured(RemoteIndex(slot));
        }
    }
    long powerChangedAt;
    bool powerSuspended;
    static bool RemoteReady(long changed,long now,int slot,bool suspended)
    {
        // Stagger reconnects while the network wakes up. Recover even if
        // Windows reports a suspend without a corresponding resume.
        return changed==0 || now<changed || now-changed>=((suspended?14L:4L)+slot)*Stopwatch.Frequency;
    }
    void RemotePower(bool suspend,long now)
    {
        powerChangedAt=now;
        powerSuspended=suspend;
        for(int slot=0;slot<DeviceCount;slot++)
        {
            if(!devices[slot].Enabled) continue;
            ResetRemote(slot,false);
            var m=monitors[RemoteIndex(slot)];
            if(m.window!=null) RenderDetails(m);
        }
    }
    void ResetRemote(int slot,bool closeDetails)
    {
        var old=remoteStates[slot];
        InvalidateProvider(monitors[RemoteIndex(slot)],closeDetails);
        old.Reads.Cancel();
        old.Reads.Dispose();
        remoteStates[slot]=new RemoteState();
        string message=RemoteAlert(slot);
        Observe(message,false,0);
        held.RemoveAll(h=>h.message==message);
        BindRemote(slot);
    }
    int showDevices,forgottenDevices;
    void ChangeRemotes(RemoteDraft[] previous)
    {
        for(int slot=0;slot<DeviceCount;slot++)
        {
            var d=devices[slot];
            if(d.Same(previous[slot])) continue;
            int index=RemoteIndex(slot), bit=1<<index;
            ResetRemote(slot,true);
            if(d.Enabled && !previous[slot].Enabled) showDevices|=bit;
            if(d.Host=="") { forgottenDevices|=bit; showDevices&=~bit; }
        }
    }
    void ApplyRemoteVisibility()
    {
        monitorMask=(monitorMask|showDevices)&~forgottenDevices;
        showDevices=0;
    }
    void ResetForgottenCards()
    {
        for(int slot=0;slot<DeviceCount;slot++)
        {
            int index=RemoteIndex(slot);
            if((forgottenDevices & (1<<index))==0) continue;
            int id=MonitorId(index);
            cardThemes[id]=cardTransparency[id]=-1;
            tileSizes[id]=0;
            positions[id]=missingTiles[id]=null;
            opacity[id]=scale[id]=1;
        }
        forgottenDevices=0;
    }
    static Task<string> TestDevice(RemoteDraft draft,CancellationToken token)
    {
        return Task.Run(()=>{
            token.ThrowIfCancellationRequested();
            var c=draft.Connection();
            if(c==null || draft.Error()!=null) return "Check the SSH settings.";
            var sample=new Nas.Reader().Sample(c,token);
            token.ThrowIfCancellationRequested();
            if(sample.failed) return sample.detail;
            if(sample.warn) return "Connected. Review storage usage and volume paths.";
            return "Connected. Device readings received.";
        },token);
    }

    // Exercise the actual encrypted file, but only under --check's temporary Home.
    void CheckRemotePrivacy()
    {
        if(!test) throw new InvalidOperationException();
        string original=Home;
        var before=PersonalData();
        var prior=CaptureProfile(false);
        var prefs=CapturePreferences();
        try
        {
            Home=System.IO.Path.Combine(original,"remote");
            Directory.CreateDirectory(Home);
            var old=PersonalData();
            old.version=2; old.devices=null; old.nas=true;
            old.host="legacy.invalid"; old.user="legacy_reader"; old.port=2210;
            old.first="/data"; old.second="/media";
            var entropy=System.Text.Encoding.UTF8.GetBytes(AppId);
            var content=System.Text.Encoding.UTF8.GetBytes(EncodeJson(old));
            var bytes=System.Security.Cryptography.ProtectedData.Protect(content,entropy,
                System.Security.Cryptography.DataProtectionScope.CurrentUser);
            File.WriteAllBytes(PersonalFile,bytes);
            LoadPersonal();
            if(!nasOn || devices[0].Platform!="linux" || devices[0].Port!="2210" || !devices[0].Storage ||
                devices[0].Volume2!="/media" || devices.Skip(1).Any(x=>x.Enabled))
                throw new InvalidDataException("Existing NAS upgrade");
            UpdateProviderCards();
            var draft=IntegrationSettings().Copy();
            for(int i=1;i<DeviceCount;i++)
                draft.Devices[i]=new RemoteDraft { Alias="Fixture"+i, Host="node"+i+".invalid", User="fixture_ssh",
                    Platform=i==1?"mac":i==2?"windows":"auto", Volume1=i==2?"C:":"/", Enabled=true,
                    Seconds=i==1?15:30, Alerts=i!=2 };
            var first=monitors[2];
            var priorRead=first.read;
            monitorMask=4;
            if(!SaveIntegrations(draft)) throw new InvalidDataException("Save devices");
            ApplyRemoteVisibility();
            if(first.read!=priorRead || monitorMask!=116 || monitors[4].interval!=15 || monitors[5].interval!=30 ||
                monitors[4].title!="Fixture1" || monitors[4].LogKey.Contains("Fixture"))
                throw new InvalidDataException("Per-device reader or visibility");
            PersistPersonal();
            string publicData=EncodeJson(CaptureProfile(true))+EncodeJson(CaptureProfile(false))+EncodeJson(CapturePreferences());
            if(new[]{"fixture_ssh","legacy_reader","Fixture1","node3.invalid"}.Any(x=>publicData.Contains(x)))
                throw new InvalidDataException("Device leaked to layout");
            LoadPersonal();
            if(!SameIntegrationDraft(draft,IntegrationSettings())) throw new InvalidDataException("Device restart");
            var malformed=PersonalData();
            malformed.devices[3].Seconds=1;
            if(ValidPersonal(malformed)) throw new InvalidDataException("Bad refresh interval");
            malformed.devices=new RemoteDraft[5];
            if(ValidPersonal(malformed)) throw new InvalidDataException("Overlong device list");
            var failure=new Snapshot { failed=true };
            for(int i=0;i<3;i++) { AssessRemote(1,failure); AssessRemote(2,failure); }
            if(held.Count(h=>h.message==RemoteAlert(1))!=1 || sent.Contains(RemoteAlert(2)) ||
                sent.Contains(RemoteAlert(0))) throw new InvalidDataException("Remote alert isolation");
            var m=monitors[4];
            int generation=m.generation;
            var token=remoteStates[1].Reads.Token;
            m.data=failure;
            var change=IntegrationSettings().Copy();
            change.Devices[1].Enabled=false;
            if(!SaveIntegrations(change) || m.generation==generation || !token.IsCancellationRequested ||
                m.data!=null || held.Any(h=>h.message==RemoteAlert(1)) || devices[1].Host!="node1.invalid" ||
                !devices[2].Enabled) throw new InvalidDataException("Pause did not isolate old results");
            var sleeping=monitors[RemoteIndex(3)];
            var sleepToken=remoteStates[3].Reads.Token;
            var paused=remoteStates[1];
            int oldGeneration=sleeping.generation;
            var oldReader=sleeping.read;
            sleeping.busy=true;
            sleeping.data=new Snapshot {status="Before sleep"};
            AssessRemote(3,failure);
            RemotePower(true,1);
            RemotePower(false,2);
            if(!sleepToken.IsCancellationRequested || sleeping.read==oldReader || sleeping.data!=null ||
                sleeping.updated!=DateTime.MinValue || sleeping.next!=DateTime.MinValue ||
                !sleeping.busy || remoteStates[1]!=paused || devices[1].Enabled ||
                AcceptReading(sleeping,oldGeneration,1,failure,3) || sleeping.busy ||
                remoteStates[3].Failures!=0 || sent.Contains(RemoteAlert(3)))
                throw new InvalidDataException("Remote suspend and wake isolation");
            AssessRemote(3,failure);
            if(sent.Contains(RemoteAlert(3))) throw new InvalidDataException("Pre-sleep failure counted");
            AssessRemote(3,new Snapshot());
            PersistPersonal();
            LoadPersonal();
            if(devices[1].Enabled || devices[1].Alias!="Fixture1") throw new InvalidDataException("Pause lost on restart");
            cardThemes[14]=3;
            change=IntegrationSettings().Copy();
            change.Devices[1]=new RemoteDraft();
            if(!SaveIntegrations(change)) throw new InvalidDataException("Forget device");
            ApplyRemoteVisibility();
            ResetForgottenCards();
            PersistPersonal();
            LoadPersonal();
            if(PersonalData().devices[1]!=null || MonitorEnabled(4) || !MonitorEnabled(5) || cardThemes[14]!=-1 ||
                !nasOn || !devices[3].Enabled) throw new InvalidDataException("Remote removal");
            File.WriteAllBytes(PersonalFile,bytes);
            LoadPersonal();
            if(!nasOn || devices.Skip(1).Any(x=>x.Enabled) || devices[0].Host!=old.host)
                throw new InvalidDataException("Restored NAS backup");
            Console.WriteLine("Remote upgrade, four slots, alerts, cancellation, protected restart, pause, forget and rollback passed");
        }
        finally
        {
            Home=original;
            powerChangedAt=0;
            powerSuspended=false;
            showDevices=forgottenDevices=0;
            RestorePersonal(before);
            RestorePreferences(prefs);
            RestoreProfile(prior,false);
            UpdateProviderCards();
        }
    }
}
