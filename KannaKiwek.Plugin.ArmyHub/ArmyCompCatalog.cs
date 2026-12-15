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
                {
                    // Prefer Ultrasv2 script paths if an older saved preset pointed to Ultras\*.cs and the v2 file exists
                    if (merged.TryGetValue(p.Id, out ArmyCompPreset? builtIn)
                        && p.ScriptPath.StartsWith(@"Ultras\", StringComparison.OrdinalIgnoreCase)
                        && builtIn.ScriptPath.StartsWith(@"Ultrasv2\", StringComparison.OrdinalIgnoreCase)
                        && File.Exists(Path.Combine(ClientFileSources.SkuaScriptsDIR, builtIn.ScriptPath)))
                    {
                        p.ScriptPath = builtIn.ScriptPath;
                    }
                    merged[p.Id] = p;
                }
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
            Id = "ultra_dailies_f2p",
            Name = "TimeInn + Tyndarius F2P Daily Run (4 Bosses)",
            Category = "Daily Ultra",
            MapName = "timeinn",
            ScriptPath = @"Ultrasv2\UltraDailies.cs",
            Notes = "Auto CounterAttack pause (Ezrajal) + Warden + Engineer Drone priority + Tyndarius Orbs + Auto Enh & Potions.",
            Roles =
            [
                Role(1, "Warden T1 / Tyn T1", "ArchPaladin", "Scroll of Enrage", 20),
                Role(2, "Tyn T2 / Support", "Lord of Order", "Fate Tonic", 5),
                Role(3, "Warden T2 / Ball1 T", "StoneCrusher", "Scroll of Enrage", 20),
                Role(4, "Ball2 / Burst DPS", "King's Echo", "Potent Battle Elixir", 5)
            ]
        },
        new ArmyCompPreset
        {
            Id = "ultra_ezrajal",
            Name = "Ultra Ezrajal F2P (Auto CounterAttack)",
            Category = "Daily Ultra",
            MapName = "ultraezrajal",
            ScriptPath = @"Ultrasv2\UltraEzrajalv2.cs",
            Notes = "Auto berhenti menyerang saat boss Counter Attack + Auto-Enhancement & Potion.",
            Roles =
            [
                Role(1, "Defense Shred / DPS", "Verus DoomKnight", "Potent Battle Elixir", 5),
                Role(2, "Support / Buff", "Lord of Order", "Fate Tonic", 5),
                Role(3, "Haste / Mana Buff", "StoneCrusher", "Sage Tonic", 5),
                Role(4, "Burst DPS", "King's Echo", "Potent Malevolence Elixir", 5)
            ]
        },
        new ArmyCompPreset
        {
            Id = "ultra_warden",
            Name = "Ultra Warden F2P (2-Taunt Loop)",
            Category = "Daily Ultra",
            MapName = "ultrawarden",
            ScriptPath = @"Ultrasv2\UltraWardenv2.cs",
            Notes = "Rotasi 2 Taunter (0s/5s) + Heal penahan HP drop + Auto-Enhancement.",
            Roles =
            [
                Role(1, "Taunter 1 (0s)", "Verus DoomKnight", "Scroll of Enrage", 15),
                Role(2, "Taunter 2 (5s)", "ArchPaladin", "Scroll of Enrage", 15),
                Role(3, "Support / Buff", "Lord of Order", "Fate Tonic", 5),
                Role(4, "Burst DPS", "King's Echo", "Potent Malevolence Elixir", 5)
            ]
        },
        new ArmyCompPreset
        {
            Id = "ultra_engineer",
            Name = "Ultra Engineer F2P (Drone Focus)",
            Category = "Daily Ultra",
            MapName = "ultraengineer",
            ScriptPath = @"Ultrasv2\UltraEngineerv2.cs",
            Notes = "Prioritas otomatis Defense Drone -> Attack Drone -> Boss + Auto-Enhancement.",
            Roles =
            [
                Role(1, "Drone Shred / DPS", "Verus DoomKnight", "Potent Battle Elixir", 5),
                Role(2, "Support / Buff", "Lord of Order", "Fate Tonic", 5),
                Role(3, "Haste / Mana Buff", "StoneCrusher", "Sage Tonic", 5),
                Role(4, "Burst DPS", "King's Echo", "Potent Malevolence Elixir", 5)
            ]
        },
        new ArmyCompPreset
        {
            Id = "ultra_tyndarius",
            Name = "Ultra Tyndarius F2P (Orbs + 2-Taunt)",
            Category = "Daily Ultra",
            MapName = "ultratyndarius",
            ScriptPath = @"Ultrasv2\UltraAvatarTyndariusv2.cs",
            Notes = "Orb 1 Taunt + Orb 2 Killer + 2-Taunt Boss Rotation + Auto-Enhancement.",
            Roles =
            [
                Role(1, "Boss Taunt 1", "ArchPaladin", "Scroll of Enrage", 20),
                Role(2, "Ball 1 Taunter", "Verus DoomKnight", "Scroll of Enrage", 20),
                Role(3, "Boss Taunt 2", "Lord of Order", "Scroll of Enrage", 20),
                Role(4, "Ball 2 / DPS", "King's Echo", "Potent Battle Elixir", 5)
            ]
        },
        new ArmyCompPreset
        {
            Id = "ultra_speaker",
            Name = "Ultra Speaker F2P (Zoning + 3-Taunt)",
            Category = "Ultra Boss",
            MapName = "ultraspeaker",
            ScriptPath = @"Ultrasv2\UltraSpeakerv2.cs",
            Notes = "Rotasi 3-Taunt (0s/4s/8s) + Auto WalkTo zona Listen/Truth/Equal.",
            Roles =
            [
                Role(1, "Taunt 1 (0s)", "Lord of Order", "Scroll of Enrage", 30),
                Role(2, "Taunt 2 (4s)", "StoneCrusher", "Scroll of Enrage", 30),
                Role(3, "Taunt 3 (8s)", "ArchPaladin", "Scroll of Enrage", 30),
                Role(4, "Main DPS / Debuff", "Verus DoomKnight", "Potent Battle Elixir", 10)
            ]
        },
        new ArmyCompPreset
        {
            Id = "ultra_dage",
            Name = "Ultra Dage F2P (No-Heal + Safe Zone)",
            Category = "Ultra Boss",
            MapName = "ultradage",
            ScriptPath = @"Ultrasv2\UltraDagev2.cs",
            Notes = "2-Taunt (0s/5s) + Decay + Health Vamp/Lifesteal + Auto lari ke platform aman.",
            Roles =
            [
                Role(1, "Taunt 1 (0s)", "ArchPaladin", "Scroll of Enrage", 25),
                Role(2, "Taunt 2 (5s)", "StoneCrusher", "Scroll of Enrage", 25),
                Role(3, "Primary Decayer", "Verus DoomKnight", "Scroll of Life Steal", 25),
                Role(4, "Health-Vamp DPS", "King's Echo", "Scroll of Life Steal", 25)
            ]
        },
        new ArmyCompPreset
        {
            Id = "ultra_nulgath",
            Name = "Ultra Nulgath F2P (Blade + Enrage Loop)",
            Category = "Ultra Boss",
            MapName = "ultranulgath",
            ScriptPath = @"Ultrasv2\UltraNulgathv2.cs",
            Notes = "Fokus Overfiend Blade dulu + 2-Taunt Enrage Loop + Auto-Enhancement.",
            Roles =
            [
                Role(1, "Loop Taunt 1 (0s)", "Lord of Order", "Scroll of Enrage", 30),
                Role(2, "Loop Taunt 2 (5s)", "ArchPaladin", "Scroll of Enrage", 30),
                Role(3, "Blade Shred / Debuff", "Verus DoomKnight", "Potent Battle Elixir", 10),
                Role(4, "Blade & Boss DPS", "King's Echo", "Potent Malevolence Elixir", 10)
            ]
        },
        new ArmyCompPreset
        {
            Id = "ultra_darkon",
            Name = "Ultra Darkon F2P (2-Taunt + Heal Sync)",
            Category = "Ultra Boss",
            MapName = "ultradarkon",
            ScriptPath = @"Ultrasv2\UltraDarkonv2.cs",
            Notes = "2-taunt cycle (LoO + VDK) + SC Haste & King's Echo DPS.",
            Roles =
            [
                Role(1, "Primary Taunter (0s)", "Lord of Order", "Scroll of Enrage", 30),
                Role(2, "Secondary Taunter (5s)", "Verus DoomKnight", "Scroll of Enrage", 30),
                Role(3, "Heal / Haste", "StoneCrusher", "Sage Tonic", 10),
                Role(4, "Main DPS", "King's Echo", "Potent Malevolence Elixir", 10)
            ]
        },
        new ArmyCompPreset
        {
            Id = "ultra_drago",
            Name = "Ultra Drago F2P (Minion Order + 2-Taunt)",
            Category = "Ultra Boss",
            MapName = "ultradrago",
            ScriptPath = @"Ultrasv2\UltraDragov2.cs",
            Notes = "Kill Executioner -> Bowmaster -> King Drago + 2-Taunt Loop.",
            Roles =
            [
                Role(1, "Primary Taunter", "ArchPaladin", "Scroll of Enrage", 25),
                Role(2, "Secondary Taunter", "Verus DoomKnight", "Scroll of Enrage", 25),
                Role(3, "Support", "Lord of Order", "Fate Tonic", 10),
                Role(4, "Executioner / Boss DPS", "King's Echo", "Potent Malevolence Elixir", 10)
            ]
        },
        new ArmyCompPreset
        {
            Id = "champion_drakath",
            Name = "Champion Drakath F2P (Threshold Taunt)",
            Category = "Ultra Boss",
            MapName = "championdrakath",
            ScriptPath = @"Ultrasv2\ChampionDrakathv2.cs",
            Notes = "3-Taunter rotasi otomatis setiap kelipatan 2 Juta HP + Shaman anti-dodge fase 2M.",
            Roles =
            [
                Role(1, "Taunter 1 (Primary)", "ArchPaladin", "Scroll of Enrage", 40),
                Role(2, "Taunter 2 (Support)", "Lord of Order", "Scroll of Enrage", 40),
                Role(3, "Taunter 3", "StoneCrusher", "Scroll of Enrage", 40),
                Role(4, "2M Anti-Dodge DPS", "Shaman", "Potent Malevolence Elixir", 10)
            ]
        },
        new ArmyCompPreset
        {
            Id = "ultra_gramiel",
            Name = "Ultra Gramiel F2P (Crystal Shatter Sync)",
            Category = "Ultra Boss",
            MapName = "ultragramiel",
            ScriptPath = @"Ultrasv2\UltraGramielv2.cs",
            Notes = "Synchronized Left/Right Crystal smash + Shatter taunt cycle.",
            Roles =
            [
                Role(1, "Left Crystal T1", "StoneCrusher", "Scroll of Enrage", 25),
                Role(2, "Right Crystal T1", "Lord of Order", "Scroll of Enrage", 25),
                Role(3, "Left Crystal T2", "ArchPaladin", "Scroll of Enrage", 25),
                Role(4, "Right Crystal T2", "ArchFiend", "Scroll of Enrage", 25)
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
                Role(3, "Buffer / Haste", "Lord of Order", "", 0),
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
                Role(4, "Buffer / Crit", "Lord of Order", "", 0)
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
                Role(3, "Buff Support", "Lord of Order", "", 0),
                Role(4, "Solo Burst", "Void Highlord", "", 0)
            ]
        }
    ];
}
