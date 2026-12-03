using System;
using System.Collections.Generic;
using System.IO;
using System.Web.Script.Serialization;

internal static class ScheduleCheck
{
    private static void Check(bool condition, string name)
    {
        if (!condition) throw new Exception(name);
        Console.WriteLine("PASS " + name);
    }

    private static ScheduleDay Day(DateTime date, string cells)
    {
        return new ScheduleDay(date, cells, date, "Тест");
    }

    private static void CheckUpdates()
    {
        var json = new JavaScriptSerializer();
        var installed = new Version("1.0.1");
        Func<string, string, string, bool, bool, object> makeRelease = (tag, host, digest, draft, prerelease) => new
        {
            tag_name = tag, draft = draft, prerelease = prerelease,
            assets = new[] { new { name = "Faza.exe", size = 64000, state = "uploaded", digest = digest,
                browser_download_url = host + "/andpzk/faza/releases/download/" + tag + "/Faza.exe" } }
        };
        var github = "https://github.com";
        var sha = "sha256:" + new string('a', 64);
        var releases = json.Serialize(new[]
        {
            makeRelease("android-v9.9.9", github, sha, false, false),
            makeRelease("windows-v1.0.9", github, sha, false, false),
            makeRelease("windows-v1.0.10", github, sha, false, false),
            makeRelease("windows-v9.9.9", github, sha, false, true),
            makeRelease("windows-v9.9.8", github, sha, true, false),
            makeRelease("windows-v9.9.7", "https://example.org", sha, false, false),
            makeRelease("windows-v9.9.6", github, "", false, false)
        });
        var update = WindowsUpdate.Find(releases, installed);
        Check(update != null && update.Version.ToString() == "1.0.10", "Windows updater picks the newest verified stable Windows release");
        Check(WindowsUpdate.Find(releases, new Version("1.0.10")) == null, "Windows updater rejects same-version and downgrade releases");
        Check(WindowsUpdate.IsAssetRedirect(new Uri("https://release-assets.githubusercontent.com/example")) &&
            !WindowsUpdate.IsAssetRedirect(new Uri("http://release-assets.githubusercontent.com/example")) &&
            !WindowsUpdate.IsAssetRedirect(new Uri("https://release-assets.githubusercontent.com.example.org/example")),
            "Windows updater restricts asset redirects to the GitHub HTTPS CDN");

        var token = Guid.NewGuid();
        var toast = new System.Xml.XmlDocument();
        toast.LoadXml(UpdateToast.Payload(new Version("1.0.3"), token));
        var button = (System.Xml.XmlElement)toast.SelectSingleNode("/toast/actions/action");
        var argument = button.GetAttribute("arguments");
        Check(button.GetAttribute("content") == "Оновити" && button.GetAttribute("activationType") == "foreground" &&
            UpdateToast.MatchesUpdate(UpdateToast.AppId, argument, token), "Windows toast offers the authorized Update button");
        Check(!UpdateToast.MatchesUpdate(UpdateToast.AppId, argument, Guid.NewGuid()) &&
            !UpdateToast.MatchesUpdate("Another.App", argument, token) &&
            !UpdateToast.MatchesUpdate(UpdateToast.AppId, "open", token), "Windows toast rejects stale and unrelated update activations");
    }

    private static void CheckRegionalSnapshot(string path)
    {
        var data = File.ReadAllText(path);
        var now = Schedule.Kyiv(DateTimeOffset.UtcNow);
        int groups = 0;
        int emergencies = 0;
        foreach (var region in RegionProfile.All)
        {
            if (region == RegionProfile.Chernivtsi || region == RegionProfile.Vinnytsia) continue;
            bool emergency = false;
            foreach (var group in region.Groups)
            {
                var selection = new RegionSelection(region, group);
                var today = Schedule.ParseRegional(data, selection, now)[0];
                if (today == null || today.Date != now.Date || today.Cells.Length != 48)
                    throw new Exception("Missing or invalid current schedule for " + selection.Key);
                emergency |= today.Emergency;
                groups++;
            }
            if (emergency) emergencies++;
        }
        Console.WriteLine("PASS regional snapshot for {0:yyyy-MM-dd}: {1} groups, {2} emergency profiles",
            now, groups, emergencies);
    }

