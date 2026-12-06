using System.Text.Json.Serialization;

namespace Skua.Core.Models;

public sealed record AqwTrackedQuest(
    int Id,
    string Name,
    string Category,
    bool IsWeekly,
    bool IsMemberOnly,
    string ScriptRelativePath);

public sealed class AccountDailySnapshot
{
    [JsonPropertyName("Username")]
    public string Username { get; set; } = string.Empty;

    [JsonPropertyName("IsMember")]
    public bool IsMember { get; set; }

    [JsonPropertyName("CheckedAtUtc")]
    public DateTime CheckedAtUtc { get; set; }

    [JsonPropertyName("CompletedQuestIds")]
    public List<int> CompletedQuestIds { get; set; } = new();

    [JsonPropertyName("LooProgressValue")]
    public int LooProgressValue { get; set; }
}

public static class AqwDailyCatalog
{
    public static readonly IReadOnlyList<AqwTrackedQuest> Quests =
    [
        new(2091, "Mine Crafting", "Resources & Misc", false, false, @"Dailies\MineCrafting.cs"),
        new(2098, "Hard Core Metals", "Resources & Misc", false, true, @"Dailies\HardCoreMetals[Mem].cs"),
        new(802,  "Elders' Blood", "Resources & Misc", false, false, @"Dailies\EldersBlood.cs"),
        new(803,  "Sparrow's Blood", "Resources & Misc", false, false, @"Dailies\SparrowsBlood.cs"),
        new(3075, "Doom Member Free Spin", "Resources & Misc", false, true, @"Dailies\WheelofDoom.cs"),
        new(3076, "Doom Free Weekly Spin", "Resources & Misc", true, false, @"Dailies\WheelofDoom.cs"),
        new(1239, "Free Member Magic Keys", "Resources & Misc", false, true, @"Dailies\FreeDailyBoost[Mem].cs"),
        new(10047,"A Grain of Dirt", "Resources & Misc", false, false, @"Dailies\PearlOfNulgath.cs"),

        new(3759, "BeastMaster Challenge", "Classes & Factions", false, true, @"Dailies\BeastMasterChallenge[Mem].cs"),
        new(3827, "Shadow Shield (Daily)", "Classes & Factions", false, false, @"Dailies\ShadowShroud.cs"),
        new(3965, "Glacera Ice Token (Cryomancer)", "Classes & Factions", false, false, @"Dailies\Cryomancer.cs"),
        new(3596, "Embrace Your Chaos", "Classes & Factions", false, false, @"Dailies\DagesScrollFragment.cs"),

        new(7156, "Heart of Servitude", "Lord of Order", false, false, @"Dailies\LordOfOrder.cs"),
        new(7157, "Spirit of Justice", "Lord of Order", false, false, @"Dailies\LordOfOrder.cs"),
        new(7158, "Purification of Chaos", "Lord of Order", false, false, @"Dailies\LordOfOrder.cs"),
        new(7159, "Steadfast Will", "Lord of Order", false, false, @"Dailies\LordOfOrder.cs"),
        new(7160, "Strike of Order", "Lord of Order", false, false, @"Dailies\LordOfOrder.cs"),
        new(7161, "Harmony", "Lord of Order", false, false, @"Dailies\LordOfOrder.cs"),
        new(7162, "Ordinance", "Lord of Order", false, false, @"Dailies\LordOfOrder.cs"),
        new(7163, "Axiom", "Lord of Order", false, false, @"Dailies\LordOfOrder.cs"),
        new(7164, "Blessing of Order", "Lord of Order", false, false, @"Dailies\LordOfOrder.cs"),
        new(7165, "The Final Challenge", "Lord of Order", false, false, @"Dailies\LordOfOrder.cs"),

        new(8152, "Ultra Ezrajal", "Daily Ultras", false, false, @"Ultras\UltraEzrajal.cs"),
        new(8153, "Ultra Warden", "Daily Ultras", false, false, @"Ultras\UltraWarden.cs"),
        new(8154, "Ultra Engineer", "Daily Ultras", false, false, @"Ultras\UltraEngineer.cs"),
        new(8245, "Ultra Tyndarius", "Daily Ultras", false, false, @"Ultras\UltraAvatarTyndarius.cs"),

        new(8300, "Champion Drakath", "Weekly Ultras", true, false, @"Ultras\ChampionDrakath.cs"),
        new(8397, "Ultra Drago", "Weekly Ultras", true, false, @"Ultras\UltraDrago.cs"),
        new(8547, "Ultra Dage", "Weekly Ultras", true, false, @"Ultras\UltraDage.cs"),
        new(8692, "Ultra Nulgath", "Weekly Ultras", true, false, @"Ultras\UltraNulgath.cs"),
        new(8746, "Ultra Darkon", "Weekly Ultras", true, false, @"Ultras\UltraDarkon.cs"),
        new(9173, "Ultra Speaker", "Weekly Ultras", true, false, @"Ultras\UltraSpeaker.cs"),
        new(10301,"Ultra Gramiel", "Weekly Ultras", true, false, @"Ultras\UltraGramiel.cs")
    ];

