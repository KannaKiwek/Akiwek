using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Skua.Core.Models;

namespace Skua.Plugin.ArmyHub;

public sealed record ArmyProgressionItem(
    string Id,
    string Category,
    string Name,
    string Subtitle,
    string ScriptPath,
    string MapName,
    int CheckSlot = 0,
    int CheckValue = 0,
    string CheckItemName = "",
    bool RequireMembership = false);

public static class ArmyProgressionCatalog
{
    private sealed record SeasonalEventSeed(
        string Name,
        int[] ActiveMonths,
        string Folder,
        string PrimaryScript,
        string MapName,
        bool IsFriday13th = false);

    private static readonly SeasonalEventSeed[] _seasonalEvents =
    [
        new("Frostvale", [12, 1], @"Seasonal\Frostvale", @"Seasonal\Frostvale\Story\00DoAll.cs", "frostvale"),
        new("New Year", [12, 1], @"Seasonal\NewYear", @"Seasonal\NewYear\Story\00DoAllNewYear.cs", "newyear"),
        new("Harvest Day", [11, 12], @"Seasonal\HarvestDay", @"Seasonal\HarvestDay\00DoAllHarvestDay.cs", "harvest"),
        new("Black Friday", [11, 12], @"Seasonal\BlackFriday", @"Seasonal\BlackFriday\ShadowofDoom\00DoAll.cs", "blackfriday"),
        new("Friday the 13th", [], @"Seasonal\Friday13th", @"Seasonal\Friday13th\Story\00CompleteFriday13th.cs", "friday13th", IsFriday13th: true),
        new("Akiba New Year", [1, 2], @"Seasonal\AkibaNewYear", @"Seasonal\AkibaNewYear\AkibaNewYear0DoAll.cs", "akibacny"),
        new("Hero's Heart Day", [2], @"Seasonal\HerosHeartDay", @"Seasonal\HerosHeartDay\Fezzini.cs", "love"),
        new("Dage's Birthday", [3], @"Seasonal\StaffBirthdays\DageTheEvil", @"Seasonal\StaffBirthdays\DageTheEvil\00DoAll.cs", "darkbirthday"),
        new("Lucky Day", [3], @"Seasonal\LuckyDay", @"Seasonal\LuckyDay\Pooka.cs", "luck"),
        new("Grenwog (Easter)", [3, 4], @"Seasonal\Grenwog(Easter)", @"Seasonal\Grenwog(Easter)\Grenstory.cs", "grenwog"),
        new("April Fools", [4], @"Seasonal\AprilFools", @"Seasonal\AprilFools\MeateorHunt.cs", "aprilfools"),
        new("May the 4th", [5], @"Seasonal\MayThe4th", @"Seasonal\MayThe4th\DarkLord.cs", "murdermoon"),
        new("Summer Break", [6, 7, 8], @"Seasonal\SummerBreak", @"Seasonal\SummerBreak\BlazingBeach.cs", "summerbreak"),
        new("Indonesian Independence Day", [8], @"Seasonal\IndonesianDay", @"Seasonal\IndonesianDay\Wentira.cs", "wentira"),
        new("Talk Like a Pirate Day", [9, 10], @"Seasonal\TalkLikeaPirateDay", @"Seasonal\TalkLikeaPirateDay\CelestialPirateCommander[PollyRogers].cs", "pirates"),
        new("Mogloween", [10, 11], @"Seasonal\Mogloween", @"Seasonal\Mogloween\00DoAllMogloweenStory.cs", "mogloween")
    ];

    public static List<ArmyProgressionItem> BuildAll()
    {
        List<ArmyProgressionItem> items = [];
        items.AddRange(BuildMonthlyEvents());
        items.AddRange(GetClasses());
        items.AddRange(GetBadges());
        items.AddRange(GetForgeEnhancements());
        items.AddRange(GetBoostGear());
        items.AddRange(GetUltraBosses());
        return items;
    }