    private static void Main(string[] args)
    {
        var date = new DateTime(2026, 11, 6);
        var today = Day(date, new string('+', 32) + new string('-', 5) + new string('+', 11));
        var sixteen = Schedule.Status(today, null, date.AddHours(15).AddMinutes(44));
        Check(sixteen.Icon == '+', "16 minutes to outage");
        Check(sixteen.Text.Contains("через 16 хв"), "tooltip counts down before warning threshold");
        Check(sixteen.Value == "16:00 – 18:30", "card shows the known outage interval");
        Check(Schedule.Status(today, null, date.AddHours(15).AddMinutes(45)).Icon == '!', "exactly 15 minutes to outage");
        Check(sixteen.ReminderAt == null, "15-minute reminder does not trigger early");
        Check(Schedule.Status(today, null, date.AddHours(15).AddMinutes(45)).ReminderAt == date.AddHours(16),
            "15-minute reminder targets the start of the scheduled outage");
        Check(Schedule.Status(today, null, date.AddHours(16)).ReminderAt == null, "running outage does not send a reminder");
        Check(Schedule.Status(today, null, date.AddHours(16)).Text.Contains("18:30"), "outage begins and shows return time");
        Check(Schedule.Status(today, null, date.AddHours(18).AddMinutes(30)).Icon == '+', "power returns at boundary");
        Check(Schedule.Status(today, null, date.AddDays(1)).Icon == '?', "expired day does not become current");

        var allOn = Day(date, new string('+', 48));
        var tomorrow = Day(date.AddDays(1), "--" + new string('+', 46));
        var midnight = Schedule.Status(allOn, tomorrow, date.AddHours(23).AddMinutes(50));
        Check(midnight.Icon == '!' && midnight.Text.Contains("00:00"), "outage starts at midnight");
        Check(midnight.ReminderAt == date.AddDays(1), "midnight reminder uses the next date");
        var allOff = Day(date, new string('-', 48));
        Check(Schedule.Status(allOff, tomorrow, date.AddHours(23)).Text.Contains("завтра о 01:00"), "outage crosses midnight");
        Check(Schedule.Status(allOff, null, date.AddHours(23)).Text.Contains("Планове відключення"), "unpublished tomorrow does not imply return at midnight");
        var untilMidnight = Day(date, new string('+', 46) + "--");
        Check(Schedule.Status(untilMidnight, null, date.AddHours(22)).Value == "23:00", "card omits an unconfirmed end time");
        var maybe = Day(date, new string('+', 31) + "~" + new string('-', 16));
        Check(Schedule.Status(maybe, null, date.AddHours(15).AddMinutes(25)).Icon == '+', "possible power is not treated as definite outage");
        Check(Schedule.Status(maybe, null, date.AddHours(15).AddMinutes(45)).Icon == '~', "possible power gets a separate state");
        Check(Schedule.Status(maybe, null, date.AddHours(15).AddMinutes(25)).ReminderAt == null,
            "possible power is not a definite outage reminder");
        Check(Schedule.Status(maybe, null, date.AddHours(15).AddMinutes(45)).ReminderAt == date.AddHours(16),
            "possible power can precede a definite outage reminder");

        var historyPath = Path.Combine(Path.GetTempPath(), "SvitloReminder-" + Guid.NewGuid() + ".txt");
        try
        {
            var history = new OutageReminders(historyPath);
            var firstOutage = date.AddHours(16);
            Check(history.TryRecord("12", firstOutage) && !history.TryRecord("12", firstOutage), "reminder is sent once across refreshes");
            var reopened = new OutageReminders(historyPath);
            Check(!reopened.TryRecord("12", firstOutage), "reminder is not repeated after restart");
            Check(reopened.TryRecord("12", firstOutage.AddHours(2)) && reopened.TryRecord("11", firstOutage) &&
                reopened.TryRecord("kyiv:12", firstOutage), "other outages, groups and regions get their own reminder");
        }
        finally { if (File.Exists(historyPath)) File.Delete(historyPath); }
        var possibleReturn = Day(date, new string('-', 32) + "~~" + new string('+', 14));
        Check(Schedule.Status(possibleReturn, null, date.AddHours(15)).Text == "Можливе заживлення о 16:00", "outage can end with a possible return");
        var userExample = Day(date, new string('+', 32) + "----~" + new string('+', 11));
        var running = Schedule.Status(userExample, null, date.AddHours(17));
        Check(running.Headline == "Відключення триває" && running.Value == "16:00 – 18:00", "running outage displays its start and end");
        Check(running.Detail == "Потім 18:00 – 18:30 · можливе заживлення", "running outage shows the full following possible-power interval");
        char nextState;
        Check(Schedule.NextRange(userExample, null, date.AddHours(17), out nextState) == "18:00 – 18:30" && nextState == '~',
            "lock screen uses the next interval and its possible-power state");
        Check(Schedule.NextRange(userExample, null, date.AddHours(18), out nextState) == "18:30 – 24:00" && nextState == '+',
            "lock screen uses the next published power interval to day end");
        Check(Schedule.NextRange(allOn, null, date.AddHours(17), out nextState) == "—" && nextState == '?',
            "lock screen does not invent another interval");
        Check(Schedule.NextRange(allOn, tomorrow, date.AddHours(23), out nextState) == "00:00 – 01:00" && nextState == '-',
            "lock screen reads the next published outage after midnight");
        var uncertain = Schedule.Status(userExample, null, date.AddHours(18));
        Check(uncertain.Value == "18:00 – 18:30" && uncertain.Detail == "Потім з 18:30 · заживлення", "next interval becomes current at its start");
        var overnight = Day(date.AddDays(1), "--~" + new string('+', 45));
        var overnightStatus = Schedule.Status(untilMidnight, overnight, date.AddHours(23).AddMinutes(30));
        Check(overnightStatus.Value == "23:00 – 01:00" && overnightStatus.Headline.EndsWith("до завтра") &&
            overnightStatus.Detail == "Потім 01:00 – 01:30 завтра · можливе заживлення", "interval and following state distinguish tomorrow");
        var partial = Day(date, new string('?', 32) + "----~" + new string('+', 11));
        Check(Schedule.Status(partial, null, date.AddHours(17)).Value == "До 18:00", "partial data does not invent an outage start");

        var page = File.ReadAllText(args[0]);
        var parsed = Schedule.ParseOfficial(page, 12, date, date.AddHours(17));
        Check(parsed != null && parsed.Cells == new string('?', 32) + "++++++++----~+++", "real partial official fixture and midnight marker");
        Check(Schedule.ParseOfficial(page, 11, date, date.AddHours(17)) == null, "wrong group rejected");
        Check(Schedule.ParseOfficial(page, 12, date.AddDays(1), date.AddHours(17)) == null, "wrong date rejected");
        Check(Schedule.ParseOfficial(page.Replace("16:00", "18:00"), 12, date, date.AddHours(17)) == null, "future publication rejected");
        Check(Schedule.ParseOfficial("<div class='wrap_article_v2_emergency'>", 12, date, date.AddHours(17)).Emergency, "official emergency detected");

        var now = new DateTimeOffset(2026, 11, 6, 15, 0, 0, TimeSpan.Zero);
        var hours = new Dictionary<string, string>();
        for (int hour = 1; hour <= 24; hour++) hours[hour.ToString()] = "yes";
        hours["1"] = "first";
        hours["2"] = "second";
        var epoch = (long)(now.UtcDateTime - new DateTime(1970, 1, 1)).TotalSeconds;
        var feed = new Dictionary<string, object>
        {
            { "lastUpdated", now.ToString("o") },
            { "fact", new { data = new Dictionary<string, object> { { epoch.ToString(), new { GPV12 = hours } } } } }
        };
        var json = new JavaScriptSerializer();
        var fallback = Schedule.ParseFallback(json.Serialize(feed), 12, now);
        Check(fallback != null && fallback.Cells == "-++-" + new string('+', 44), "fallback maps both types of half hour");
        Check(Schedule.ParseFallback(json.Serialize(feed), 12, now.AddHours(3)) == null, "stale fallback rejected");
        Check(Schedule.ParseFallback("<html>", 12, now) == null, "invalid fallback rejected");
        var selectionPath = Path.Combine(Path.GetTempPath(), "SvitloSelection-" + Guid.NewGuid() + ".txt");
        try
        {
            Check(Schedule.ReadSavedSelection(selectionPath) == null, "first launch requires a region and group");
            File.WriteAllText(selectionPath, "12");
            Check(Schedule.ReadSavedSelection(selectionPath).Key == "12", "an explicitly saved default skips setup");
            File.WriteAllText(selectionPath, "kiivska-oblast:6.2");
            Check(Schedule.ReadSavedSelection(selectionPath).Key == "kiivska-oblast:6.2", "a saved regional group skips setup");
            File.WriteAllText(selectionPath, "dnipro-cek:18.1");
            Check(Schedule.ReadSavedSelection(selectionPath) == null, "an invalid saved group requires setup again");
        }
        finally { File.Delete(selectionPath); }
        Check(RegionSelection.Parse("11").Region == RegionProfile.Chernivtsi && RegionSelection.Parse("11").Key == "11",
            "legacy Chernivtsi group is retained");
        var city = RegionSelection.Parse("kyiv:60");
        var area = RegionSelection.Parse("kiivska-oblast:6.2");
        Check(city.Group == "60" && city.FeedGroup == "60.1" && area.Group == area.FeedGroup,
            "Kyiv city group and oblast subgroup map to distinct profiles");
        Check(RegionSelection.Parse("dnipro-dnem:18.1").Group == "18.1" &&
            RegionSelection.Parse("dnipro-cek:18.1") == null,
            "Dnipro operators validate their own group lists");
        var slots = new Dictionary<string, int>();
        for (int i = 0; i < 48; i++)
            slots[TimeSpan.FromMinutes(i * 30).ToString(@"hh\:mm")] = i < 2 ? 2 : 1;
        var forecast = new Dictionary<string, object> { { "2026-11-06", slots }, { "2026-11-07", slots } };
        var regional = json.Serialize(new
        {
            date_today = "2026-11-06", date_tomorrow = "2026-11-07",
            regions = new[]
            {
                new { cpu = "kyiv", emergency = false, schedule = new Dictionary<string, object> { { "60.1", forecast } } },
                new { cpu = "kiivska-oblast", emergency = true, schedule = new Dictionary<string, object> { { "6.2", forecast } } }
            }
        });
        var cityDays = Schedule.ParseRegional(regional, city, Schedule.Kyiv(now));
        Check(cityDays[0] != null && cityDays[0].Cells == "--" + new string('+', 46) && cityDays[1].Date == date.AddDays(1),
            "regional parser maps all half-hour slots for today and tomorrow");
        var areaDays = Schedule.ParseRegional(regional, area, Schedule.Kyiv(now));
        Check(areaDays[0].Emergency && areaDays[0].Cells == Schedule.Unknown && areaDays[1] == null,
            "an emergency in the selected region overrides planned times");
        Check(Schedule.ParseRegional(regional, RegionSelection.Parse("kyiv:1"), date)[0] == null &&
            Schedule.ParseRegional(regional, city, date.AddDays(1))[0] == null &&
            Schedule.Find(cityDays, Schedule.Kyiv(now).AddHours(2), 0) == null, "missing, old and expired regional data remain unknown");
        var vinnytsia = RegionSelection.Parse("vinnytsia:1.1");
        Check(vinnytsia != null && vinnytsia.Region.Name == "Вінницька область" && vinnytsia.Region.Groups.Length == 12 &&
            RegionSelection.Parse("vinnytsia:6.2") != null &&
            RegionSelection.Parse("vinnytsia:7.1") == null, "Vinnytsia has all twelve valid subgroups");
        var vinnytsiaFeed = json.Serialize(new
        {
            at = now.ToString("o"),
            @operator = new { id = "vinnytsiaoblenergo", updated_at = now.AddMinutes(-3).ToString("o"), stale = false },
            group = new
            {
                group = "1.1", @class = "planned", plan_status = "applies",
                today = new[] { new { start = "2026-11-06T16:00:00+02:00", end = "2026-11-06T18:30:00+02:00", kind = "off" } },
                tomorrow = new object[0]
            }
        });
        var vnDays = Schedule.ParseVinnytsia(vinnytsiaFeed, vinnytsia.Group, now);
        Check(vnDays[0] != null && vnDays[0].Cells == new string('+', 32) + "-----" + new string('+', 11) && vnDays[1] == null,
            "Vinnytsia maps half-hour outages and leaves an unpublished tomorrow empty");
        Check(Schedule.ParseVinnytsia(vinnytsiaFeed, "1.2", now)[0] == null &&
            Schedule.ParseVinnytsia(vinnytsiaFeed, "1.1", now.AddMinutes(45))[0] == null &&
            Schedule.Find(vnDays, Schedule.Kyiv(now).AddMinutes(45), 0) == null,
            "Vinnytsia rejects a different group and expired schedules");
        Check(Schedule.ParseVinnytsia(vinnytsiaFeed.Replace("planned", "emergency"), "1.1", now)[0].Emergency &&
            Schedule.ParseVinnytsia(vinnytsiaFeed.Replace("16:00:00", "16:10:00"), "1.1", now)[0] == null,
            "Vinnytsia respects emergencies and rejects unrepresentable intervals");
        Check(Schedule.Kyiv(new DateTimeOffset(2026, 7, 10, 21, 15, 0, TimeSpan.Zero)).Hour == 0, "Kyiv summer time");
        CheckUpdates();
        if (args.Length > 1) CheckRegionalSnapshot(args[1]);
    }
}