    private static readonly TimeZoneInfo EasternTz = GetEasternTimeZone();

    private static TimeZoneInfo GetEasternTimeZone()
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById("Eastern Standard Time");
        }
        catch
        {
            return TimeZoneInfo.CreateCustomTimeZone("AE-EST", TimeSpan.FromHours(-5), "AE-EST", "AE-EST");
        }
    }

    public static DateTime GetCurrentDailyResetUtc(DateTime utcNow)
    {
        DateTime estNow = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utcNow, DateTimeKind.Utc), EasternTz);
        DateTime estMidnight = estNow.Date;
        return TimeZoneInfo.ConvertTimeToUtc(estMidnight, EasternTz);
    }

    public static DateTime GetNextDailyResetUtc(DateTime utcNow)
    {
        DateTime estNow = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utcNow, DateTimeKind.Utc), EasternTz);
        DateTime nextEstMidnight = estNow.Date.AddDays(1);
        return TimeZoneInfo.ConvertTimeToUtc(nextEstMidnight, EasternTz);
    }

    public static DateTime GetCurrentWeeklyResetUtc(DateTime utcNow)
    {
        DateTime estNow = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utcNow, DateTimeKind.Utc), EasternTz);
        int daysSinceFriday = ((int)estNow.DayOfWeek - (int)DayOfWeek.Friday + 7) % 7;
        DateTime lastFridayMidnight = estNow.Date.AddDays(-daysSinceFriday);
        return TimeZoneInfo.ConvertTimeToUtc(lastFridayMidnight, EasternTz);
    }

    public static DateTime GetNextWeeklyResetUtc(DateTime utcNow)
        => GetCurrentWeeklyResetUtc(utcNow).AddDays(7);

    public static bool IsQuestDoneNow(AccountDailySnapshot? snap, AqwTrackedQuest quest, DateTime utcNow)
    {
        if (snap is null || snap.CheckedAtUtc == default)
            return false;

        DateTime resetCutoff = quest.IsWeekly
            ? GetCurrentWeeklyResetUtc(utcNow)
            : GetCurrentDailyResetUtc(utcNow);

        if (snap.CheckedAtUtc < resetCutoff)
            return false;

        if (snap.CompletedQuestIds.Contains(quest.Id))
            return true;

        if (quest.Id >= 7156 && quest.Id <= 7165)
        {
            int targetVal = quest.Id - 7156 + 1;
            return snap.LooProgressValue >= targetVal;
        }

        return false;
    }

    public static string SanitizeFileName(string username)
    {
        if (string.IsNullOrWhiteSpace(username))
            return "unknown";
        char[] invalid = Path.GetInvalidFileNameChars();
        char[] chars = username.Trim().ToLowerInvariant()
            .Select(c => Array.IndexOf(invalid, c) >= 0 ? '_' : c)
            .ToArray();
        return new string(chars);
    }
}