    private static IEnumerable<ArmyProgressionItem> BuildMonthlyEvents()
    {
        DateTime serverNow = GetEstNow();
        int m = serverNow.Month;
        int y = serverNow.Year;
        int prevM = m == 1 ? 12 : m - 1;
        int prevY = m == 1 ? y - 1 : y;

        foreach (SeasonalEventSeed ev in _seasonalEvents)
        {
            bool active = ev.ActiveMonths.Contains(m)
                || (ev.IsFriday13th && (new DateTime(y, m, 13).DayOfWeek == DayOfWeek.Friday
                    || new DateTime(prevY, prevM, 13).DayOfWeek == DayOfWeek.Friday));

            string badge = active ? "AKTIF BULAN INI" : "Off-Season";
            yield return new ArmyProgressionItem(
                $"ev_{ev.MapName}",
                "Event Bulanan",
                ev.Name,
                $"{badge} • Map /{ev.MapName} • {ev.PrimaryScript}",
                ev.PrimaryScript,
                ev.MapName,
                0,
                0,
                string.Empty);
        }
    }

    private static IEnumerable<ArmyProgressionItem> GetClasses() =>
    [
        Class("cls_vhl", "Void Highlord", "Endgame Solo & DPS Tank", @"Nation\VHL\0VoidHighlord.cs", "tercessuinotlim"),
        Class("cls_lr", "Legion Revenant", "Top Tier AOE, Support & Ultra Taunter", @"Legion\Revenant\0LegionRevenant.cs", "underworld"),
        Class("cls_loo", "Lord Of Order", "Essential 4-Man Ultra Support (Daily Chain)", @"Dailies\LordOfOrder.cs", "battleon"),
        Class("cls_ap", "ArchPaladin", "Essential Ultra Healer / Damage Reduction", @"Good\ArchPaladin.cs", "darkthronehub"),
        Class("cls_dot", "Dragon of Time", "HP Scaling DPS & Forge Quest Prerequisite", @"Other\Classes\DragonOfTime.cs", "classhall"),
        Class("cls_ai", "Arcana Invoker", "Top Endgame DPS / AOE (Non-Insignia)", @"Other\Classes\ArcanaInvoker[Non-Insignia].cs", "arcana"),
        Class("cls_bb", "Blaze Binder", "Fast Early-Mid AOE Farmer", @"Other\Classes\BlazeBinder.cs", "fireforge"),
        Class("cls_shaman", "Shaman", "Arcangrove REP AOE Farmer", @"Other\Classes\Shaman.cs", "arcangrove"),
        Class("cls_fb", "Frostval Barbarian", "Seasonal Haste/Crit Buffer & Farmer", @"Seasonal\Frostvale\FrostvalBarbarian.cs", "frostvale"),
        Class("cls_vpl", "Vampire Lord", "Seasonal Mogloween Speed Farmer", @"Seasonal\Mogloween\VampireLord(Class).cs", "mogloween"),
        Class("cls_dl", "Dark Lord", "Seasonal May 4th AOE Farmer", @"Seasonal\MayThe4th\DarkLord.cs", "murdermoon"),
        Class("cls_cryo", "Cryomancer", "Daily Token Solo Burst Class", @"Dailies\Cryomancer.cs", "frozenruins"),
        Class("cls_all", "All Non-Member Classes (Do All)", "Master script seluruh class di ClassLengkap.cs", @"Other\Classes\ClassLengkap.cs", "battleon", checkOwnItem: false)
    ];

    private static ArmyProgressionItem Class(string id, string name, string sub, string script, string map, bool checkOwnItem = true)
        => new(id, "Farming Class", name, sub, script, map, 0, 0, checkOwnItem ? name : string.Empty);

