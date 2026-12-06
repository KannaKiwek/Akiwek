using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Skua.Core.Models;

namespace Skua.Plugin.ArmyHub;

public static class ArmyCompCatalog
{
    private static readonly JsonSerializerOptions _jsonOptions = new() { WriteIndented = true };

    private static string UserCompsFile => Path.Combine(ClientFileSources.SkuaDIR, "army_comps.json");

    public static List<ArmyCompPreset> LoadAllPresets()
    {
        List<ArmyCompPreset> defaults = GetBuiltInPresets();
        try
        {
            if (!File.Exists(UserCompsFile))
                return defaults;

            string json = File.ReadAllText(UserCompsFile);
            List<ArmyCompPreset>? custom = JsonSerializer.Deserialize<List<ArmyCompPreset>>(json);
            if (custom == null || custom.Count == 0)
                return defaults;

            Dictionary<string, ArmyCompPreset> merged = defaults.ToDictionary(p => p.Id, p => p, StringComparer.OrdinalIgnoreCase);
            foreach (ArmyCompPreset p in custom)
            {
                if (!string.IsNullOrWhiteSpace(p.Id))
                    merged[p.Id] = p;
            }
            return merged.Values.ToList();
        }
        catch
        {
            return defaults;
        }
    }

    public static void SavePreset(ArmyCompPreset preset)
    {
        List<ArmyCompPreset> current = LoadAllPresets();
        int idx = current.FindIndex(p => string.Equals(p.Id, preset.Id, StringComparison.OrdinalIgnoreCase));
        if (idx >= 0)
            current[idx] = preset;
        else
            current.Add(preset);

        Directory.CreateDirectory(ClientFileSources.SkuaDIR);
        File.WriteAllText(UserCompsFile, JsonSerializer.Serialize(current, _jsonOptions));
    }

    private static ArmyRoleAssignment Role(int slot, string role, string cls, string pot, int minStock = 20, string wpn = "", string helm = "", string cape = "")
    {
        return new ArmyRoleAssignment
        {
            SlotIndex = slot,
            RoleName = role,
            ClassName = cls,
            PotionOrScroll = pot,
            MinConsumableStock = minStock,
            WeaponName = wpn,
            HelmName = helm,
            CapeName = cape,
            SkillMode = "Base"
        };
    }

