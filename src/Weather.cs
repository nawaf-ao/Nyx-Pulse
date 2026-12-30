using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using F = System.Windows.Forms;
using S = System.Windows.Shapes;

partial class Pulse
{
    sealed class WeatherPlace
    {
        public string name { get; set; }
        public string city { get; set; }
        public string admin1 { get; set; }
        public string country_code { get; set; }
        public bool? success { get; set; }
        public double? latitude { get; set; }
        public double? longitude { get; set; }
        public string Title { get { return name ?? city; } }
        public bool Valid()
        {
            return success != false && !string.IsNullOrWhiteSpace(Title) && Title.Length <= 100 &&
                !Title.Any(char.IsControl) && latitude >= -90 && latitude <= 90 && longitude >= -180 && longitude <= 180;
        }
        public override string ToString()
        {
            return string.Join(", ", new[] { Title, admin1, country_code }.Where(x=>!string.IsNullOrEmpty(x)).Distinct());
        }
    }
    sealed class Places { public WeatherPlace[] results { get; set; } }
    sealed class Conditions
    {
        public long? time { get; set; }
        public double? temperature_2m { get; set; }
        public double? apparent_temperature { get; set; }
        public double? wind_speed_10m { get; set; }
        public int? relative_humidity_2m { get; set; }
        public int? weather_code { get; set; }
        public int? is_day { get; set; }
        public bool Valid(long now)
        {
            return time >= now-3600 && time <= now+900 && temperature_2m >= -100 && temperature_2m <= 70 &&
                weather_code >= 0 && weather_code <= 99 && (is_day == 0 || is_day == 1);
        }
    }
    sealed class Outlook
    {
        public long[] time { get; set; }
        public double?[] temperature_2m { get; set; }
        public double?[] temperature_2m_min { get; set; }
        public double?[] temperature_2m_max { get; set; }
        public int?[] weather_code { get; set; }
        public int?[] is_day { get; set; }
        public int?[] precipitation_probability { get; set; }
        public int?[] precipitation_probability_max { get; set; }
    }
    sealed class Forecast
    {
        public Conditions current { get; set; }
        public Outlook hourly { get; set; }
        public Outlook daily { get; set; }
        public int utc_offset_seconds { get; set; }
    }
    sealed class WeatherSlot
    {
        public DateTime time;
        public double low, high;
        public int code, rain;
        public bool day;
    }
    static T? Field<T>(T?[] values,int i) where T:struct
    {
        return values!=null && i<values.Length ? values[i] : null;
    }
    static WeatherSlot[] WeatherSlots(Outlook data,bool daily,long now,int offset)
    {
        var slots=new List<WeatherSlot>();
        if (data==null || data.time==null || offset < -43200 || offset > 50400) return slots.ToArray();
        var local=DateTimeOffset.FromUnixTimeSeconds(now+offset).UtcDateTime;
        for (int i=0;i<data.time.Length && slots.Count<(daily?5:6);i++)
        {
            long at=data.time[i];
            if (at<now-90000 || at>now+6*86400 || (!daily && (at<=now || at>now+7*3600))) continue;
            var time=DateTimeOffset.FromUnixTimeSeconds(at+offset).UtcDateTime;
            if (daily && (time.Date<local.Date || time.Date>=local.Date.AddDays(5))) continue;
            if (slots.Count>0 && time<=slots.Last().time) continue;
            var low=Field(daily?data.temperature_2m_min:data.temperature_2m,i);
            var high=daily?Field(data.temperature_2m_max,i):low;
            var code=Field(data.weather_code,i);
            if (!(low>=-100 && high<=70 && low<=high && code>=0 && code<=99)) continue;
            int rain=Field(daily?data.precipitation_probability_max:data.precipitation_probability,i)??-1;
            slots.Add(new WeatherSlot { time=time, low=low.Value, high=high.Value, code=code.Value,
                rain=rain>=0 && rain<=100?rain:-1, day=daily || Field(data.is_day,i)==1 });
        }
        return slots.ToArray();
    }
    sealed class WeatherReading
    {
        public WeatherPlace place;
        public Conditions current;
        public WeatherSlot[] hours=new WeatherSlot[0], days=new WeatherSlot[0];
    }
    static string Coordinate(double value) { return value.ToString("0.00",CultureInfo.InvariantCulture); }
    static T WeatherJson<T>(string url)
    {
        ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
        var req = WebRequest.CreateHttp(url);
        req.Timeout = req.ReadWriteTimeout = 7000;
        req.AllowAutoRedirect = false;
        req.KeepAlive = false;
        req.UseDefaultCredentials=false;
        req.CachePolicy = new System.Net.Cache.RequestCachePolicy(System.Net.Cache.RequestCacheLevel.NoCacheNoStore);
        const int limit = 32768;
        using (var response = (HttpWebResponse)req.GetResponse())
        {
            if (response.StatusCode != HttpStatusCode.OK || response.ContentLength > limit) throw new InvalidDataException();
            using (var input = response.GetResponseStream())
            {
                byte[] data = new byte[limit+1];
                int count = 0;
                while (count < data.Length)
                {
                    int n = input.Read(data,count,data.Length-count);
                    if (n == 0) break;
                    count += n;
                }
                if (count > limit) throw new InvalidDataException();
                return new JavaScriptSerializer { MaxJsonLength=limit, RecursionLimit=16 }.Deserialize<T>(Encoding.UTF8.GetString(data,0,count));
            }
        }
    }
    static WeatherPlace[] FindWeatherPlaces(string query)
    {
        var list = WeatherJson<Places>("https://geocoding-api.open-meteo.com/v1/search?count=8&language=en&name="+Uri.EscapeDataString(query));
        return list == null || list.results == null ? new WeatherPlace[0] : list.results.Where(p=>p!=null && p.Valid()).ToArray();
    }
    static WeatherReading FetchWeather(WeatherPlace place)
    {
        if (place == null)
            place = WeatherJson<WeatherPlace>("https://ipwho.is/?fields=success,city,country_code,latitude,longitude");
        if (place == null || !place.Valid()) return null;
        string url = "https://api.open-meteo.com/v1/forecast?latitude=" + Coordinate(place.latitude.Value) +
            "&longitude=" + Coordinate(place.longitude.Value) +
            "&current=temperature_2m,apparent_temperature,relative_humidity_2m,weather_code,is_day,wind_speed_10m" +
            "&hourly=temperature_2m,weather_code,is_day,precipitation_probability" +
            "&daily=temperature_2m_min,temperature_2m_max,weather_code,precipitation_probability_max" +
            "&timezone=auto&forecast_days=5&temperature_unit=celsius&wind_speed_unit=kmh&timeformat=unixtime";
        var result = WeatherJson<Forecast>(url);
        if (result == null || result.current == null || !result.current.Valid(UnixNow())) return null;
        long now=UnixNow();
        return new WeatherReading { place=place, current=result.current,
            hours=WeatherSlots(result.hourly,false,now,result.utc_offset_seconds),
            days=WeatherSlots(result.daily,true,now,result.utc_offset_seconds) };
    }
    bool weatherEnabled, weatherBusy, weatherFailed;
    DateTime autoWeatherFloor;
    int weatherGeneration;
    DateTime weatherDue, lastWeatherTick, locationDue;
    WeatherPlace fixedPlace;
    WeatherReading weather;
    Func<WeatherPlace,WeatherReading> weatherReader;
    F.ToolStripMenuItem weatherAuto, weatherCity, weatherOff, weatherRefresh;
    Window cityPicker;
    string WeatherFile { get { return System.IO.Path.Combine(Home,"clock-weather.txt"); } }

