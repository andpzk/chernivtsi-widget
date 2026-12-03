using System;
using System.Globalization;
using System.Linq;

internal sealed class RegionProfile
{
    internal static readonly RegionProfile Chernivtsi = new RegionProfile("chernivtsi", "Чернівці", GroupNumbers(12, ""));
    private static readonly string[] Subgroups = Enumerable.Range(1, 6)
        .SelectMany(i => new[] { i + ".1", i + ".2" }).ToArray();
    internal static readonly RegionProfile Vinnytsia = new RegionProfile("vinnytsia", "Вінницька область");

    internal static readonly RegionProfile[] All =
    {
        Chernivtsi,
        new RegionProfile("kyiv", "Київ", GroupNumbers(60, "")),
        new RegionProfile("kiivska-oblast", "Київська область"),
        Vinnytsia,
        new RegionProfile("dnipropetrovska-oblast", "Дніпропетровська область", GroupNumbers(18, ".1")),
        new RegionProfile("dnipro-dnem", "Дніпро · ДнЕМ", GroupNumbers(18, ".1")),
        new RegionProfile("dnipro-cek", "Дніпро · ЦЕК"),
        new RegionProfile("zhytomyrska-oblast", "Житомирська область"),
        new RegionProfile("zakarpatska-oblast", "Закарпатська область"),
        new RegionProfile("zaporizka-oblast", "Запорізька область"),
        new RegionProfile("ivano-frankivska-oblast", "Івано-Франківська область"),
        new RegionProfile("lvivska-oblast", "Львівська область"),
        new RegionProfile("odeska-oblast", "Одеська область"),
        new RegionProfile("poltavska-oblast", "Полтавська область"),
        new RegionProfile("rivnenska-oblast", "Рівненська область"),
        new RegionProfile("ternopilska-oblast", "Тернопільська область"),
        new RegionProfile("kharkivska-oblast", "Харківська область"),
        new RegionProfile("khmelnytska-oblast", "Хмельницька область"),
        new RegionProfile("cherkaska-oblast", "Черкаська область"),
        new RegionProfile("chernihivska-oblast", "Чернігівська область")
    };

    internal readonly string Id;
    internal readonly string Name;
    internal readonly string[] Groups;

    private RegionProfile(string id, string name, string[] groups = null)
    {
        Id = id;
        Name = name;
        Groups = groups ?? Subgroups;
    }

    private static string[] GroupNumbers(int count, string suffix)
    {
        return Enumerable.Range(1, count).Select(i => i.ToString(CultureInfo.InvariantCulture) + suffix).ToArray();
    }
}

internal sealed class RegionSelection
{
    internal static readonly RegionSelection Default = new RegionSelection(RegionProfile.Chernivtsi, "12");
    internal readonly RegionProfile Region;
    internal readonly string Group;
    internal readonly string Key;
    internal string FeedGroup { get { return Region.Id == "kyiv" ? Group + ".1" : Group; } }

    internal RegionSelection(RegionProfile region, string group)
    {
        Region = region;
        Group = group;
        // Keep the existing selection and reminder keys compatible for Chernivtsi.
        Key = region == RegionProfile.Chernivtsi ? group : region.Id + ":" + group;
    }

    internal static RegionSelection Parse(string text)
    {
        var parts = text.Trim().Split(':');
        var region = parts.Length == 2 ? Array.Find(RegionProfile.All, item => item.Id == parts[0]) : RegionProfile.Chernivtsi;
        var group = parts[parts.Length - 1];
        return parts.Length <= 2 && region != null && Array.IndexOf(region.Groups, group) >= 0
            ? new RegionSelection(region, group) : null;
    }
}