    public static List<ArmyCompPreset> GetBuiltInPresets() =>
    [
        new ArmyCompPreset
        {
            Id = "ultra_speaker",
            Name = "Ultra Speaker (4-Man)",
            Category = "Ultra Boss",
            MapName = "ultraspeaker",
            ScriptPath = @"Ultras\UltraSpeaker.cs",
            Notes = "Standard taunt rotation: LR + AP + LOO + VDK/SC.",
            Roles =
            [
                Role(1, "Taunt 1 / DPS", "Legion Revenant", "Scroll of Enrage", 30),
                Role(2, "Taunt 2 / Tank", "ArchPaladin", "Scroll of Enrage", 30),
                Role(3, "Support / Buff", "Lord Of Order", "Potent Honor Potion", 10),
                Role(4, "Taunt 3 / Debuff", "Verus DoomKnight", "Scroll of Enrage", 30)
            ]
        },
        new ArmyCompPreset
        {
            Id = "ultra_dage",
            Name = "Ultra Dage (4-Man)",
            Category = "Ultra Boss",
            MapName = "ultradage",
            ScriptPath = @"Ultras\UltraDage.cs",
            Notes = "Health Vamp / Lifesteal recommended (NO heal!).",
            Roles =
            [
                Role(1, "DPS / Decay", "Chaos Avenger", "Scroll of Life Steal", 25),
                Role(2, "DPS / Debuff", "Legion Revenant", "Scroll of Enrage", 25),
                Role(3, "DPS / Debuff", "Verus DoomKnight", "Scroll of Life Steal", 25),
                Role(4, "Tank / Lifesteal", "Void Highlord", "Scroll of Life Steal", 25)
            ]
        },
        new ArmyCompPreset
        {
            Id = "ultra_nulgath",
            Name = "Ultra Nulgath (4-Man)",
            Category = "Ultra Boss",
            MapName = "ultranulgath",
            ScriptPath = @"Ultras\UltraNulgath.cs",
            Notes = "Focus Overfiend Blade first + Enrage loop.",
            Roles =
            [
                Role(1, "Loop Taunt 1", "Legion Revenant", "Scroll of Enrage", 30),
                Role(2, "Loop Taunt 2", "ArchPaladin", "Scroll of Enrage", 30),
                Role(3, "Support", "Lord Of Order", "Fate Tonic", 10),
                Role(4, "Main DPS", "Chaos Avenger", "Potent Battle Elixir", 10)
            ]
        },
        new ArmyCompPreset
        {
            Id = "ultra_darkon",
            Name = "Ultra Darkon (4-Man)",
            Category = "Ultra Boss",
            MapName = "ultradarkon",
            ScriptPath = @"Ultras\UltraDarkon.cs",
            Notes = "2-taunt cycle (LR + SC/CAV) + AP/LOO heals.",
            Roles =
            [
                Role(1, "Taunt 1", "Legion Revenant", "Scroll of Enrage", 30),
                Role(2, "Main DPS / Taunt 2", "LightCaster", "Potent Malevolence Elixir", 10),
                Role(3, "Heal / Seal", "ArchPaladin", "Potent Battle Elixir", 10),
                Role(4, "Quixotic Support", "Lord Of Order", "Fate Tonic", 10)
            ]
        },
        new ArmyCompPreset
        {
            Id = "ultra_drago",
            Name = "Ultra Drago (4-Man)",
            Category = "Ultra Boss",
            MapName = "ultradrago",
            ScriptPath = @"Ultras\UltraDrago.cs",
            Notes = "Kill Executioner -> Bowmaster -> King Drago.",
            Roles =
            [
                Role(1, "Taunt / Debuff", "Legion Revenant", "Scroll of Enrage", 25),
                Role(2, "Heal / Seal", "ArchPaladin", "Potent Battle Elixir", 10),
                Role(3, "Support", "Lord Of Order", "Fate Tonic", 10),
                Role(4, "Main DPS", "Chaos Avenger", "Potent Battle Elixir", 10)
            ]
        },
        new ArmyCompPreset
        {
            Id = "champion_drakath",
            Name = "Champion Drakath (4-Man)",
            Category = "Ultra Boss",
            MapName = "championdrakath",
            ScriptPath = @"Ultras\ChampionDrakath.cs",
            Notes = "Single taunter every phase threshold (2M/10M/etc.).",
            Roles =
            [
                Role(1, "Dedicated Taunter", "Chaos Avenger", "Scroll of Enrage", 40),
                Role(2, "Support", "Lord Of Order", "Fate Tonic", 10),
                Role(3, "Heal / Seal", "ArchPaladin", "Potent Battle Elixir", 10),
                Role(4, "Burst DPS", "Legion Revenant", "Potent Malevolence Elixir", 10)
            ]
        },
        new ArmyCompPreset
        {
            Id = "ultra_gramiel",
            Name = "Ultra Gramiel (4-Man)",
            Category = "Ultra Boss",
            MapName = "ultragramiel",
            ScriptPath = @"Ultras\UltraGramiel.cs",
            Notes = "Synchronized crystal smash + shatter cycle.",
            Roles =
            [
                Role(1, "Crystal / DPS", "Legion Revenant", "Scroll of Enrage", 25),
                Role(2, "Support", "Lord Of Order", "Fate Tonic", 10),
                Role(3, "Heal / Seal", "ArchPaladin", "Potent Battle Elixir", 10),
                Role(4, "Main DPS", "Void Highlord", "Potent Battle Elixir", 10)
            ]
        },
        new ArmyCompPreset
        {
            Id = "timeinn_trio",
            Name = "TimeInn Daily Trio (Ezrajal / Warden / Engineer)",
            Category = "Daily Ultra",
            MapName = "timeinn",
            ScriptPath = @"Ultras\UltraEngineer.cs",
            Notes = "High-speed daily Exalted Insignia / Apotheosis clear.",
            Roles =
            [
                Role(1, "AOE / Decay", "Legion Revenant", "Potent Malevolence Elixir", 5),
                Role(2, "Support", "Lord Of Order", "Fate Tonic", 5),
                Role(3, "Heal / Tank", "ArchPaladin", "Potent Battle Elixir", 5),
                Role(4, "Burst DPS", "Void Highlord", "Potent Battle Elixir", 5)
            ]
        },
        new ArmyCompPreset
        {
            Id = "ultra_tyndarius",
            Name = "Ultra Tyndarius (4-Man)",
            Category = "Daily Ultra",
            MapName = "ultratyndarius",
            ScriptPath = @"Ultras\UltraAvatarTyndarius.cs",
            Notes = "Focus Orbs first with AOE taunt.",
            Roles =
            [
                Role(1, "Orb / Boss Taunt", "Legion Revenant", "Scroll of Enrage", 20),
                Role(2, "Heal / Seal", "ArchPaladin", "Potent Battle Elixir", 5),
                Role(3, "Support", "Lord Of Order", "Fate Tonic", 5),
                Role(4, "Main DPS", "Chaos Avenger", "Potent Battle Elixir", 5)
            ]
        },
        new ArmyCompPreset
        {
            Id = "aoe_farm_4man",
            Name = "4-Man AOE Resource Farm",
            Category = "Farming",
            MapName = "icestormarena",
            ScriptPath = "",
            Notes = "Fast multi-target clear for reagents, XP, Class Points & Gold.",
            Roles =
            [
                Role(1, "Main AOE 1", "Legion Revenant", "", 0),
                Role(2, "Main AOE 2", "ArchMage", "", 0),
                Role(3, "Buffer / Haste", "Lord Of Order", "", 0),
                Role(4, "AOE Backup", "Blaze Binder", "", 0)
            ]
        },
        new ArmyCompPreset
        {
            Id = "boss_burn_4man",
            Name = "4-Man Boss Burn (Single Target)",
            Category = "Farming",
            MapName = "tercessuinotlim",
            ScriptPath = "",
            Notes = "Maximum single-target melt for boss drops & badges.",
            Roles =
            [
                Role(1, "Main DPS 1", "Void Highlord", "", 0),
                Role(2, "Main DPS 2", "Chaos Avenger", "", 0),
                Role(3, "Debuff / Buff", "Legion Revenant", "", 0),
                Role(4, "Buffer / Crit", "Lord Of Order", "", 0)
            ]
        },
        new ArmyCompPreset
        {
            Id = "seasonal_story_push",
            Name = "Seasonal / Story / Badge Push",
            Category = "Event & Story",
            MapName = "frostvale",
            ScriptPath = @"Seasonal\Frostvale\Story\00DoAll.cs",
            Notes = "Fast room clear + sustain across mixed mobs & story bosses.",
            Roles =
            [
                Role(1, "Story Carry 1", "Legion Revenant", "", 0),
                Role(2, "Story Carry 2", "ArchPaladin", "", 0),
                Role(3, "Buff Support", "Lord Of Order", "", 0),
                Role(4, "Solo Burst", "Void Highlord", "", 0)
            ]
        }
    ];
}