    private static IEnumerable<ArmyProgressionItem> GetBadges() =>
    [
        Badge("bdg_celestial", "Celestial Champion", "Battleon Celestial Arena badge", @"Other\Badges\CelestialChampion.cs", "celestialarena"),
        Badge("bdg_vhl", "Void Highlord Badge", "Character Page badge (requires VHL)", @"Other\Badges\VoidHighlordBadge.cs", "tercessuinotlim", "Void Highlord"),
        Badge("bdg_skypirate", "Sky Pirate Slayer", "Sky Pirate Saga badge", @"Other\Badges\SkyPirateSlayerBadge.cs", "airship"),
        Badge("bdg_storyarc", "Story ARC Badges", "Major AQW Saga completion badges", @"Other\Badges\StoryARC.cs", "battleon"),
        Badge("bdg_derp", "DERP! Badge", "Seasonal April Fools badge", @"Seasonal\AprilFools\DERP!Badge.cs", "aprilfools"),
        Badge("bdg_ssj", "Super SLAYIN Badge", "Seasonal April Fools Dragon Ball badge", @"Seasonal\AprilFools\SuperSLAYIN'Badge(GardenQuest).cs", "gardenquest"),
        Badge("bdg_nusantara", "Nusantara Bosses Badge", "Seasonal Indonesian Independence Day badge", @"Seasonal\IndonesianDay\NusantaraBossesBadge.cs", "kala"),
        Badge("bdg_all", "Badge Lengkap (Do All)", "Master script koleksi seluruh badge", @"Other\Badges\BadgeLengkap.cs", "battleon")
    ];

    private static ArmyProgressionItem Badge(string id, string name, string sub, string script, string map, string checkItem = "")
        => new(id, "Badges", name, sub, script, map, 0, 0, checkItem);

    private static IEnumerable<ArmyProgressionItem> GetForgeEnhancements() =>
    [
        Forge("frg_lacerate", "Forge Weapon: Lacerate", "Quest [8739] • Slot 10 >= 4", 10, 4),
        Forge("frg_smite", "Forge Weapon: Smite", "Quest [8740] • Slot 283 >= 31", 283, 31),
        Forge("frg_praxis", "Forge Weapon: Praxis", "Quest [9171] • Slot 278 >= 11", 278, 11),
        Forge("frg_valiance", "Forge Weapon: Hero's Valiance", "Quest [8741] • Slot 327 >= 11", 327, 11),
        Forge("frg_elysium", "Forge Weapon: Elysium", "Quest [8821] • Slot 400 >= 9", 400, 9),
        Forge("frg_acheron", "Forge Weapon: Acheron", "Quest [8820] • Slot 412 >= 23", 412, 23),
        Forge("frg_dauntless", "Forge Weapon: Dauntless", "Quest [9172] • Slot 488 >= 22", 488, 22),
        Forge("frg_ravenous", "Forge Weapon: Ravenous", "Quest [9560] • Slot 544 >= 6", 544, 6),
        Forge("frg_vainglory", "Forge Cape: Vainglory", "Quest [8744] • Slot 468 >= 2", 468, 2),
        Forge("frg_avarice", "Forge Cape: Avarice", "Quest [8745] • Slot 468 >= 3", 468, 3),
        Forge("frg_penitence", "Forge Cape: Penitence", "Quest [8822] • Slot 468 >= 4", 468, 4),
        Forge("frg_lament", "Forge Cape: Lament", "Quest [8823] • Slot 468 >= 5", 468, 5),
        Forge("frg_vim", "Forge Helm: Vim, Ether", "Quest [8824] • Slot 472 >= 2", 472, 2),
        Forge("frg_examen", "Forge Helm: Examen, Ether", "Quest [8825] • Slot 472 >= 3", 472, 3),
        Forge("frg_anima", "Forge Helm: Anima, Clairvoyance", "Quest [8826] • Slot 472 >= 4", 472, 4),
        Forge("frg_pneuma", "Forge Helm: Pneuma, Clairvoyance", "Quest [8827] • Slot 472 >= 5", 472, 5)
    ];

    private static ArmyProgressionItem Forge(string id, string name, string sub, int slot, int val)
        => new(id, "Forge Enh", name, sub, @"Enhancement\UnlockForgeEnhancements.cs", "forge", slot, val, string.Empty);

