using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
#if NET
using System.Text.Json;
#else
using System.Web.Script.Serialization;
#endif

internal sealed class ScheduleDay
{
    internal readonly DateTime Date;
    internal readonly string Cells;
    internal readonly DateTime Checked;
    internal readonly string Source;
    internal readonly bool Emergency;
    internal readonly TimeSpan Published;

    internal ScheduleDay(DateTime date, string cells, DateTime check, string source,
                         bool emergency = false, TimeSpan published = default(TimeSpan))
    {
        Date = date;
        Cells = cells;
        Checked = check;
        Source = source;
        Emergency = emergency;
        Published = published;
    }
}

internal static class Schedule
{
    private const string OfficialUrl = "https://oblenergo.cv.ua/shutdowns/";
    private const string FeedUrl = "https://raw.githubusercontent.com/chaichuk/UA-power-outages-monitor/main/artifacts/chernivtsi.json";
    private const string RegionalUrl = "https://raw.githubusercontent.com/chaichuk/UA-power-outages-monitor/main/artifacts/last-message.json";
    private const string RegionalSource = "UA Power Outages Monitor";
    private const string VinnytsiaUrl = "https://svitlopulse.andrewboyko.name/api/v1/groups/vinnytsiaoblenergo/";
    private const string VinnytsiaSource = "SvitloPulse";
    private const int VinnytsiaFreshMinutes = 45;
    private const string Official = "Чернівціобленерго";
    private const string Fallback = "Резервне джерело";
    // Keep saved groups and reminder history from earlier builds.
    internal static readonly string GroupFile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "SvitloPoruch", "group.txt");
    internal static readonly string Unknown = new string('?', 48);
    private static readonly TimeZoneInfo KyivZone = TimeZoneInfo.FindSystemTimeZoneById("FLE Standard Time");
    private static readonly DateTimeOffset Epoch = new DateTimeOffset(1970, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly HttpClient Http = new HttpClient
    {
        Timeout = TimeSpan.FromSeconds(8),
        MaxResponseContentBufferSize = 2 * 1024 * 1024
    };
    private const RegexOptions Html = RegexOptions.IgnoreCase | RegexOptions.Singleline;

#if !NET
    static Schedule() { ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12; }
#endif

    internal static DateTime Kyiv(DateTimeOffset utc) { return TimeZoneInfo.ConvertTime(utc, KyivZone).DateTime; }

    internal static RegionSelection ReadSelection()
    {
        return ReadSavedSelection(GroupFile) ?? RegionSelection.Default;
    }

    internal static RegionSelection ReadSavedSelection(string path)
    {
        try { return RegionSelection.Parse(File.ReadAllText(path)); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return null;
    }

    internal static ScheduleDay ParseOfficial(string page, int group, DateTime date, DateTime now)
    {
        if (page == null || group < 1 || group > 12) return null;
        var table = Regex.Match(page, @"<div\b[^>]*\bid=['""]gsv['""][^>]*>(.*)", Html);
        if (!table.Success)
            return date == now.Date && Regex.IsMatch(page, @"class=['""][^'""]*\bwrap_article_v2_emergency\b", Html)
                ? new ScheduleDay(date, Unknown, now, Official, true) : null;

        var body = table.Groups[1].Value;
        var day = Regex.Match(body, @"<ul\b[^>]*>\s*<p\b[^>]*>\s*(\d{2}\.\d{2}\.\d{4})", Html);
        var updated = Regex.Match(page, @"<[^>]+\bid=['""]gsv_a['""][^>]*>(.*?)</div>", Html);
        var time = Regex.Match(Regex.Replace(updated.Groups[1].Value, "<[^>]*>", " "), @"\b([01]?\d|2[0-3]):([0-5]\d)\b");
        var axis = Regex.Match(body, @"</ul>\s*<div\b[^>]*>\s*<p\b[^>]*>(.*?)</p>", Html);
        var row = Regex.Match(body, @"<div\b[^>]*\bid=['""]inf" + group + @"['""][^>]*>(.*?)</div>", Html);
        if (!day.Success || !axis.Success || !row.Success || !time.Success ||
            date.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture) != day.Groups[1].Value) return null;

        var published = new TimeSpan(int.Parse(time.Groups[1].Value), int.Parse(time.Groups[2].Value), 0);
        if (now.Date.Add(published) > now.AddMinutes(5)) return null;

        var hours = Regex.Matches(axis.Groups[1].Value, @"<b\b[^>]*>\s*(\d{1,2})\s*<em\b[^>]*>:00</em>\s*</b>", Html)
            .Cast<Match>().Select(match => int.Parse(match.Groups[1].Value)).ToList();
        if (hours.Count > 0 && hours[hours.Count - 1] == 0) hours.RemoveAt(hours.Count - 1);
        if (hours.Count == 0 || hours[hours.Count - 1] != 23 ||
            hours.Where((hour, index) => hour != hours[0] + index).Any()) return null;

        var tokens = Regex.Matches(row.Groups[1].Value, @"<(u|o|s)\b[^>]*>([^<]*)</\1>", Html);
        if (tokens.Count != hours.Count * 2) return null;
        var cells = new StringBuilder(new string('?', hours[0] * 2));
        foreach (Match token in tokens)
        {
            switch (token.Groups[1].Value.ToLowerInvariant() + token.Groups[2].Value.Trim().ToUpperInvariant())
            {
                case "uЗ": cells.Append('+'); break;
                case "oВ": cells.Append('-'); break;
                case "sМЗ": cells.Append('~'); break;
                default: return null;
            }
        }
        return new ScheduleDay(date, cells.ToString(), now, Official, published: published);
    }

    internal static ScheduleDay ParseFallback(string json, int group, DateTimeOffset utc)
    {
        return ParseFeed(ReadJson(json), group, utc);
    }

    private static object ReadJson(string json)
    {
        if (json == null) return null;
        try
        {
#if NET
            using (var document = JsonDocument.Parse(json)) return ReadFeedValue(document.RootElement);
#else
            return new JavaScriptSerializer().DeserializeObject(json);
#endif
        }
#if NET
        catch (JsonException) { return null; }
#endif
        catch (ArgumentException) { return null; }
        catch (InvalidOperationException) { return null; }
    }

#if NET
    private static object ReadFeedValue(JsonElement value)
    {
        int number;
        switch (value.ValueKind)
        {
            case JsonValueKind.Object:
                return value.EnumerateObject().ToDictionary(property => property.Name, property => ReadFeedValue(property.Value));
            case JsonValueKind.Array:
                return value.EnumerateArray().Select(ReadFeedValue).ToArray();
            case JsonValueKind.True: return true;
            case JsonValueKind.False: return false;
            case JsonValueKind.Number: return value.TryGetInt32(out number) ? (object)number : null;
            case JsonValueKind.String: return value.GetString();
            default: return null;
        }
    }
#endif

    private static ScheduleDay ParseFeed(object root, int group, DateTimeOffset utc)
    {
        DateTimeOffset updated;
        if (!DateTimeOffset.TryParse(Get(root, "lastUpdated") as string, CultureInfo.InvariantCulture,
              DateTimeStyles.AssumeUniversal, out updated) || updated < utc.AddHours(-2) || updated > utc.AddMinutes(5)) return null;
        var now = Kyiv(utc);
        var days = Get(Get(root, "fact"), "data") as Dictionary<string, object>;
        if (days == null) return null;
        var matches = days.Where(entry =>
        {
            long seconds;
            return long.TryParse(entry.Key, NumberStyles.None, CultureInfo.InvariantCulture, out seconds)
                && seconds <= 253402214400 && Kyiv(Epoch.AddSeconds(seconds)).Date == now.Date;
        }).ToArray();
        if (matches.Length != 1) return null;
        var hours = Get(matches[0].Value, "GPV" + group) as Dictionary<string, object>;
        if (hours == null || hours.Count != 24) return null;

        var cells = new StringBuilder(48);
        for (int hour = 1; hour <= 24; hour++)
        {
            switch (Get(hours, hour.ToString(CultureInfo.InvariantCulture)) as string)
            {
                case "yes": cells.Append("++"); break;
                case "no": cells.Append("--"); break;
                case "first": cells.Append("-+"); break;
                case "second": cells.Append("+-"); break;
                default: return null;
            }
        }
        return new ScheduleDay(now.Date, cells.ToString(), now, Fallback);
    }

    private static object Get(object data, string key)
    {
        var fields = data as Dictionary<string, object>;
        object value;
        return fields != null && fields.TryGetValue(key, out value) ? value : null;
    }

    internal static ScheduleDay[] ParseRegional(string json, RegionSelection selection, DateTime now)
    {
        var root = ReadJson(json);
        var regions = Get(root, "regions") as object[];
        if (regions == null || !Equals(Get(root, "date_today"), DateKey(now))) return new ScheduleDay[2];
        var region = Array.Find(regions, value => Equals(Get(value, "cpu"), selection.Region.Id));
        var emergency = Get(region, "emergency");
        if (!(emergency is bool)) return new ScheduleDay[2];
        if ((bool)emergency) return new[] { new ScheduleDay(now.Date, Unknown, now, RegionalSource, true), null };

        var days = Get(Get(region, "schedule"), selection.FeedGroup);
        var tomorrow = now.Date.AddDays(1);
        return new[] { ReadRegionalDay(days, now.Date, now),
            Equals(Get(root, "date_tomorrow"), DateKey(tomorrow)) ? ReadRegionalDay(days, tomorrow, now) : null };
    }

    private static string DateKey(DateTime date) { return date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture); }

    private static ScheduleDay ReadRegionalDay(object days, DateTime date, DateTime now)
    {
        var slots = Get(days, DateKey(date)) as Dictionary<string, object>;
        if (slots == null || slots.Count != 48) return null;
        var cells = new char[48];
        for (int i = 0; i < cells.Length; i++)
        {
            var value = Get(slots, TimeSpan.FromMinutes(i * 30).ToString(@"hh\:mm", CultureInfo.InvariantCulture));
            if (Equals(value, 1)) cells[i] = '+';
            else if (Equals(value, 2)) cells[i] = '-';
            else return null;
        }
        return new ScheduleDay(date, new string(cells), now, RegionalSource);
    }

    internal static ScheduleDay[] ParseVinnytsia(string json, string group, DateTimeOffset utc)
    {
        var root = ReadJson(json);
        var provider = Get(root, "operator");
        var plan = Get(root, "group");
        DateTimeOffset snapshot, updated;
        if (!Equals(Get(provider, "id"), "vinnytsiaoblenergo") || !Equals(Get(plan, "group"), group) ||
            !Equals(Get(provider, "stale"), false) || !TryTimestamp(Get(root, "at"), out snapshot) ||
            !TryTimestamp(Get(provider, "updated_at"), out updated) || updated <= utc.AddMinutes(-VinnytsiaFreshMinutes) ||
            updated > utc.AddMinutes(5) || snapshot <= utc.AddMinutes(-VinnytsiaFreshMinutes) || snapshot > utc.AddMinutes(5))
            return new ScheduleDay[2];

        var date = Kyiv(utc).Date;
        if (Kyiv(snapshot).Date != date) return new ScheduleDay[2];
        var checkedAt = Kyiv(updated);
        if (Equals(Get(plan, "class"), "emergency"))
            return new[] { new ScheduleDay(date, Unknown, checkedAt, VinnytsiaSource, true), null };

        return new[]
        {
            Equals(Get(plan, "plan_status"), "applies") ? ReadVinnytsiaDay(Get(plan, "today"), date, checkedAt) : null,
            ReadVinnytsiaDay(Get(plan, "tomorrow"), date.AddDays(1), checkedAt)
        };
    }

    private static bool TryTimestamp(object value, out DateTimeOffset timestamp)
    {
        return DateTimeOffset.TryParse(value as string, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out timestamp);
    }

    private static ScheduleDay ReadVinnytsiaDay(object value, DateTime date, DateTime checkedAt)
    {
        var intervals = value as object[];
        // The feed uses empty lists for unpublished days as well as days without outages.
        if (intervals == null || intervals.Length == 0) return null;

        var cells = new string('+', 48).ToCharArray();
        var slotTicks = TimeSpan.FromMinutes(30).Ticks;
        foreach (var interval in intervals)
        {
            DateTimeOffset start, end;
            if (!TryTimestamp(Get(interval, "start"), out start) || !TryTimestamp(Get(interval, "end"), out end)) return null;
            var from = (Kyiv(start) - date).Ticks;
            var until = (Kyiv(end) - date).Ticks;
            if (from < 0 || until > TimeSpan.TicksPerDay || until <= from || from % slotTicks != 0 || until % slotTicks != 0)
                return null;

            char state;
            switch (Get(interval, "kind") as string)
            {
                case "off": state = '-'; break;
                case "maybe": state = '~'; break;
                default: return null;
            }
            for (var slot = (int)(from / slotTicks); slot < until / slotTicks; slot++)
            {
                if (cells[slot] != '+' && cells[slot] != state) return null;
                cells[slot] = state;
            }
        }
        return new ScheduleDay(date, new string(cells), checkedAt, VinnytsiaSource);
    }

    private static async Task<string> Download(string url)
    {
        try
        {
            using (var request = new HttpRequestMessage(HttpMethod.Get, url))
            {
                request.Headers.UserAgent.ParseAdd("Mozilla/5.0 FazaWindows/0.1");
                request.Headers.CacheControl = new System.Net.Http.Headers.CacheControlHeaderValue { NoCache = true };
                using (var response = await Http.SendAsync(request).ConfigureAwait(false))
                    return response.IsSuccessStatusCode ? await response.Content.ReadAsStringAsync().ConfigureAwait(false) : null;
            }
        }
        catch (HttpRequestException) { return null; }
        catch (OperationCanceledException) { return null; }
    }

    internal static async Task<ScheduleDay[]> Refresh(RegionSelection selection, ScheduleDay[] cached)
    {
        if (selection.Region == RegionProfile.Chernivtsi)
            return await RefreshChernivtsi(int.Parse(selection.Group, CultureInfo.InvariantCulture), cached).ConfigureAwait(false);

        var vinnytsia = selection.Region == RegionProfile.Vinnytsia;
        var json = await Download(vinnytsia ? VinnytsiaUrl + selection.Group : RegionalUrl).ConfigureAwait(false);
        var utc = DateTimeOffset.UtcNow;
        var now = Kyiv(utc);
        if (json != null) return vinnytsia ? ParseVinnytsia(json, selection.Group, utc) : ParseRegional(json, selection, now);
        // A failed fetch can reuse a recent reading. A successful response can withdraw a schedule.
        return new[] { Find(cached, now, 0), Find(cached, now, 1) };
    }

    private static async Task<ScheduleDay[]> RefreshChernivtsi(int group, ScheduleDay[] cached)
    {
        var pages = await Task.WhenAll(Download(OfficialUrl), Download(OfficialUrl + "?next")).ConfigureAwait(false);
        var now = Kyiv(DateTimeOffset.UtcNow);
        var today = ParseOfficial(pages[0], group, now.Date, now);
        var tomorrow = ParseOfficial(pages[1], group, now.Date.AddDays(1), now);
        var tomorrowOnMain = ParseOfficial(pages[0], group, now.Date.AddDays(1), now);
        if (tomorrow == null || (tomorrowOnMain != null && tomorrowOnMain.Published > tomorrow.Published))
            tomorrow = tomorrowOnMain;

        var lastToday = Find(cached, now, 0);
        if (today == null)
        {
            if (lastToday != null && (lastToday.Emergency || (lastToday.Source == Official && tomorrow != null)))
                today = lastToday;
            else
                today = ParseFallback(await Download(FeedUrl).ConfigureAwait(false), group, DateTimeOffset.UtcNow) ?? lastToday;
        }
        if (tomorrow == null && pages[1] == null) tomorrow = Find(cached, now, 1);
        return new[] { today, today != null && today.Emergency ? null : tomorrow };
    }

    internal static ScheduleDay Find(ScheduleDay[] days, DateTime now, int offset)
    {
        var date = now.Date.AddDays(offset);
        return days == null ? null : Array.Find(days, day => day != null && day.Date == date &&
            day.Checked.AddMinutes(day.Source == VinnytsiaSource ? VinnytsiaFreshMinutes : day.Source == RegionalSource ? 120 : 1440) > now &&
            day.Checked <= now.AddMinutes(5));
    }

    internal sealed class Indicator
    {
        internal readonly char Icon;
        internal readonly string Text;
        internal readonly string Headline;
        internal readonly string Value;
        internal readonly string Detail;
        internal readonly DateTime? ReminderAt;

        internal Indicator(char icon, string text, string headline, string value, string detail = "", DateTime? reminderAt = null)
        {
            Icon = icon;
            Text = text;
            Headline = headline;
            Value = value;
            Detail = detail;
            ReminderAt = reminderAt;
        }
    }

    internal static Indicator Status(ScheduleDay today, ScheduleDay tomorrow, DateTime now)
    {
        if (today == null || today.Date != now.Date)
            return new Indicator('?', "Графік на сьогодні недоступний", "Сьогодні", "Немає графіка");
        if (today.Emergency)
            return new Indicator('?', "Аварійні відключення · точний час невідомий", "Час заживлення невідомий", "Аварійні відключення");
        var cells = PublishedCells(today, tomorrow);
        var slot = (int)now.TimeOfDay.TotalMinutes / 30;
        var state = cells[slot];
        var end = PeriodEnd(cells, slot);
        var next = end < cells.Length ? cells[end] : '?';
        var change = now.Date.AddMinutes(end * 30);
        var time = change.ToString("HH:mm", CultureInfo.InvariantCulture);
        var clock = (end >= 48 ? "завтра о " : "о ") + time;
        var dayLabel = end >= 48 ? " · завтра" : "";
        var minutes = (int)Math.Ceiling((change - now).TotalMinutes);
        DateTime? reminderAt = next == '-' && minutes <= 15 ? change : (DateTime?)null;
        switch (state)
        {
            case '+':
                if (next == '-')
                {
                    var warning = reminderAt.HasValue;
                    var countdown = minutes >= 60 ? (minutes / 60) + " год " + (minutes % 60) + " хв" : minutes + " хв";
                    var outageEnd = PeriodEnd(cells, end);
                    var interval = HasKnownEnd(cells, outageEnd) ? Range(end, outageEnd) : time;
                    return new Indicator(warning ? '!' : '+', "Відключення " + clock + " · через " + countdown,
                        "Наступне відключення" + dayLabel, interval, "Через " + countdown, reminderAt);
                }
                if (next == '~')
                {
                    var possibleEnd = PeriodEnd(cells, end);
                    return new Indicator('+', "Можливе заживлення " + clock, "Період можливого заживлення" + dayLabel,
                        HasKnownEnd(cells, possibleEnd) ? Range(end, possibleEnd) : time, Following(cells, possibleEnd));
                }
                return end >= 48
                    ? new Indicator('+', "Є світло за графіком", "Відключень не заплановано", "До кінця дня")
                    : new Indicator('+', "Є світло за графіком", "Наступна зміна невідома", "Є світло");
            case '-':
                var outageText = next == '+' ? "Світло за графіком " + clock :
                    next == '~' ? "Можливе заживлення " + clock : "Планове відключення";
                return CurrentPeriod(cells, slot, end, "Відключення триває", outageText);
            case '~':
                var possibleText = next == '+' ? "Можливе заживлення · живлення " + clock :
                    next == '-' ? "Можливе заживлення · відключення " + clock : "Можливе заживлення за графіком";
                return CurrentPeriod(cells, slot, end, "Можливе заживлення", possibleText, reminderAt);
            default: return new Indicator('?', "Графік на цей час недоступний", "На цей час", "Немає даних");
        }
    }

    internal static string NextRange(ScheduleDay today, ScheduleDay tomorrow, DateTime now, out char state)
    {
        state = '?';
        if (today == null || today.Date != now.Date || today.Emergency) return "—";
        var cells = PublishedCells(today, tomorrow);
        var next = PeriodEnd(cells, (int)now.TimeOfDay.TotalMinutes / 30);
        if (next >= cells.Length || cells[next] == '?') return "—";
        state = cells[next];
        return Range(next, PeriodEnd(cells, next));
    }

    private static string PublishedCells(ScheduleDay today, ScheduleDay tomorrow)
    {
        return tomorrow != null && tomorrow.Date == today.Date.AddDays(1) ? today.Cells + tomorrow.Cells : today.Cells;
    }

    private static int PeriodEnd(string cells, int start)
    {
        var end = start + 1;
        while (end < cells.Length && cells[end] == cells[start]) end++;
        return end;
    }

    private static bool HasKnownEnd(string cells, int end) { return end < cells.Length && cells[end] != '?'; }

    private static Indicator CurrentPeriod(string cells, int slot, int end, string headline, string tooltip, DateTime? reminderAt = null)
    {
        var start = slot;
        while (start > 0 && cells[start - 1] == cells[slot]) start--;
        var knownStart = start == 0 || cells[start - 1] != '?';
        var knownEnd = HasKnownEnd(cells, end);
        string value;
        if (knownStart && knownEnd) value = Range(start, end);
        else if (knownStart) value = "З " + Clock(start);
        else if (knownEnd) value = "До " + Clock(end, true);
        else value = "Час невідомий";
        if (end > 48 && knownEnd) headline += " · до завтра";
        return new Indicator(cells[slot], tooltip, headline, value, Following(cells, end), reminderAt);
    }

    private static string Following(string cells, int start)
    {
        if (!HasKnownEnd(cells, start)) return "Далі немає даних";
        var end = PeriodEnd(cells, start);
        var knownEnd = HasKnownEnd(cells, end);
        var period = knownEnd ? Range(start, end) : "з " + Clock(start);
        var day = start >= 48 ? " завтра" : knownEnd && end > 48 ? " до завтра" : "";
        var state = cells[start] == '+' ? "заживлення" : cells[start] == '-' ? "відключення" : "можливе заживлення";
        return "Потім " + period + day + " · " + state;
    }

    private static string Range(int start, int end) { return Clock(start) + " – " + Clock(end, true); }

    private static string Clock(int slot, bool end = false)
    {
        var part = slot % 48;
        if (end && part == 0 && slot > 0) return "24:00";
        return string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}", part / 2, part % 2 * 30);
    }
}
