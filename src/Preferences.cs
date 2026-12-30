using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Xml;
using IOPath = System.IO.Path;

partial class Pulse
{
    // The order here maps legacy numeric slots to stable keys. New keys may be appended.
    static readonly string[] keys = { "cpu","memory","network","gpu","videoMemory","drives","sensors","processes",
        "diskHealth","compute","extension1","extension2","clock","internetQuality","extension3","extension4","extension5" };
    static readonly string[] themes = { "frost","pure","ambient" };
    static readonly string[] rankings = { "cpu","memory","gpu","io" };
    bool powerSaver, oled, autoDim, heatEdges;
    string SettingsPath { get { return IOPath.Combine(Home,"settings.json"); } }
    string LayoutPath { get { return IOPath.Combine(Home,"profile-"+profile+".json"); } }
    const int MaxSettingsBytes = 65536;

    [DataContract]
    sealed class Preferences
    {
        [DataMember(IsRequired=true)] public int version;
        [DataMember(IsRequired=true)] public string activeProfile;
        [DataMember(IsRequired=true)] public bool locked;
        [DataMember(IsRequired=true)] public bool clickThrough;
        [DataMember(IsRequired=true)] public bool snap;
        [DataMember(IsRequired=true)] public bool smoothCharts;
        [DataMember(IsRequired=true)] public bool rememberHistory;
        [DataMember(IsRequired=true)] public bool rememberTraffic;
        [DataMember(EmitDefaultValue=false)] public RuleSettings rules;
        [DataMember(EmitDefaultValue=false)] public bool powerSaver;
        [DataMember(EmitDefaultValue=false)] public bool oled;
        [DataMember(EmitDefaultValue=false)] public bool autoDim;
        [DataMember(EmitDefaultValue=false)] public bool heatEdges;
        [DataMember(EmitDefaultValue=false)] public Dictionary<string,string> extraMeters;
        [DataMember(IsRequired=true)] public bool compact;
        [DataMember(IsRequired=true)] public bool diskAlerts;
        [DataMember(IsRequired=true)] public bool sensors;
        [DataMember(IsRequired=true)] public string rankBy;
        [DataMember(IsRequired=true)] public int accent;
        [DataMember(IsRequired=true)] public Dictionary<string,double> opacity;
        [DataMember(IsRequired=true)] public Dictionary<string,string> meters;
    }
    [DataContract]
    sealed class CardPosition
    {
        [DataMember(IsRequired=true)] public double scale;
        [DataMember(EmitDefaultValue=false)] public Anchor position;
        [DataMember(EmitDefaultValue=false)] public string skin;
        [DataMember(EmitDefaultValue=false)] public int tileSize;
        [DataMember(EmitDefaultValue=false)] public int? glassTransparency;
    }
    [DataContract]
    sealed class ProfileData
    {
        [DataMember(IsRequired=true)] public int version;
        [DataMember(IsRequired=true)] public string theme;
        // Older releases reject unknown theme names. Keep a compatible base on disk.
        [DataMember(EmitDefaultValue=false)] public bool onyx;
        [DataMember(EmitDefaultValue=false)] public string skin;
        [DataMember(EmitDefaultValue=false)] public int boardMode;
        [DataMember(EmitDefaultValue=false)] public int? cardGap;
        [DataMember(EmitDefaultValue=false)] public int? glassTransparency;
        [DataMember(EmitDefaultValue=false)] public int cornerStyle;
        [DataMember(EmitDefaultValue=false)] public int faceStyle;
        [DataMember(IsRequired=true)] public bool showDesktop;
        [DataMember(IsRequired=true)] public bool singleTrayIcon;
        [DataMember(IsRequired=true)] public bool detached;
        [DataMember(IsRequired=true)] public bool quietInGames;
        [DataMember(IsRequired=true)] public bool bitsPerSecond;
        [DataMember(IsRequired=true)] public string[] visible;
        [DataMember(IsRequired=true)] public string[] tray;
        [DataMember(IsRequired=true)] public string[] order;
        [DataMember(IsRequired=true)] public Dictionary<string,CardPosition> cards;
        [DataMember(EmitDefaultValue=false)] public Anchor board;
        [DataMember(EmitDefaultValue=false)] public string adapter;
        [DataMember(EmitDefaultValue=false)] public string[] pins;
    }

