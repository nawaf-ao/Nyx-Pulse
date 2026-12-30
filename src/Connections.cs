using System;
using System.IO;
using System.Globalization;
using System.Runtime.Serialization;
using System.Linq;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Collections.Generic;
using System.Text.RegularExpressions;

partial class Pulse
{
    partial void ConfigureLocalMonitors()
    {
        if (!test) LoadPersonal();
        else { codexOn=claudeOn=LegacyConnections; if(!LegacyConnections) limitMode=0; }
        monitors[1].title = "AI workloads";
        monitors[1].hint = "Models & compute";
        monitors[1].labels = new[] { "Models loaded", "GPU memory", "Board power" };

        AddRemote(0);
        InitUsage();
        for(int slot=1;slot<DeviceCount;slot++) AddRemote(slot);
        UpdateProviderCards();
    }

    // Some drivers account runtime work on the 3D engine. Report active runtimes
    // separately; an engine counter cannot prove that a request is being generated.
    static List<string> RuntimeActivity(Dictionary<string, double> rates)
    {
        var found = new List<string>();
        if (rates == null) return found;
        foreach (var group in rates.Where(x => x.Value > 0 && x.Key.StartsWith("pid_"))
                                   .GroupBy(x => x.Key.Split('_')[1]))
        {
            try
            {
                using (var p = Process.GetProcessById(int.Parse(group.Key)))
                {
                    if (Regex.IsMatch(p.ProcessName, @"^(ollama(.*server)?|llama[-_]server|llama-cli|vllm|lms|lm studio|whisper.*|koboldcpp|comfyui|mlx_lm)$",
                                      RegexOptions.IgnoreCase))
                        found.Add(p.ProcessName + "   " + group.Max(x => x.Value).ToString("0.#") + "%");
                }
            }
            catch (Exception) { }
        }
        return found;
    }

    partial void ModelSummary(Snapshot d, Dictionary<string, double> rates)
    {
        var cancellation=modelReads;
        if(!aiOn || test || cancellation.IsCancellationRequested) return;
        var apps = RuntimeActivity(rates);
        string gpu = "Recognized AI runtimes with GPU activity\n" +
            (rates == null ? "Unavailable" : apps.Count == 0 ? "None detected" : string.Join("\n", apps)) +
            "\nGPU activity alone cannot confirm inference.\n\n" + d.detail;
        if (apps.Count != 0)
            d.foot = string.Join("    ·    ", apps.Take(2));
        d.values[0] = "—";
        try
        {
            var models = Health.LoadedModels(Health.ModelJson(cancellation.Token));
            d.values[0] = models.Count.ToString();
            d.status = models.Count == 0 ? "No models loaded" : "Models loaded";
            if (models.Count > 0)
                d.foot = models[0] + (models.Count > 1 ? "   +" + (models.Count - 1) : "");
            d.detail = "Ollama   ·   " + models.Count + " loaded\n" + string.Join("\n", models) +
                       "\nLoaded models can be idle. Model allocations and total GPU memory are separate readings.\n\n" + gpu;
        }
        catch (System.Exception)
        {
            d.status = "Ollama unavailable";
            d.detail = "Local model server unavailable. GPU monitoring remains active.\n\n" + gpu;
        }
    }

    partial void AddLocalTools()
    {

        InitPublicIp();
        InitWeather();
        InitLimitAlerts();
        if (!test) StartObservation();
        Closed+=(s,e)=>{ foreach(var state in remoteStates) state.Reads.Cancel(); modelReads.Cancel(); };
        MenuItem("Integrations…",()=>OpenCenter(5));
    }
    partial void StartObservation();
    partial void LegacyConnectionDefaults();
}

