using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Skua.Plugin.EventTracker;

public sealed record AqwEventDefinition(
    string Id,
    string Name,
    int[] ActiveMonths,
    string ScriptFolder,
    string PrimaryScript,
    string HubMap,
    string Highlights,
    bool IsFriday13th = false,
    string[]? ReleaseKeywords = null);

public static class AqwEventCatalog
{
    public static readonly IReadOnlyList<AqwEventDefinition> Events =
    [
        new("frostvale", "Frostvale", [12, 1], @"Seasonal\Frostvale", @"Seasonal\Frostvale\Story\00DoAll.cs", "frostvale",
            "Frostvale Stories, Frostval Merges, Generosity Coins",
            ReleaseKeywords: ["frostval", "frostvale", "blizzy", "kezeroth", "winter"]),
        new("newyear", "New Year", [12, 1], @"Seasonal\NewYear", @"Seasonal\NewYear\Story\00DoAllNewYear.cs", "newyear",
            "New Year Story, Year Ball & Merges",
            ReleaseKeywords: ["new year", "newyear"]),
        new("nulgath_bday", "Nulgath's Birthday", [1], @"Seasonal\StaffBirthdays\Nulgath", "", "tercessuinotlim",
            "Nulgath Birthday Quests & Merges",
            ReleaseKeywords: ["nulgath"]),
        new("akiba_ny", "Akiba New Year (Lunar)", [1, 2], @"Seasonal\AkibaNewYear", @"Seasonal\AkibaNewYear\AkibaNewYear0DoAll.cs", "akibacny",
            "Akiba CNY Story & Seasonal Merges",
            ReleaseKeywords: ["akiba", "lunar", "chinese new year"]),
        new("heros_heart", "Hero's Heart Day", [2], @"Seasonal\HerosHeartDay", @"Seasonal\HerosHeartDay\Fezzini.cs", "love",
            "Fezzini, Love Spell, Wheel of Love",
            ReleaseKeywords: ["hero's heart", "heros heart", "valentine", "fezzini"]),
        new("carnaval", "Carnaval", [2, 3], @"Seasonal\Carnaval", "", "carnaval",
            "Carnaval Story & Seasonal Drops",
            ReleaseKeywords: ["carnaval", "carnival"]),
        new("dage_bday", "Dage the Evil's Birthday", [3], @"Seasonal\StaffBirthdays\DageTheEvil", @"Seasonal\StaffBirthdays\DageTheEvil\00DoAll.cs", "darkbirthday",
            "Legion Birthday Story, Paragon & Merges",
            ReleaseKeywords: ["dage", "underworld", "legion birthday"]),
        new("lucky_day", "Lucky Day", [3], @"Seasonal\LuckyDay", @"Seasonal\LuckyDay\Pooka.cs", "luck",
            "Pooka Story, Golden Clover & Lucky Merges",
            ReleaseKeywords: ["lucky day", "st. patrick", "pooka", "clover"]),
        new("grenwog", "Grenwog (Easter)", [3, 4], @"Seasonal\Grenwog(Easter)", @"Seasonal\Grenwog(Easter)\Grenstory.cs", "grenwog",
            "Grenwog Story, Egg Hunts & Merge",
            ReleaseKeywords: ["grenwog", "easter"]),
        new("april_fools", "April Fools", [4], @"Seasonal\AprilFools", @"Seasonal\AprilFools\MeateorHunt.cs", "aprilfools",
            "DERP! Badge, Meateor Hunt, Super SLAYIN",
            ReleaseKeywords: ["april fools", "derp", "meateor"]),
        new("earth_day", "Earth Day", [4], @"Seasonal\EarthDay", "", "earthday",
            "Earth Day Seasonal Quests",
            ReleaseKeywords: ["earth day"]),
        new("solar_ny", "Solar New Year (Songkran)", [4], @"Seasonal\SolarNewYear", "", "songkran",
            "Solar New Year Seasonal Farming",
            ReleaseKeywords: ["songkran", "solar new year"]),
        new("may_4th", "May the 4th", [5], @"Seasonal\MayThe4th", @"Seasonal\MayThe4th\DarkLord.cs", "murdermoon",
            "Dark Lord Class, Murder Moon Story & Merge",
            ReleaseKeywords: ["may the 4th", "dark lord", "murder moon"]),
        new("summer_break", "Summer Break", [6, 7, 8], @"Seasonal\SummerBreak", @"Seasonal\SummerBreak\BlazingBeach.cs", "summerbreak",
            "Blazing Beach, Burning Beach, Luna Cove",
            ReleaseKeywords: ["summer", "blazing beach", "burning beach"]),
        new("fathers_day", "Father's Day", [6], @"Seasonal\FathersDay", "", "nursery",
            "Father's Day Story & Rewards",
            ReleaseKeywords: ["father's day", "fathers day"]),
        new("yang_bday", "Yang's Birthday", [6], @"Seasonal\StaffBirthdays\Yang", "", "battleon",
            "Yang Birthday Quests"),
        new("frostval_july", "Frostval in July", [7], @"Seasonal\FrostvalInJuly", "", "frostvale",
            "Mid-Year Frostval Event & Drops",
            ReleaseKeywords: ["frostval in july"]),
        new("star_festival", "Star Festival (Tanabata)", [7], @"Seasonal\StarFestival", @"Seasonal\StarFestival\StarFestival.cs", "starfest",
            "Star Festival Story & Gifts",
            ReleaseKeywords: ["star festival", "tanabata"]),
        new("beleen_bday", "Beleen's Birthday", [7], @"Seasonal\StaffBirthdays\Beleen", "", "pinkmoon",
            "Beleen Birthday Quests"),
        new("indonesian_day", "Indonesian Independence Day", [8], @"Seasonal\IndonesianDay", @"Seasonal\IndonesianDay\Wentira.cs", "wentira",
            "Wentira, Kala & Royal Wentira Merge",
            ReleaseKeywords: ["indonesia", "wentira", "independence"]),
        new("back_to_school", "Back to School", [8, 9], @"Seasonal\BackToSchool", "", "classhall",
            "Back to School Seasonal Quests",
            ReleaseKeywords: ["back to school"]),
        new("bido_bday", "Bido's Birthday", [8], @"Seasonal\StaffBirthdays\Bido", "", "well",
            "Bido Birthday Quests"),
        new("tlapd", "Talk Like a Pirate Day (TLAPD)", [9, 10], @"Seasonal\TalkLikeaPirateDay", @"Seasonal\TalkLikeaPirateDay\CelestialPirateCommander[PollyRogers].cs", "pirates",
            "Polly Roger, Kaiju War, Pirate Stories & Merges",
            ReleaseKeywords: ["pirate", "tlapd", "polly roger"]),
        new("obrigado_brasil", "Obrigado Brasil", [9], @"Seasonal\ObrigadoBrasil", @"Seasonal\ObrigadoBrasil\IaraStory.cs", "iara",
            "Iara Story & Brazil Seasonal Drops",
            ReleaseKeywords: ["brasil", "brazil", "iara"]),
        new("mogloween", "Mogloween", [10, 11], @"Seasonal\Mogloween", @"Seasonal\Mogloween\00DoAllMogloweenStory.cs", "mogloween",
            "Mogloween Stories, Vampire Lord Class & Merges",
            ReleaseKeywords: ["mogloween", "halloween", "vampire"]),
        new("aqw_birthday", "AQW Birthday", [10, 11], @"Seasonal\AqwBirthday", "", "birthday",
            "AQW Anniversary Story & Shops",
            ReleaseKeywords: ["anniversary", "birthday"]),
        new("harvest_day", "Harvest Day", [11, 12], @"Seasonal\HarvestDay", @"Seasonal\HarvestDay\00DoAllHarvestDay.cs", "harvest",
            "Harvest Story, Turdraken & Harvest Merges",
            ReleaseKeywords: ["harvest", "thanksgiving", "turdraken"]),
        new("black_friday", "Black Friday", [11, 12], @"Seasonal\BlackFriday", @"Seasonal\BlackFriday\ShadowofDoom\00DoAll.cs", "blackfriday",
            "Shadow of Doom, Shadow Dragon Shinobi, Ebil Mega Mall",
            ReleaseKeywords: ["black friday", "cyber monday", "ebil"]),
        new("friday13th", "Friday the 13th", [], @"Seasonal\Friday13th", @"Seasonal\Friday13th\Story\00CompleteFriday13th.cs", "friday13th",
            "Friday 13th Stories & Merges (Active on Friday 13th months)", IsFriday13th: true,
            ReleaseKeywords: ["friday the 13th", "friday 13"]),
        new("eclipse", "Eclipse", [], @"Seasonal\Eclipse", "", "eclipse",
            "Special Eclipse Seasonal Event",
            ReleaseKeywords: ["eclipse"])
    ];