    static DataContractJsonSerializer Codec<T>()
    {
        return new DataContractJsonSerializer(typeof(T),new DataContractJsonSerializerSettings {
            UseSimpleDictionaryFormat=true, MaxItemsInObjectGraph=2048
        });
    }
    static string EncodeJson<T>(T value)
    {
        using (var buffer = new MemoryStream())
        {
            using (var writer=JsonReaderWriterFactory.CreateJsonWriter(buffer,Encoding.UTF8,false,true,"  "))
                Codec<T>().WriteObject(writer,value);
            if (buffer.Length>MaxSettingsBytes) throw new InvalidDataException();
            return Encoding.UTF8.GetString(buffer.ToArray());
        }
    }
    static T DecodeJson<T>(string text)
    {
        if (text.Length>MaxSettingsBytes) throw new InvalidDataException();
        var limits=new XmlDictionaryReaderQuotas { MaxDepth=12, MaxStringContentLength=2048, MaxArrayLength=2048 };
        using (var reader=JsonReaderWriterFactory.CreateJsonReader(Encoding.UTF8.GetBytes(text),limits))
            return (T)Codec<T>().ReadObject(reader);
    }
    static bool HasFile(string path) { return File.Exists(path) || File.Exists(path+".bak"); }
    // Never rotate a damaged primary over the last known good copy.
    readonly HashSet<string> recovering = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    T ReadJson<T>(string path,Func<T,bool> valid) where T:class
    {
        foreach (string file in new[]{path,path+".bak"})
        {
            if (!File.Exists(file)) continue;
            try
            {
                if (new FileInfo(file).Length>MaxSettingsBytes) throw new InvalidDataException();
                var data=DecodeJson<T>(File.ReadAllText(file));
                if (data==null || !valid(data)) throw new InvalidDataException();
                if (file!=path)
                {
                    recovering.Add(path);
                    Log.Write("INFO","settings","Recovered JSON from backup");
                }
                return data;
            }
            catch (Exception e) { Log.Fail("settings.json.read",e); }
        }
        return null;
    }
    void WriteJson<T>(string path,T value)
    {
        string text=EncodeJson(value);
        Directory.CreateDirectory(Home);
        if (recovering.Contains(path) && File.Exists(path))
        {
            File.WriteAllText(path+".new",text);
            File.Replace(path+".new",path,path+".invalid");
        }
        else Atomic(path,new[]{text});
        recovering.Remove(path);
        if (!File.Exists(path+".bak")) File.Copy(path,path+".bak");
    }
    bool ValidPreferences(Preferences p)
    {
        return p.version==1 && modes.Contains(p.activeProfile) && rankings.Contains(p.rankBy) &&
            p.accent>=0 && p.accent<=6 && p.opacity!=null && p.opacity.Count<=64 &&
            p.opacity.Values.All(x=>x>=.45 && x<=1) && p.meters!=null &&
            meterIds.All(i=>p.meters.ContainsKey(keys[i]) && designs.Contains(p.meters[keys[i]]));
    }
    Preferences CapturePreferences()
    {
        return new Preferences { version=1,activeProfile=modes[profile],locked=locked,clickThrough=through,
            snap=magnet,smoothCharts=motion,rememberHistory=remember,rememberTraffic=rememberTraffic,
            rules=rules,oled=oled,autoDim=autoDim,heatEdges=heatEdges,
            powerSaver=powerSaver,compact=compact,diskAlerts=diskAlerts,sensors=sensorTile,rankBy=rankings[rank],accent=tintIndex,
            opacity=Enumerable.Range(0,SlotCount).ToDictionary(i=>keys[i],i=>opacity[i]),
            // Supply a familiar fallback for older readers that validate all required meter names.
            extraMeters=meterStyles.Values.Any(v=>v>=4) ? meterIds.Where(i=>meterStyles[i]>=4)
                .ToDictionary(i=>keys[i],i=>designs[meterStyles[i]]) : null,
            meters=meterIds.ToDictionary(i=>keys[i],i=>designs[meterStyles[i]<4?meterStyles[i]:0]) };
    }
    void RestorePreferences(Preferences p)
    {
        profile=Array.IndexOf(modes,p.activeProfile);
        locked=p.locked; through=p.clickThrough; magnet=p.snap; motion=p.smoothCharts;
        remember=p.rememberHistory; rememberTraffic=p.rememberTraffic; compact=p.compact; powerSaver=p.powerSaver;
        diskAlerts=p.diskAlerts; sensorTile=p.sensors; rank=Array.IndexOf(rankings,p.rankBy); tintIndex=p.accent;
        opacity=keys.Select(k=>p.opacity.ContainsKey(k)?p.opacity[k]:1).ToArray();
        rules=RuleSettings.Validate(p.rules);
        oled=p.oled; autoDim=p.autoDim; heatEdges=p.heatEdges;
        meterStyles=meterIds.ToDictionary(i=>i,i=>Array.IndexOf(designs,p.meters[keys[i]]));
        if (p.extraMeters!=null)
            foreach (int id in meterIds)
            {
                string name;
                if (p.extraMeters.TryGetValue(keys[id],out name) && Array.IndexOf(designs,name)>=4)
                    meterStyles[id]=Array.IndexOf(designs,name);
            }
    }
    static bool KnownKeys(string[] items)
    {
        return items!=null && items.Length<=SlotCount && items.All(k=>keys.Contains(k)) &&
            items.Distinct().Count()==items.Length;
    }
    static string SkinName(int index)
    {
        return index<0 ? null : ThemeNames[index].ToLowerInvariant();
    }
    static int SkinIndex(string key)
    {
        if (key==null) return -1;
        for (int i=0;i<ThemeNames.Length;i++)
            if (SkinName(i)==key) return i;
        return -1;
    }
    static bool ValidTransparency(int? value)
    {
        return !value.HasValue || (value.Value>=0 && value.Value<=100);
    }
    static bool ValidSurface(ProfileData p)
    {
        return (p.skin==null || (!p.onyx && p.theme==themes[0] && SkinIndex(p.skin)>OnyxTheme)) &&
            p.boardMode>=0 && p.boardMode<=3 && (p.cardGap==null || (p.cardGap>=8 && p.cardGap<=24)) &&
            ValidTransparency(p.glassTransparency) &&
            p.cornerStyle>=0 && p.cornerStyle<=2 && p.faceStyle>=0 && p.faceStyle<=2;
    }
    bool ValidProfile(ProfileData p)
    {
        return p.version==1 && themes.Contains(p.theme) && (!p.onyx || p.theme==themes[0]) &&
            ValidSurface(p) && KnownKeys(p.visible) && p.visible.Any(k=>
            {
                int id=Array.IndexOf(keys,k);
                return id!=6 && (!Extension(id) || MonitorIndex(id)<monitors.Count);
            }) &&
            KnownKeys(p.tray) && p.tray.All(k=>Array.IndexOf(keys,k)<6) &&
            (p.showDesktop || p.singleTrayIcon || p.tray.Length>0) &&
            KnownKeys(p.order) && p.order.Length>0 && Anchor.Valid(p.board) &&
            (p.adapter==null || (p.adapter.Length<=256 && !p.adapter.Any(char.IsControl))) &&
            (p.pins==null || (p.pins.Length<=26 && p.pins.All(x=>x!=null && x.Length==2 && char.IsLetter(x[0]) && x[1]==':'))) &&
            p.cards!=null && p.cards.All(kv=>keys.Contains(kv.Key) && kv.Value!=null &&
                (kv.Value.skin==null || SkinIndex(kv.Value.skin)>=0) && kv.Value.tileSize>=0 && kv.Value.tileSize<=2 &&
                ValidTransparency(kv.Value.glassTransparency) &&
                kv.Value.scale>=.65 && kv.Value.scale<=1.6 && Anchor.Valid(kv.Value.position));
    }
    static bool Extension(int id) { return id>=10 && MonitorCard(id); }
    ProfileData CaptureProfile(bool portable)
    {
        // Keep private slots out of portable layouts. With no additional devices
        // configured, the local profile still uses the original 14 keys.
        var ids=cardOrder.Where(i=>!Extension(i) || (!portable && CardAvailable(i))).ToArray();
        var visible=ids.Where(i=>i!=6 && CardEnabled(i)).Select(i=>keys[i]).ToArray();
        if (visible.Length==0) visible=new[]{"cpu"};
        return new ProfileData { version=1, theme=boardTheme>=OnyxTheme?themes[0]:themes[boardTheme],onyx=boardTheme==OnyxTheme,
            skin=boardTheme>OnyxTheme?SkinName(boardTheme):null, boardMode=boardMode, cardGap=cardGap==14?(int?)null:cardGap,
            glassTransparency=glassTransparency==DefaultGlass?(int?)null:glassTransparency,
            cornerStyle=cornerStyle,faceStyle=faceStyle,showDesktop=desktop,singleTrayIcon=unified,
            detached=free,quietInGames=autoGame,bitsPerSecond=bits,
            board=portable?null:(missingBoard??boardAnchor),adapter=portable?null:adapter,
            pins=portable?null:pinned.Where(x=>!string.IsNullOrEmpty(x)).ToArray(),
            visible=visible,tray=Enumerable.Range(0,6).Where(i=>(tray&(1<<i))!=0).Select(i=>keys[i]).ToArray(),
            order=ids.Select(i=>keys[i]).ToArray(),
            cards=ids.ToDictionary(i=>keys[i],i=>new CardPosition {
                skin=SkinName(cardThemes[i]), tileSize=tileSizes[i],
                glassTransparency=cardTransparency[i]<0?(int?)null:cardTransparency[i],
                scale=scale[i], position=portable?Anchor.Portable(positions[i]):(missingTiles[i]??positions[i]) }) };
    }
    void RestoreProfile(ProfileData p,bool importing)
    {
        int nextMask=0,nextMonitors=0,nextTray=0;
        bool nextTop=p.visible.Contains(keys[7]);
        foreach (string key in p.visible)
        {
            int id=Array.IndexOf(keys,key);
            if (id<6) nextMask|=1<<id;
            else if (id==ClockId) nextMask|=ClockMask;
            else if (id==QualityId && (!importing || (mask&QualityMask)!=0)) nextMask|=QualityMask;
            else if (MonitorCard(id) && CardAvailable(id) && (!importing || !Extension(id)))
                nextMonitors|=1<<MonitorIndex(id);
        }
        if (importing) nextMonitors|=monitorMask & ~3;
        if (nextMask==0 && nextMonitors==0 && !nextTop)
        {
            // A local profile can outlive its only configured device.
            if (importing) throw new InvalidDataException();
            nextMask=1;
        }
        foreach (string k in p.tray) nextTray|=1<<Array.IndexOf(keys,k);
        expandedMeter=-1; previewAnchor=null;
        mask=nextMask; tray=nextTray; monitorMask=nextMonitors; top=nextTop;
        theme=p.skin!=null?SkinIndex(p.skin):p.onyx?OnyxTheme:Array.IndexOf(themes,p.theme);
        boardMode=p.boardMode; cardGap=p.cardGap??14; cornerStyle=p.cornerStyle; faceStyle=p.faceStyle;
        glassTransparency=p.glassTransparency??DefaultGlass;
        bits=p.bitsPerSecond; free=p.detached;
        unified=p.singleTrayIcon; desktop=importing || p.showDesktop; autoGame=p.quietInGames;
        if (!importing)
        {
            missingBoard=null;
            boardAnchor=p.board;
            adapter=string.IsNullOrEmpty(p.adapter)?"Auto":p.adapter;
            pinned=p.pins??new string[0];
        }
        cardOrder=p.order.Select(k=>Array.IndexOf(keys,k)).Concat(DefaultOrder).Distinct().ToArray();
        for (int i=0;i<SlotCount;i++)
        {
            if (importing && Extension(i)) continue;
            CardPosition card;
            if (!CardAvailable(i) || !p.cards.TryGetValue(keys[i],out card)) card=new CardPosition { scale=1 };
            missingTiles[i]=null;
            cardThemes[i]=SkinIndex(card.skin);
            cardTransparency[i]=card.glassTransparency??-1;
            tileSizes[i]=card.tileSize;
            scale[i]=card.scale;
            positions[i]=importing?Anchor.Portable(card.position):card.position;
        }
    }