partial class Pulse
{
    string PersonalFile { get { return System.IO.Path.Combine(Home,"integrations.dat"); } }
    [DataContract]
    sealed class PersonalPreferences
    {
        [DataMember(IsRequired=true)] public int version;
        [DataMember(EmitDefaultValue=false)] public RemoteDraft[] devices;
        [DataMember(EmitDefaultValue=false)] public string edition,host,user,first,second,claudeBuild;
        [DataMember(EmitDefaultValue=false)] public int port;
        [DataMember(EmitDefaultValue=false)] public bool nas,ai,codex,claude;
        [DataMember(IsRequired=true)] public string weather;
        [DataMember(EmitDefaultValue=false)] public string city;
        [DataMember(EmitDefaultValue=false)] public double? latitude;
        [DataMember(EmitDefaultValue=false)] public double? longitude;
        [DataMember(IsRequired=true)] public bool publicAddress;
        [DataMember(EmitDefaultValue=false)] public bool hideUsage;
        [DataMember(IsRequired=true)] public string dial;
        [DataMember(IsRequired=true)] public string alertMode;
        [DataMember(IsRequired=true)] public LimitState[] alerted;
        public WeatherPlace City()
        {
            return weather=="city"?new WeatherPlace { name=city,latitude=latitude,longitude=longitude }:null;
        }
    }
    static readonly string[] alertKeys={"off","80-95-100","95-100"};
    bool ValidPersonal(PersonalPreferences p)
    {
        return ((LegacyConnections && p.version==1) || (p.edition==AppId &&
            ((p.version==2 && p.devices==null && ValidConnectionData(p)) ||
             (p.version==3 && ValidDevices(p.devices) && p.host==null && ValidConnectionData(p))))) && gaugeNames.Contains(p.dial) && alertKeys.Contains(p.alertMode) &&
            (p.weather=="off" || p.weather=="auto" || (p.weather=="city" && p.City().Valid())) &&
            p.alerted!=null && p.alerted.Length<=20 && p.alerted.All(x=>x!=null &&
                providers.Any(a=>a.key==x.key) && x.minutes>0 && x.minutes<1000000 &&
                x.reset>=0 && x.reset<253402300799L && x.level>0 && x.level<=100);
    }
    PersonalPreferences PersonalData()
    {
        var city=weatherEnabled?fixedPlace:null;
        return new PersonalPreferences { version=3,edition=AppId,devices=StoredDevices(devices),
            ai=aiOn,codex=codexOn,claude=claudeOn,claudeBuild=claudeOn?approvedClaudeBuild:null,
            weather=!weatherEnabled?"off":city==null?"auto":"city",
            city=city==null?null:city.Title,latitude=city==null?null:city.latitude,longitude=city==null?null:city.longitude,
            publicAddress=showPublicIp,hideUsage=hideUsage,dial=gaugeNames[dialStyle],alertMode=alertKeys[limitMode],
            alerted=limitStates.Where(x=>x.level>0 && UsageEnabled(x.key)).OrderByDescending(x=>x.reset).Take(20).ToArray() };
    }
    void RestorePersonal(PersonalPreferences p)
    {
        devices=EmptyDevices();
        if(p.version==1) LegacyConnectionDefaults();
        else {
            approvedClaudeBuild=p.claude && !File.Exists(UsageSuspension)?p.claudeBuild:null;
            aiOn=p.ai; codexOn=p.codex; claudeOn=p.claude;
            if(p.version==2) devices[0]=RemoteDraft.Legacy(SavedConnection(p),p.nas);
            else devices=p.devices.Select(x=>x==null?new RemoteDraft():x.Copy()).ToArray();
        }
        weatherEnabled=p.weather!="off";
        fixedPlace=p.City();
        showPublicIp=p.publicAddress;
        hideUsage=p.hideUsage;
        dialStyle=Array.IndexOf(gaugeNames,p.dial);
        limitMode=Array.IndexOf(alertKeys,p.alertMode);
        limitStates.Clear();
        limitStates.AddRange(p.alerted);
    }
    static string[] LegacyPrivate(string path,Func<string[],bool> accept)
    {
        foreach (string file in new[]{path,path+".bak"})
            try
            {
                if (!File.Exists(file) || new FileInfo(file).Length>4096) continue;
                var data=File.ReadAllLines(file);
                if (accept(data)) return data;
            }
            catch (Exception ex) { Log.Fail("settings.legacy.local",ex); }
        return new string[0];
    }
    void LoadPersonal()
    {
        DisableConnections();
        consentReadFailed=false;
        if(File.Exists(PersonalFile))
        {
            try {
                if(new FileInfo(PersonalFile).Length>MaxSettingsBytes) throw new InvalidDataException();
                var bytes=ProtectedData.Unprotect(File.ReadAllBytes(PersonalFile),Encoding.UTF8.GetBytes(AppId),DataProtectionScope.CurrentUser);
                var data=DecodeJson<PersonalPreferences>(Encoding.UTF8.GetString(bytes));
                if(data==null || data.version<2 || !ValidPersonal(data)) throw new InvalidDataException();
                RestorePersonal(data);
            } catch(Exception ex) { consentReadFailed=true; Log.Fail("integrations.read",ex); }
            return;
        }
        if(!LegacyConnections || File.Exists(PersonalFile+".migrated")) return;
        LoadOldConnections();
    }
    partial void LoadOldConnections();
    // This is called only by the original edition during one-time migration.
    void ReadLegacyConnections(string path)
    {
        if(File.Exists(path))
        {
            try {
                if(new FileInfo(path).Length>MaxSettingsBytes) throw new InvalidDataException();
                var p=DecodeJson<PersonalPreferences>(File.ReadAllText(path));
                if(p==null || p.version!=1 || !ValidPersonal(p)) throw new InvalidDataException();
                RestorePersonal(p);
            } catch(Exception ex) { consentReadFailed=true; Log.Fail("integrations.migration",ex); }
            return;
        }
        LegacyConnectionDefaults();
        int n=0;
        var style=LegacyPrivate(MeterPath,x=>x.Length>=2 && int.TryParse(x[1],out n) && n>=0 && n<gaugeNames.Length);
        if (style.Length>0) dialStyle=n;
        showPublicIp=LegacyPrivate(IpPreference,x=>x.Length==1 && (x[0]=="True" || x[0]=="False")).FirstOrDefault()=="True";
        var place=LegacyPrivate(WeatherFile,x=>x.Length==1 && (x[0]=="off" || x[0]=="auto") || x.Length==4 && x[0]=="city");
        weatherEnabled=place.Length==1 && place[0]=="auto";
        if (place.Length==4)
        {
            double lat,lon;
            if (double.TryParse(place[2],NumberStyles.Float,CultureInfo.InvariantCulture,out lat) &&
                double.TryParse(place[3],NumberStyles.Float,CultureInfo.InvariantCulture,out lon))
            {
                var city=new WeatherPlace { name=place[1],latitude=lat,longitude=lon };
                if (city.Valid()) { fixedPlace=city; weatherEnabled=true; }
            }
        }
        DecodeLimits(LegacyPrivate(LimitPath,x=>x.Length>0 && (x[0]=="0" || x[0]=="1" || x[0]=="2")));
    }
    void SaveConnectionsFile(PersonalPreferences data)
    {
        if(!ValidPersonal(data) || data.version!=3) throw new InvalidDataException();
        var bytes=ProtectedData.Protect(Encoding.UTF8.GetBytes(EncodeJson(data)),Encoding.UTF8.GetBytes(AppId),DataProtectionScope.CurrentUser);
        if(bytes.Length>MaxSettingsBytes) throw new InvalidDataException();
        Directory.CreateDirectory(Home);
        // Do not rotate a previously enabled provider into a fallback file.
        string temp=PersonalFile+"."+Guid.NewGuid().ToString("N")+".new";
        try {
            File.WriteAllBytes(temp,bytes);
            if(LegacyConnections && !File.Exists(PersonalFile+".migrated"))
                File.WriteAllText(PersonalFile+".migrated","2");
            if(File.Exists(PersonalFile)) File.Replace(temp,PersonalFile,null);
            else File.Move(temp,PersonalFile);
        } finally { if(File.Exists(temp)) File.Delete(temp); }
    }
    void PersistPersonal()
    {
        if(consentReadFailed) throw new InvalidDataException();
        var data=PersonalData();
        if (!ValidPersonal(data)) throw new InvalidDataException();
        SaveConnectionsFile(data);
        styleChanged=false;
    }
    partial void MigratePersonal()
    {
        if (LegacyConnections && !consentReadFailed && !File.Exists(PersonalFile)) PersistPersonal();
    }
    partial void SaveCustomSettings()
    {
        if (styleChanged) PersistPersonal();
    }
}