    private static IEnumerable<ArmyProgressionItem> GetBoostGear() =>
    [
        Boost("bst_nsod", "Necrotic Sword of Doom (+51% All)", "Essential 51% All damage weapon", @"Evil\NSoD\0NecroticSwordOfDoom.cs", "shadowfall", "Necrotic Sword of Doom"),
        Boost("bst_apotheosis", "Exalted Apotheosis (+51% All)", "TimeInn Ultra daily weapon (+51% All)", @"Other\Weapons\ExaltedApotheosisPreReqs.cs", "timeinn", "Exalted Apotheosis"),
        Boost("bst_bboa", "Burning Blade of Abezeth (+30% All)", "Starter 30% All boost weapon", @"Other\Weapons\BurningBladeOfAbezeth.cs", "celestialarena", "Burning Blade of Abezeth"),
        Boost("bst_polly", "Polly Roger (+30% Tagged Pet)", "Seasonal TLAPD pet (+30% to main monster types)", @"Seasonal\TalkLikeaPirateDay\CelestialPirateCommander[PollyRogers].cs", "pirates", "Polly Roger"),
        Boost("bst_awe", "Cape of Awe (+25% REP/XP/Gold/CP)", "Quick farm boost cape", @"Other\Armor\CapeOfAwe.cs", "museum", "Cape of Awe"),
        Boost("bst_blod", "Blinding Light of Destiny (+75% Undead)", "Essential Undead damage weapon + NSoD prereq", @"Good\BLoD\TheBlindingLightofDestiny.cs", "necropolis", "Blinding Light of Destiny"),
        Boost("bst_sdka", "Sepulchure's DoomKnight Armor (+51% Human)", "Member shortcut for NSoD Void Aura", @"Evil\SepulchuresOriginalHelm.cs", "necropolis", "Sepulchure's DoomKnight Armor", true),
        Boost("bst_awescended", "Awescended (+50% CP/Gold/REP/XP)", "Endgame omni-boost armor", @"Other\Armor\Awescended.cs", "museum", "Awescended")
    ];

    private static ArmyProgressionItem Boost(string id, string name, string sub, string script, string map, string checkItem, bool mem = false)
        => new(id, "Boost Gear", name, sub, script, map, 0, 0, checkItem, mem);

    private static IEnumerable<ArmyProgressionItem> GetUltraBosses() =>
    [
        Ultra("ult_ezrajal", "Ultra Ezrajal (Daily)", "TimeInn Insignia", @"Ultras\UltraEzrajal.cs", "ultraezrajal"),
        Ultra("ult_warden", "Ultra Warden (Daily)", "TimeInn Insignia", @"Ultras\UltraWarden.cs", "ultrawarden"),
        Ultra("ult_engineer", "Ultra Engineer (Daily)", "TimeInn Insignia", @"Ultras\UltraEngineer.cs", "ultraengineer"),
        Ultra("ult_tyndarius", "Ultra Tyndarius (Daily)", "Avatar Tyndarius Insignia", @"Ultras\UltraAvatarTyndarius.cs", "ultratyndarius"),
        Ultra("ult_drakath", "Champion Drakath (Weekly)", "Drakath Insignia", @"Ultras\ChampionDrakath.cs", "championdrakath"),
        Ultra("ult_drago", "Ultra Drago (Weekly)", "King Drago Insignia", @"Ultras\UltraDrago.cs", "ultradrago"),
        Ultra("ult_dage", "Ultra Dage (Weekly)", "Dage Insignia", @"Ultras\UltraDage.cs", "ultradage"),
        Ultra("ult_nulgath", "Ultra Nulgath (Weekly)", "Nulgath Insignia", @"Ultras\UltraNulgath.cs", "ultranulgath"),
        Ultra("ult_darkon", "Ultra Darkon (Weekly)", "Darkon Insignia", @"Ultras\UltraDarkon.cs", "ultradarkon"),
        Ultra("ult_speaker", "Ultra Speaker (Weekly)", "Malgor Insignia", @"Ultras\UltraSpeaker.cs", "ultraspeaker"),
        Ultra("ult_gramiel", "Ultra Gramiel (Weekly)", "Gramiel Insignia", @"Ultras\UltraGramiel.cs", "ultragramiel")
    ];

    private static ArmyProgressionItem Ultra(string id, string name, string sub, string script, string map)
        => new(id, "Ultra Bosses", name, sub, script, map);

    private static DateTime GetEstNow()
    {
        try
        {
            return TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("Eastern Standard Time"));
        }
        catch
        {
            return DateTime.UtcNow.AddHours(-5);
        }
    }
}
