using System;
using System.Runtime.Serialization;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using F = System.Windows.Forms;

partial class Pulse
{
    // One alert per level and limit period, remembered across restarts.
    [DataContract]
    sealed class LimitState
    {
        [DataMember(IsRequired=true)] public string key;
        [DataMember(IsRequired=true)] public int minutes;
        [DataMember(IsRequired=true)] public int level;
        [DataMember(IsRequired=true)] public long reset;
    }
    static readonly int[][] limitLevels = { new int[0], new[] { 80, 95, 100 }, new[] { 95, 100 } };
    static readonly string[] limitChoices = { "Off", "At 80%, 95% and limit reached", "At 95% and limit reached" };
    readonly List<LimitState> limitStates = new List<LimitState>();
    readonly F.ToolStripMenuItem[] limitItems = new F.ToolStripMenuItem[3];
    int limitMode = 1;
    string LimitPath { get { return System.IO.Path.Combine(Home, "limit-alerts.txt"); } }

    void InitLimitAlerts()
    {
        var group = new F.ToolStripMenuItem("Plan limit alerts");
        for (int n = 1; n <= 3; n++)
        {
            int mode = n % 3;
            limitItems[mode] = new F.ToolStripMenuItem(limitChoices[mode]);
            limitItems[mode].Click += (s, e) => SelectLimitMode(mode);
            group.DropDownItems.Add(limitItems[mode]);
        }
        group.DropDownItems.Add(new F.ToolStripSeparator());
        group.DropDownItems.Add("Send a test alert", null, (s, e) =>
            notifier("Test alert", "Plan limit alerts will appear like this."));
        menu.Items.Add(group);
        if (!test)
        {
            timer.Tick += (s, e) => LimitTick();
        }
        MarkLimitMode();
    }
    void MarkLimitMode()
    {
        for (int n = 0; n < 3; n++) limitItems[n].Checked = n == limitMode;
    }
    void SelectLimitMode(int mode)
    {
        limitMode = mode;
        MarkLimitMode();
        SaveLimits();
    }

    string[] EncodeLimits()
    {
        return new[] { limitMode.ToString(CultureInfo.InvariantCulture) }.Concat(limitStates.Where(s => s.level > 0)
            .Select(s => string.Format(CultureInfo.InvariantCulture, "{0}|{1}|{2}|{3}", s.key, s.minutes, s.reset, s.level))).ToArray();
    }
    void DecodeLimits(string[] lines)
    {
        int mode;
        if (lines.Length > 0 && int.TryParse(lines[0], out mode) && mode >= 0 && mode < 3) limitMode = mode;
        limitStates.Clear();
        foreach (var part in lines.Skip(1).Take(20).Select(x => x.Split('|')))
        {
            int minutes, level;
            long reset;
            if (part.Length == 4 && providers.Any(a => a.key == part[0]) && int.TryParse(part[1], out minutes) &&
                long.TryParse(part[2], out reset) && int.TryParse(part[3], out level) && level > 0 && level <= 100 &&
                !limitStates.Any(s => s.key == part[0] && s.minutes == minutes))
                limitStates.Add(new LimitState { key = part[0], minutes = minutes, reset = reset, level = level });
        }
    }
    void SaveLimits()
    {
        if (test) return;
        try { PersistPersonal(); Log.Ok("settings.limit-alerts"); }
        catch (Exception e) { Log.Fail("settings.limit-alerts", e); }
    }

    static string LimitName(Account a, int minutes)
    {
        return a.title + " " + (minutes == 10080 ? "weekly" : minutes % 60 == 0 ? minutes / 60 + "-hour" : minutes + "-minute") + " limit";
    }
    static string ResetText(long reset)
    {
        if (reset <= 0) return "";
        var at = DateTimeOffset.FromUnixTimeSeconds(reset).LocalDateTime;
        return "Resets " + (at.Date == DateTime.Today ? "at " : at.ToString("ddd, MMM d 'at' ", CultureInfo.InvariantCulture)) +
            at.ToString("h:mm tt", CultureInfo.InvariantCulture) + ".";
    }

    // Returns a title and text when this reading needs an alert.
    string[] JudgeLimit(Account a, Quota q)
    {
        int level = limitLevels[limitMode].Where(n => q.used >= n).DefaultIfEmpty(0).Max();
        var s = limitStates.FirstOrDefault(x => x.key == a.key && x.minutes == q.minutes);
        if(s==null) {
            long now=UnixNow();
            limitStates.RemoveAll(item=>item.reset>0 && item.reset<now-604800);
            while(limitStates.Count>=20) limitStates.Remove(limitStates.OrderBy(item=>item.reset).First());
            limitStates.Add(s = new LimitState { key = a.key, minutes = q.minutes, reset = q.reset });
        }
        // Reported reset times drift by a little. A new period moves them by most of the window.
        bool renewed = q.reset > 0 && s.reset > 0 && q.reset - s.reset > q.minutes * 30L;
        // Small dips around a level must not repeat the alert.
        bool dropped = q.used < s.level - 5;
        bool available = s.level == 100 && (renewed || dropped) && q.used < 100;
        if (renewed) s.level = 0;
        else if (dropped) s.level = level;
        s.reset = q.reset;
        bool raise = level > s.level;
        if (raise) s.level = level;
        string name = LimitName(a, q.minutes);
        if (raise)
            return new[] { level == 100 ? name + " reached" : name + ": " + Math.Floor(q.used).ToString(CultureInfo.InvariantCulture) + "% used",
                (ResetText(q.reset) == "" ? "Reset time not available." : ResetText(q.reset)) };
        return available ? new[] { name + " available again", Math.Floor(q.used).ToString(CultureInfo.InvariantCulture) + "% used now." } : null;
    }

    void LimitTick()
    {
        if (hideUsage || limitMode == 0 || quiet || meterEnding) return;
        // Alerts also work while the card or the desktop is hidden. Reads keep their own schedule.
        foreach (var a in EnabledProviders) ReadUsage(a, false);
        CheckLimits(DateTime.UtcNow);
    }
    void CheckLimits(DateTime now)
    {
        // Wait instead of losing an alert, and leave time to read the previous one.
        if (hideUsage || limitMode == 0 || !AlertReady(now)) return;
        var before = EncodeLimits();
        string[] alert = null;
        foreach (var a in EnabledProviders)
        {
            foreach (var q in a.data.Where(q => !q.Expired && !Cached(a, q)))
                if ((alert = JudgeLimit(a, q)) != null) break;
            if (alert != null) break;
        }
        if (alert != null)
        {
            Note(alert[0]);
            SendAlert(alert[0], alert[1], now);
        }
        if (!before.SequenceEqual(EncodeLimits())) SaveLimits();
    }
}