    void InitializeSettings()
    {
        bool legacy=!HasFile(SettingsPath);
        var saved=ReadJson<Preferences>(SettingsPath,ValidPreferences);
        if (saved!=null) RestorePreferences(saved);
        else
        {
            meterStyles=meterIds.ToDictionary(i=>i,i=>Edition==""?0:1);
            if (legacy && !test)
            {
                try
                {
                    int activeIndex;
                    string file=IOPath.Combine(Home,"current.txt");
                    if (File.Exists(file) && int.TryParse(File.ReadAllText(file),out activeIndex) &&
                        activeIndex>=0 && activeIndex<modes.Length) profile=activeIndex;
                }
                catch (Exception e) { Log.Fail("settings.legacy",e); }
                meterStyles=ReadMeterStyles();
                ReadAlertChoice();
                LoadOptions();
            }
        }
        if (!test) LoadPrefs();
        if (through && tray==0) unified=true;
        if (rememberTraffic) LoadTraffic();
        if (remember) LoadHistory();
    }
    bool LoadPrefs()
    {
        if (HasFile(LayoutPath))
        {
            var data=ReadJson<ProfileData>(LayoutPath,ValidProfile);
            if (data==null) return false;
            RestoreProfile(data,false);
            return true;
        }
        var old=ReadLegacyProfile(ProfileFile(profile));
        if (old==null) return false;
        RestoreProfile(old,false);
        return true;
    }
    partial void MigratePersonal();
    void MigrateSettings()
    {
        if (test) return;
        try
        {
            if (!File.Exists(LayoutPath) || recovering.Contains(LayoutPath)) WriteJson(LayoutPath,CaptureProfile(false));
            // Migrate existing inactive profiles without activating them or starting any of their monitors.
            for (int n=0;n<modes.Length;n++)
            {
                if (n==profile) continue;
                string legacy=ProfileFile(n), destination=IOPath.ChangeExtension(legacy,".json");
                if (HasFile(destination) || !HasFile(legacy)) continue;
                var saved=ReadLegacyProfile(legacy);
                if (saved!=null) WriteJson(destination,saved);
            }
            if (!File.Exists(SettingsPath) || recovering.Contains(SettingsPath)) WriteJson(SettingsPath,CapturePreferences());
            MigratePersonal();
        }
        catch (Exception e) { Log.Fail("settings.migrate",e); }
    }
    void CheckPreferences()
    {
        var saved=CapturePreferences();
        var layout=CaptureProfile(false);
        CheckRemoteLayoutMigration(layout);
        CheckSurfaceSettings(layout);
        CheckSurfaceDraft();
        var round=DecodeJson<Preferences>(EncodeJson(saved));
        if (!ValidPreferences(round) || !ValidProfile(DecodeJson<ProfileData>(EncodeJson(layout))))
            throw new InvalidDataException("Named settings");
        theme=OnyxTheme;
        var dark=DecodeJson<ProfileData>(EncodeJson(CaptureProfile(true)));
        if (!ValidProfile(dark) || !dark.onyx || dark.theme!="frost")
            throw new InvalidDataException("Onyx downgrade fallback");
        RestoreProfile(layout,false);
        RestoreProfile(dark,true);
        if (!Onyx) throw new InvalidDataException("Onyx portable round trip");
        dark.theme="pure";
        if (ValidProfile(dark)) throw new InvalidDataException("Conflicting themes");
        RestoreProfile(layout,false);
        round.powerSaver=true;
        if (!DecodeJson<Preferences>(EncodeJson(round)).powerSaver)
            throw new InvalidDataException("Power saver round trip");
        try
        {
            oled=autoDim=heatEdges=true;
            meterStyles[0]=4; meterStyles[1]=5;
            var expanded=DecodeJson<Preferences>(EncodeJson(CapturePreferences()));
            if (!ValidPreferences(expanded) || expanded.meters["cpu"]!=designs[0])
                throw new InvalidDataException("Missing fallback for new meters");
            RestorePreferences(expanded);
            if (!oled || !autoDim || !heatEdges || meterStyles[0]!=4 || meterStyles[1]!=5)
                throw new InvalidDataException("New meter settings");
            expanded.extraMeters["cpu"]="invalid";
            RestorePreferences(expanded);
            if (meterStyles[0]!=0 || meterStyles[1]!=5) throw new InvalidDataException("Meter fallback");
            Console.WriteLine("Additional meter styles, display effects and fallback passed");
        }
        finally { RestorePreferences(saved); }
        CheckRules();
        CheckHistoryGaps();
        round.opacity["cpu"]=2;
        if (ValidPreferences(round)) throw new InvalidDataException("Invalid opacity");
        var portable=DecodeJson<ProfileData>(EncodeJson(CaptureProfile(true)));
        if (portable.pins!=null || portable.board!=null || portable.adapter!=null ||
            portable.cards.ContainsKey(keys[10]) || portable.cards.Values.Any(x=>x.position!=null && x.position.display!=null))
            throw new InvalidDataException("Export contains local data");
        mask=1; monitorMask=0;
        portable.visible=new[]{"cpu","internetQuality","extension1","extension2","extension3","extension4","extension5"};
        RestoreProfile(portable,true);
        if (mask!=1 || monitorMask!=0) throw new InvalidDataException("Imported external sources");
        RestoreProfile(layout,false);
        var path=IOPath.Combine(Home,"check-json.json");
        WriteJson(path,saved);
        File.WriteAllText(path,"{");
        if (ReadJson<Preferences>(path,ValidPreferences)==null) throw new InvalidDataException("JSON recovery");
        WriteJson(path,saved);
        if (!ValidPreferences(DecodeJson<Preferences>(File.ReadAllText(path+".bak"))))
            throw new InvalidDataException("Lost backup");
        Console.WriteLine("Named JSON, validation, recovery, portable layout and integration boundary passed");
    }
    void CheckRemoteLayoutMigration(ProfileData prior)
    {
        try
        {
            var old=DecodeJson<ProfileData>(EncodeJson(prior));
            var order=InsertCard(DefaultOrder,10,ClockId,false);
            old.order=order.Take(14).Select(i=>keys[i]).ToArray();
            old.visible=new[]{"clock","internetQuality","extension1","extension2"};
            old.cards=old.cards.Where(kv=>old.order.Contains(kv.Key)).ToDictionary(kv=>kv.Key,kv=>kv.Value);
            old.cards["extension1"]=new CardPosition { scale=1.25, skin=SkinName(4), tileSize=2, glassTransparency=38 };
            if (!ValidProfile(old)) throw new InvalidDataException("Legacy 14-slot profile");
            RestoreProfile(old,false);
            if (!cardOrder.SequenceEqual(order) || mask!=(ClockMask|QualityMask) || monitorMask!=12 ||
                scale[10]!=1.25 || cardThemes[10]!=4 || tileSizes[10]!=2 || cardTransparency[10]!=38 ||
                Enumerable.Range(14,3).Any(i=>CardEnabled(i) || scale[i]!=1 || cardThemes[i]!=-1))
                throw new InvalidDataException("Remote layout migration");
            for (int i=0;i<monitors.Count;i++)
                if (!MonitorCard(MonitorId(i)) || MonitorIndex(MonitorId(i))!=i)
                    throw new InvalidDataException("Remote monitor mapping");
            monitorMask|=1<<6;
            cardOrder=InsertCard(order,16,10,false);
            cardThemes[16]=5; tileSizes[16]=1;
            var local=DecodeJson<ProfileData>(EncodeJson(CaptureProfile(false)));
            if (!ValidProfile(local) || local.visible.First()!="extension5")
                throw new InvalidDataException("Remote card missing");
            RestoreProfile(old,false);
            RestoreProfile(local,false);
            if (cardOrder[0]!=16 || monitorMask!=76 || cardThemes[16]!=5 || tileSizes[16]!=1 ||
                cardThemes[10]!=4 || tileSizes[10]!=2 || cardTransparency[10]!=38)
                throw new InvalidDataException("Remote mask or material lost");
            var shared=CaptureProfile(true);
            if (shared.cards.Keys.Concat(shared.order).Concat(shared.visible).Any(k=>k.StartsWith("extension")))
                throw new InvalidDataException("Remote cards exported");
            RestoreProfile(shared,true);
            if (monitorMask!=76 || cardThemes[16]!=5 || tileSizes[16]!=1)
                throw new InvalidDataException("Imported layout overrode remote devices");
            Console.WriteLine("Remote card mappings, 14-slot upgrade, appearance, visibility and export isolation passed");
        }
        finally { RestoreProfile(prior,false); }
    }
    void CheckSurfaceSettings(ProfileData prior)
    {
        int privateStyle=cardThemes[10],privateSize=tileSizes[10],privateGlass=cardTransparency[10];
        try
        {
            for (int index=4;index<ThemeNames.Length;index++)
            {
                theme=index; boardMode=index-4; cardGap=index==4?8:24;
                cornerStyle=1; faceStyle=2; cardThemes[0]=index-1; tileSizes[0]=1;
                cardThemes[10]=1; tileSizes[10]=2;
                glassTransparency=index==4?0:100; cardTransparency[0]=100-glassTransparency; cardTransparency[10]=26;
                WithSkin(0,()=>{
                    if (CaptureProfile(true).skin!=SkinName(index)) throw new InvalidDataException("Board skin lost during draw");
                });
                var item=DecodeJson<ProfileData>(EncodeJson(CaptureProfile(true)));
                if (!ValidProfile(item) || item.theme!="frost" || item.onyx || item.skin!=SkinName(index) ||
                    item.cards.ContainsKey(keys[10])) throw new InvalidDataException("Skin fallback or private export");
                theme=1; cardGap=14; boardMode=cornerStyle=faceStyle=tileSizes[0]=0; cardThemes[0]=-1;
                glassTransparency=DefaultGlass; cardTransparency[0]=-1;
                RestoreProfile(item,true);
                if (glassTransparency!=(index==4?0:100) || cardTransparency[0]!=100-glassTransparency ||
                    cardTransparency[10]!=26) throw new InvalidDataException("Glass percentage round trip");
                if (theme!=index || boardMode!=index-4 || cardGap!=(index==4?8:24) || cornerStyle!=1 ||
                    faceStyle!=2 || tileSizes[0]!=1 || cardThemes[0]!=index-1 ||
                    cardThemes[10]!=1 || tileSizes[10]!=2) throw new InvalidDataException("Surface round trip");
                item.onyx=true;
                if (ValidProfile(item)) throw new InvalidDataException("Conflicting skin");
                item.onyx=false; item.skin="unknown";
                if (ValidProfile(item)) throw new InvalidDataException("Unknown skin");
                item.skin=null; item.cards[keys[0]].skin="unknown";
                if (ValidProfile(item)) throw new InvalidDataException("Unknown card skin");
                item.cards[keys[0]].skin=null; item.cards[keys[0]].tileSize=3;
                if (ValidProfile(item)) throw new InvalidDataException("Tile size");
                item.cards[keys[0]].tileSize=0; item.boardMode=-1;
                if (ValidProfile(item)) throw new InvalidDataException("Layout range");
                item.boardMode=0; item.cardGap=25;
                if (ValidProfile(item)) throw new InvalidDataException("Spacing range");
                item.cardGap=null; item.cornerStyle=item.faceStyle=0;
                item.glassTransparency=-1;
                if (ValidProfile(item)) throw new InvalidDataException("Negative glass percentage");
                item.glassTransparency=null; item.cards[keys[0]].glassTransparency=101;
                if (ValidProfile(item)) throw new InvalidDataException("Glass percentage overflow");
                item.cards[keys[0]].glassTransparency=null;
                RestoreProfile(DecodeJson<ProfileData>(EncodeJson(item)),true);
                if (glassTransparency!=DefaultGlass || cardTransparency[0]!=-1)
                    throw new InvalidDataException("Missing glass defaults");
                if (theme!=0 || cardThemes[0]!=-1 || tileSizes[0]!=0 || cardGap!=14 || faceStyle!=0 || cornerStyle!=0)
                    throw new InvalidDataException("Old profile defaults");
            }
            Console.WriteLine("Material overrides, board modes, legacy defaults, validation and private export passed");
        }
        finally { RestoreProfile(prior,false); cardThemes[10]=privateStyle; tileSizes[10]=privateSize; cardTransparency[10]=privateGlass; }
    }
}
