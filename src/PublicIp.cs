using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using F = System.Windows.Forms;

partial class Pulse
{
    bool showPublicIp, ipBusy;
    DateTime ipFloor;
    int ipGeneration;
    int ipRequestGeneration;
    readonly ReadSlot ipReads = new ReadSlot(15 * System.Diagnostics.Stopwatch.Frequency);
    readonly RetrySchedule ipRetries = new RetrySchedule();
    string externalAddress, ipNetwork;
    DateTime nextIp, lastIpTick;
    Func<string> ipReader;
    Action redrawIp;
    string IpPreference { get { return System.IO.Path.Combine(Home, "show-public-ip.txt"); } }

    static string ParsePublicIp(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw) || raw.Length > 64) return null;
        string value = raw.Trim();
        IPAddress ip;
        if (value.IndexOfAny(new[] { '%', '[', ']', '/', ' ' }) >= 0 ||
            !IPAddress.TryParse(value, out ip) || IPAddress.IsLoopback(ip)) return null;
        var bytes = ip.GetAddressBytes();
        if (ip.AddressFamily == AddressFamily.InterNetwork)
        {
            if (ip.ToString() != value || bytes[0] == 0 || bytes[0] == 10 || bytes[0] >= 224 ||
                (bytes[0] == 169 && bytes[1] == 254) || (bytes[0] == 192 && bytes[1] == 168) ||
                (bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31) ||
                (bytes[0] == 100 && bytes[1] >= 64 && bytes[1] <= 127)) return null;
        }
        else if (ip.AddressFamily != AddressFamily.InterNetworkV6 || (bytes[0] & 0xe0) != 0x20)
            return null;
        return ip.ToString();
    }

    static string FetchPublicIp()
    {
        // The standalone Framework executable otherwise uses legacy TLS defaults.
        ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
        var req = WebRequest.CreateHttp("https://api64.ipify.org/");
        req.AllowAutoRedirect = false;
        req.Timeout = req.ReadWriteTimeout = 6000;
        req.KeepAlive = false;
        req.CachePolicy = new System.Net.Cache.RequestCachePolicy(System.Net.Cache.RequestCacheLevel.NoCacheNoStore);
        using (var response = (HttpWebResponse)req.GetResponse())
        {
            if (response.StatusCode != HttpStatusCode.OK || response.ContentLength > 64) return null;
            using (var input = response.GetResponseStream())
            {
                byte[] data = new byte[65];
                int count = 0;
                while (count < data.Length)
                {
                    int n = input.Read(data, count, data.Length - count);
                    if (n == 0) break;
                    count += n;
                }
                return ParsePublicIp(Encoding.ASCII.GetString(data, 0, count));
            }
        }
    }
    void ResetPublicIp()
    {
        ipGeneration++;
        ipRetries.Reset();
        externalAddress = null;
        nextIp = DateTime.MinValue;
    }
    void EndIpRequest(string result, string failure)
    {
        ipBusy = false;
        if (!showPublicIp || ipRequestGeneration != ipGeneration) return;
        externalAddress = result;
        if (result == null)
        {
            Log.Fail("public-ip",failure ?? "Unrecognized reply");
            nextIp = DateTime.UtcNow.AddSeconds(ipRetries.Next(60,300));
        }
        else
        {
            ipRetries.Reset();
            Log.Ok("public-ip");
            nextIp = DateTime.UtcNow.AddMinutes(5);
        }
    }
    void ExpireIpRequest(long now)
    {
        if (ipReads.Expire(now)) EndIpRequest(null,"Lookup deadline exceeded");
    }
    void AddressChanged(object sender, EventArgs args)
    {
        if (!Dispatcher.HasShutdownStarted) Dispatcher.BeginInvoke(new Action(() =>
        {
            ResetPublicIp();
            if (weatherEnabled && fixedPlace == null) ResetWeather();
        }));
    }
    F.ToolStripMenuItem addressOption;
    void InitPublicIp()
    {
        if (!test)
        {
            ipReader = FetchPublicIp;
            NetworkChange.NetworkAddressChanged += AddressChanged;
            Closed += (s,e) => NetworkChange.NetworkAddressChanged -= AddressChanged;
        }
        var choice = new F.ToolStripMenuItem("Show public IP") { Checked = showPublicIp,
            ToolTipText = "Display the internet address seen by ipify on the Network card" };
        choice.Click += (s,e) =>
        {
            showPublicIp = !showPublicIp;
            choice.Checked = showPublicIp;
            ResetPublicIp();
            if (redrawIp != null) redrawIp();
            if (quick != null && focus == 2) RefreshQuick();
            if (!test)
                try { PersistPersonal(); }
                catch (Exception) { MessageBox.Show("Could not save the public IP preference."); }
        };
        addressOption=choice;
        menu.Items.Add(choice);
    }

    string PublicIpText()
    {
        if (!showPublicIp || InFocus || ipReader == null || quiet || (!desktop && !(quick!=null && focus==2))) return "";
        var now = DateTime.UtcNow;
        string route = active == "" ? "" : nicId + "|" + localIp;
        if (route != ipNetwork || now < lastIpTick || (now - lastIpTick).TotalSeconds > 45)
        {
            ipNetwork = route;
            ResetPublicIp();
        }
        lastIpTick = now;
        long started = SensorNow;
        ExpireIpRequest(started);
        if (route == "") return "";
        if (!ipBusy && now >= nextIp && (now>=ipFloor || ipFloor-now>TimeSpan.FromSeconds(30)))
        {
            long token = ipReads.Begin(started);
            if (token == 0) return "Public IP   Unavailable";
            ipFloor=now.AddSeconds(30);
            ipBusy = true;
            ipRequestGeneration = ipGeneration;
            var read = ipReader;
            Task.Run(() =>
            {
                string result = null, error = null;
                try { result = read(); }
                catch (Exception e) { error = Log.Describe(e); }
                if (Dispatcher.HasShutdownStarted) return;
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    long finished = SensorNow;
                    ExpireIpRequest(finished);
                    if (ipReads.Finish(token,finished)) EndIpRequest(result,error);
                }));
            });
        }
        return "Public IP   " + (externalAddress ?? (ipBusy ? "Checking…" : "Unavailable"));
    }

    partial void AddNetworkDetails(List<string> lines)
    {
        var text = PublicIpText();
        if (text != "") lines.Add(text);
    }
    partial void CustomizeNetworkHeader(Canvas card, TextBlock connection)
    {
        var address = Txt(card, "", 0, Onyx ? 17 : 19, 13, true);
        address.Foreground = Accent(2);
        address.TextAlignment = TextAlignment.Right;
        address.TextTrimming = TextTrimming.CharacterEllipsis;
        string previous = null;
        Action draw = () =>
        {
            string text = PublicIpText();
            if (text == previous) return;
            previous = text;
            address.Text = text;
            address.ToolTip = text == "" ? null : text + "\nInternet connection as seen by ipify. A VPN or proxy may change it.";
            address.Visibility = text == "" ? Visibility.Collapsed : Visibility.Visible;
            address.Width = double.NaN;
            address.Measure(new Size(600, 30));
            double width = text == "" ? 0 : Math.Min(294, Math.Ceiling(address.DesiredSize.Width) + 2);
            address.Width = width;
            Canvas.SetLeft(address, 422 - width);
            Canvas.SetLeft(connection, 122);
            connection.Width = width < 218 ? 300 - width - (width == 0 ? 0 : 14) : 0;
        };
        redrawIp = draw;
        card.Unloaded += (s,e) => { if (redrawIp == draw) redrawIp = null; };
        updates.Add(draw);
        draw();
    }
}