    public static DateTime GetAqwServerNow()
    {
        try
        {
            TimeZoneInfo tz = TimeZoneInfo.FindSystemTimeZoneById("Eastern Standard Time");
            return TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, tz);
        }
        catch
        {
            return DateTime.UtcNow.AddHours(-5);
        }
    }

    public static bool IsActiveInMonth(AqwEventDefinition ev, int year, int month)
    {
        if (ev.ActiveMonths.Contains(month))
            return true;

        if (ev.IsFriday13th && month is >= 1 and <= 12)
        {
            if (new DateTime(year, month, 13).DayOfWeek == DayOfWeek.Friday)
                return true;

            int prevMonth = month == 1 ? 12 : month - 1;
            int prevYear = month == 1 ? year - 1 : year;
            return new DateTime(prevYear, prevMonth, 13).DayOfWeek == DayOfWeek.Friday;
        }

        return false;
    }

    public static bool IsFriday13thCarryOver(int year, int month)
    {
        if (month is < 1 or > 12)
            return false;

        if (new DateTime(year, month, 13).DayOfWeek == DayOfWeek.Friday)
            return false;

        int prevMonth = month == 1 ? 12 : month - 1;
        int prevYear = month == 1 ? year - 1 : year;
        return new DateTime(prevYear, prevMonth, 13).DayOfWeek == DayOfWeek.Friday;
    }

    public static List<DateTime> GetFriday13thDatesInYear(int year)
    {
        List<DateTime> dates = [];
        for (int m = 1; m <= 12; m++)
        {
            DateTime d = new(year, m, 13);
            if (d.DayOfWeek == DayOfWeek.Friday)
                dates.Add(d);
        }
        return dates;
    }

    public static string FormatMonths(AqwEventDefinition ev, int year)
    {
        if (ev.IsFriday13th)
        {
            List<DateTime> f13 = GetFriday13thDatesInYear(year);
            return f13.Count > 0
                ? $"Fri 13th: {string.Join(", ", f13.Select(d => d.ToString("MMM d", CultureInfo.InvariantCulture)))}"
                : "Friday the 13th";
        }

        if (ev.ActiveMonths.Length == 0)
            return "Special / Occasional";

        if (ev.ActiveMonths.Length == 1)
            return CultureInfo.InvariantCulture.DateTimeFormat.GetAbbreviatedMonthName(ev.ActiveMonths[0]);

        return string.Join(" - ", ev.ActiveMonths.Select(m => CultureInfo.InvariantCulture.DateTimeFormat.GetAbbreviatedMonthName(m)));
    }

    public static bool MatchesLiveRelease(AqwEventDefinition ev, string liveTitle)
    {
        if (string.IsNullOrWhiteSpace(liveTitle))
            return false;

        if (liveTitle.Contains(ev.Name, StringComparison.OrdinalIgnoreCase))
            return true;

        if (ev.ReleaseKeywords is null)
            return false;

        foreach (string kw in ev.ReleaseKeywords)
        {
            if (!string.IsNullOrWhiteSpace(kw) && liveTitle.Contains(kw, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }
}