    void ResetWeather()
    {
        weatherGeneration++;
        weather = null;
        weatherFailed = false;
        weatherDue = locationDue = DateTime.MinValue;
    }
    void UpdateWeather()
    {
        if (!weatherEnabled || (forecastWindow==null && (!desktop || quiet || InFocus || (mask & ClockMask)==0)) || weatherReader == null) return;
        DateTime now = DateTime.UtcNow;
        if (now < lastWeatherTick || (now-lastWeatherTick).TotalMinutes > 20)
            ResetWeather();
        lastWeatherTick = now;
        if (weather != null && !weather.current.Valid(UnixNow())) weather = null;
        if (weatherBusy || now < weatherDue) return;
        var location = fixedPlace ?? (weather != null && now < locationDue ? weather.place : null);
        if(location==null)
        {
            if(now<autoWeatherFloor && autoWeatherFloor-now<=TimeSpan.FromMinutes(1)) return;
            autoWeatherFloor=now.AddMinutes(1);
        }
        int generation = weatherGeneration;
        weatherBusy = true;
        weatherRefresh.Enabled = false;
        Task.Run(() =>
        {
            WeatherReading fresh = null;
            try
            {
                fresh = weatherReader(location);
                if (fresh == null) Log.Fail("weather", "Unrecognized reply");
                else Log.Ok("weather");
            }
            catch (Exception e) { Log.Fail("weather", e); }
            if (Dispatcher.HasShutdownStarted) return;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                weatherBusy = false;
                weatherRefresh.Enabled = weatherEnabled;
                if (generation != weatherGeneration) return;
                weatherFailed = fresh == null;
                weatherDue = DateTime.UtcNow.AddMinutes(weatherFailed ? 2 : 15);
                if (fresh != null)
                {
                    weather = fresh;
                    if (location == null) locationDue = DateTime.UtcNow.AddHours(6);
                }
            }));
        });
    }
    void WeatherChoices()
    {
        weatherOff.Checked = !weatherEnabled;
        weatherAuto.Checked = weatherEnabled && fixedPlace == null;
        weatherCity.Checked = weatherEnabled && fixedPlace != null;
        weatherCity.Text = fixedPlace == null ? "Choose city…" : "Change city…  ("+fixedPlace.Title.Replace("&","&&")+")";
        weatherRefresh.Enabled = weatherEnabled && !weatherBusy;
    }
    void SelectWeather(bool enabled, WeatherPlace city)
    {
        if (forecastWindow!=null) forecastWindow.Close();
        weatherEnabled = enabled;
        fixedPlace = city;
        ResetWeather();
        WeatherChoices();
        if (!test)
        {
            try { PersistPersonal(); }
            catch (Exception) { MessageBox.Show("The weather setting could not be saved."); }
        }
        Layout();
        ShowLayout();
    }
    void InitWeather()
    {
        if (!test) weatherReader = FetchWeather;
        var group = new F.ToolStripMenuItem("Clock weather");
        var show = new F.ToolStripMenuItem("Hourly and five-day forecast…");
        show.Click += (s,e) => ShowForecast();
        group.DropDownOpening += (s,e) => show.Enabled = weatherEnabled;
        group.DropDownItems.Add(show);
        group.DropDownItems.Add(new F.ToolStripSeparator());
        weatherAuto = new F.ToolStripMenuItem("Automatic location by IP");
        weatherCity = new F.ToolStripMenuItem("Choose city…");
        weatherOff = new F.ToolStripMenuItem("Off");
        weatherRefresh = new F.ToolStripMenuItem("Refresh now");
        weatherAuto.Click += (s,e) => SelectWeather(true,null);
        weatherCity.Click += (s,e) => ChooseWeatherCity();
        weatherOff.Click += (s,e) => SelectWeather(false,null);
        weatherRefresh.Click += (s,e) =>
        {
            weatherDue = locationDue = DateTime.MinValue;
            UpdateWeather();
        };
        group.DropDownItems.AddRange(new F.ToolStripItem[] {
            weatherAuto,weatherCity,weatherOff,new F.ToolStripSeparator(),weatherRefresh });
        menu.Items.Add(group);
        WeatherChoices();
    }
    void ChooseWeatherCity() { PickWeatherCity(city=>SelectWeather(true,city)); }
    void PickWeatherCity(Action<WeatherPlace> chosen)
    {
        if(cityPicker!=null) cityPicker.Close();
        var c = new Canvas();
        var dialog = Panel(432,365,c);
        cityPicker = dialog;
        if(settingsWindow!=null) dialog.Owner=settingsWindow;
        dialog.Closed += (s,e) => cityPicker=null;
        Txt(c,"Weather location",20,16,20,true);
        Txt(c,"Search by city name using Open-Meteo.",20,49,13);
        var text = new TextBox { Width=278, Height=32, Padding=new Thickness(6), MaxLength=80 };
        var results = new ListBox { Width=390, Height=134, FontSize=15 };
        var status = Txt(c,"",20,267,13);
        var apply = Btn("Use city", () =>
        {
            var city = results.SelectedItem as WeatherPlace;
            if (city == null) return;
            dialog.Close();
            chosen(city);
        });
        apply.IsEnabled=false;
        results.SelectionChanged += (s,e) => apply.IsEnabled=results.SelectedItem!=null;
        Button search = null;
        search = Btn("Search", async () =>
        {
            var query = text.Text.Trim();
            if(test) return;
            if (query.Length<2) { status.Text="Enter at least two letters."; return; }
            search.IsEnabled=text.IsEnabled=false;
            results.ItemsSource=null;
            status.Text="Looking up cities…";
            try
            {
                var found=await Task.Run(()=>FindWeatherPlaces(query));
                if (!dialog.IsVisible) return;
                results.ItemsSource=found;
                status.Text=found.Length==0?"No matches. Try a nearby city.":"Choose a result to pin the weather location.";
            }
            catch (Exception) { status.Text="Search unavailable. Please try again."; }
            finally { search.IsEnabled=text.IsEnabled=true; }
        });
        search.IsDefault=true;
        Add(c,text,20,83);
        Add(c,search,311,79);
        Add(c,results,20,126);
        Add(c,Btn("Cancel",dialog.Close),225,300);
        Add(c,apply,313,300);
        dialog.Show();
        text.Focus();
    }
    static string WeatherLabel(int code, bool day)
    {
        switch(code)
        {
            case 0: return day ? "Sunny" : "Clear";
            case 1: return day ? "Mostly sunny" : "Mostly clear";
            case 2: return "Partly cloudy";
            case 3: return "Overcast";
            case 45: case 48: return "Fog";
            case 51: case 53: case 55: return "Drizzle";
            case 56: case 57: return "Freezing drizzle";
            case 61: return "Light rain";
            case 63: return "Rain";
            case 65: return "Heavy rain";
            case 66: case 67: return "Freezing rain";
            case 71: case 73: case 75: case 77: return "Snow";
            case 80: case 81: case 82: return "Showers";
            case 85: case 86: return "Snow showers";
            case 95: case 97: return "Thunderstorms";
            case 96: case 99: return "Storms with hail";
            default: return "Conditions unknown";
        }
    }
    void WeatherIcon(Canvas icon, int code, bool day)
    {
        icon.Children.Clear();
        Brush sun = Onyx ? OnyxWarn : B(theme==1 ? "#D58209" : "#FFCF63");
        Brush cloud = B(theme==1 ? "#6984A1" : "#D3E3F7");
        Brush sky = Onyx ? OnyxBlue : B(theme==1 ? "#227DC1" : "#8FD9FF");
        Action<string,Brush> fill = (path,color) => Add(icon,new S.Path { Data=Geometry.Parse(path), Fill=color },0,0);
        Action<string,Brush> stroke = (path,color) => Add(icon,new S.Path { Data=Geometry.Parse(path), Stroke=color,
            StrokeThickness=2, StrokeStartLineCap=PenLineCap.Round, StrokeEndLineCap=PenLineCap.Round },0,0);
        if (code < 0)
        {
            stroke("M3 22 A19 19 0 1 0 41 22 A19 19 0 1 0 3 22 M14 22 H15 M22 22 H23 M30 22 H31",cloud);
            return;
        }
        if (code <= 2)
        {
            if (day)
            {
                Add(icon,new S.Ellipse { Width=23,Height=23,Fill=sun },10.5,10.5);
                stroke("M22 2 V6 M22 38 V42 M2 22 H6 M38 22 H42 M8 8 L11 11 M33 33 L36 36 M8 36 L11 33 M33 11 L36 8",sun);
            }
            else
            {
                fill("M24 3 C6 3 -2 25 13 37 C24 46 39 37 41 26 C24 34 13 15 24 3 Z",cloud);
                fill("M33 3 L35 9 41 11 35 13 33 19 31 13 25 11 31 9 Z M24 18 L25 21 28 22 25 23 24 26 23 23 20 22 23 21 Z",sun);
            }
        }
        if (code==0) return;
        if (code==45 || code==48)
        {
            stroke("M7 10 H34 M3 18 H40 M8 26 H36 M4 34 H29",cloud);
            return;
        }
        var puff = new S.Path { Data=Geometry.Parse("M11 29 A9 9 0 0 1 10 11 A13 13 0 0 1 35 14 A7.5 7.5 0 0 1 35 29 Z"),
            Fill=cloud, Stroke=B(theme==1 ? "#FFFFFF" : "#526789"), StrokeThickness=1 };
        if (code<=2) puff.RenderTransform=new ScaleTransform(.79,.79);
        Add(icon,puff,code<=2?9:0,code<=2?17:code==3?6:0);
        if (code>=95) fill("M21 21 L31 21 23 30 29 30 15 44 19 33 14 33 Z",sun);
        else if ((code>=71 && code<=77) || code==85 || code==86)
            stroke("M12 34 V40 M9 37 H15 M22 36 V42 M19 39 H25 M32 34 V40 M29 37 H35",cloud);
        else if (code>=51) stroke("M13 33 L10 39 M24 33 L20 42 M35 33 L32 39",sky);
    }
    static string Degrees(double n)
    {
        return Math.Round(n,MidpointRounding.AwayFromZero).ToString("0",CultureInfo.InvariantCulture)+"°C";
    }
    Window forecastWindow;
    partial void ClockClick(Point point, ref bool handled)
    {
        if (!weatherEnabled || point.X<220) return;
        handled=true;
        ShowForecast();
    }
    void ShowForecast()
    {
        if (forecastWindow!=null) { forecastWindow.Activate(); return; }
        var c = new Canvas { Width=500, Height=587 };
        var w = Panel(527,Math.Min(595,PointerScreen().height-26),
            new ScrollViewer { Content=c,VerticalScrollBarVisibility=ScrollBarVisibility.Auto });
        forecastWindow=w;
        w.WindowStartupLocation=WindowStartupLocation.CenterScreen;
        var refresh = new System.Windows.Threading.DispatcherTimer { Interval=TimeSpan.FromSeconds(2) };
        WeatherReading shown=null;
        bool painted=false,failed=false;
        Action paint = () =>
        {
            UpdateWeather();
            if (painted && shown==weather && failed==weatherFailed) return;
            shown=weather;
            failed=weatherFailed;
            painted=true;
            WeatherPanel(c,shown,failed);
            Add(c,Btn("Close",w.Close),418,13);
        };
        refresh.Tick+=(s,e)=>paint();
        w.Closed+=(s,e)=>{ refresh.Stop(); forecastWindow=null; };
        paint();
        w.Show();
        refresh.Start();
    }
    void WeatherPanel(Canvas c,WeatherReading data,bool cached)
    {
        c.Children.Clear();
        Brush accent=Accent(ClockId);
        MeterText(c,data==null?"Weather forecast":data.place.Title,22,14,376,23,ink,true,TextAlignment.Left);
        if (data==null)
        {
            Txt(c,cached?"Weather unavailable. Retrying automatically.":"Checking the forecast…",23,62,14);
            return;
        }
        var current=data.current;
        string summary=Degrees(current.temperature_2m.Value)+"   ·   "+WeatherLabel(current.weather_code.Value,current.is_day==1);
        MeterText(c,(cached?"Cached   ·   ":"Now   ·   ")+summary,23,49,452,14,accent,true,TextAlignment.Left);
        Txt(c,"Next six hours",23,90,15,true);
        MeterText(c,"Local time in this city",222,92,255,12,ink,false,TextAlignment.Right,.7);
        int i=0;
        foreach (var h in data.hours)
        {
            double x=22+i++*77;
            Add(c,new Border { Width=70,Height=123,Background=accent,Opacity=.10,CornerRadius=new CornerRadius(13) },x,120);
            MeterText(c,h.time.ToString(regionalTime.Contains("h")?"h tt":"HH:mm"),x,130,70,12,ink,true);
            var icon=new Canvas { RenderTransform=new ScaleTransform(.73,.73), Width=44,Height=44 };
            WeatherIcon(icon,h.code,h.day);
            icon.ToolTip=WeatherLabel(h.code,h.day);
            Add(c,icon,x+19,152);
            MeterText(c,Degrees(h.high),x,189,70,16,ink,true);
            MeterText(c,h.rain<0?"—":h.rain+"%",x,215,70,12,accent,true);
        }
        if (i==0) Txt(c,"Hourly forecast unavailable",23,157,14);
        Txt(c,"Five days",23,269,15,true);
        Txt(c,"Precip.",273,272,12).Opacity=.7;
        Txt(c,"Low      /      High",368,272,12).Opacity=.7;
        i=0;
        foreach (var day in data.days)
        {
            double y=305+i++*45;
            GaugeLine(c,new Point(23,y-5),new Point(477,y-5),ink,1,.1);
            Txt(c,day.time.ToString("ddd d"),23,y+6,14,true);
            var icon=new Canvas { RenderTransform=new ScaleTransform(.65,.65) };
            WeatherIcon(icon,day.code,true);
            Add(c,icon,86,y+1);
            MeterText(c,WeatherLabel(day.code,true),127,y+6,140,13,ink,false,TextAlignment.Left);
            MeterText(c,day.rain<0?"—":day.rain+"%",264,y+6,58,13,accent,true);
            MeterText(c,Degrees(day.low),326,y+6,64,14,ink,false,TextAlignment.Right,.78);
            MeterText(c,Degrees(day.high),414,y+6,61,14,ink,true,TextAlignment.Right);
        }
        if (i==0) Txt(c,"Daily forecast unavailable",23,315,14);
        Txt(c,"Open-Meteo    ·    Percentages show the chance of precipitation",23,549,12).Opacity=.74;
    }

    partial void AddClockContent(Canvas card, ref bool compactTime)
    {
        if (!weatherEnabled) return;
        compactTime = true;
        var panel = new Canvas { Width=218,Height=78, Background=Brushes.Transparent };
        Add(card,panel,222,0);
        var icon = new Canvas { Width=44,Height=44, IsHitTestVisible=false };
        Add(panel,icon,12,16);
        var temperature = Txt(panel,"",65,8,26,true);
        var city = Txt(panel,"",0,19,14,true);
        city.Foreground=Accent(ClockId);
        city.TextTrimming=TextTrimming.CharacterEllipsis;
        city.TextAlignment=TextAlignment.Right;
        var summary=Txt(panel,"",66,46,12.5);
        summary.Opacity=.93;
        if (Onyx) summary.Foreground=OnyxMuted;
        WeatherReading shown=null;
        bool painted=false, failed=false;
        Action paint = () =>
        {
            UpdateWeather();
            if (painted && weather==shown && failed==weatherFailed) return;
            painted=true;
            shown=weather;
            failed=weatherFailed;
            if (shown==null)
            {
                WeatherIcon(icon,-1,false);
                temperature.Text="—";
                city.Text=fixedPlace==null?"Weather":fixedPlace.Title;
                summary.Text=failed?"Unavailable · Retrying":"Checking weather…";
                panel.ToolTip="Weather by Open-Meteo\nRight-click → Clock weather to choose a city.";
            }
            else
            {
                var d=shown.current;
                string condition=WeatherLabel(d.weather_code.Value,d.is_day==1);
                WeatherIcon(icon,d.weather_code.Value,d.is_day==1);
                temperature.Text=Degrees(d.temperature_2m.Value);
                city.Text=shown.place.Title;
                string feels=d.apparent_temperature.HasValue?"Feels like "+Degrees(d.apparent_temperature.Value):"";
                summary.Text=failed?"Cached · "+condition:condition+(feels==""?"":" · "+feels);
                summary.Measure(new Size(500,40));
                if (summary.DesiredSize.Width>141) summary.Text=failed?"Cached reading":condition;
                var lines = new List<string> { shown.place.ToString()+(fixedPlace==null?"  ·  Approximate by IP":""),
                    condition+"  ·  "+temperature.Text };
                if (feels!="") lines.Add(feels);
                if (d.relative_humidity_2m.HasValue) lines.Add("Humidity  "+d.relative_humidity_2m+"%");
                if (d.wind_speed_10m.HasValue) lines.Add("Wind  "+d.wind_speed_10m.Value.ToString("0.#")+" km/h");
                lines.Add((failed?"Cached":"Conditions at")+"  "+DateTimeOffset.FromUnixTimeSeconds(d.time.Value).LocalDateTime.ToString("h:mm tt"));
                lines.Add("Click for hourly and five-day forecast");
                lines.Add("Weather by Open-Meteo  ·  open-meteo.com");
                panel.ToolTip=string.Join("\n",lines);
            }
            temperature.Measure(new Size(150,45));
            double start=72+Math.Ceiling(temperature.DesiredSize.Width);
            city.Width=Math.Max(1,201-start);
            Canvas.SetLeft(city,start);
        };
        updates.Add(paint);
        paint();
    }
}
