using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Skua.Core.Models;

namespace Skua.Plugin.ArmyHub;

public sealed class UltraTacticMeta
{
    public string PresetId { get; init; } = string.Empty;
    public string OptionsStorage { get; init; } = string.Empty;
    public bool IsMultiMap { get; init; }
    public string MechanicsSummary { get; init; } = string.Empty;
    public string[][] RoleFallbacks { get; init; } = Array.Empty<string[]>();
}

public static class UltraF2pTactician
{
    private static readonly Dictionary<string, string> ClassFarmScripts = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Lord Of Order"] = @"Dailies\LordOfOrder.cs",
        ["Lord of Order"] = @"Dailies\LordOfOrder.cs",
        ["ArchPaladin"] = @"Good\ArchPaladin.cs",
        ["StoneCrusher"] = @"Other\Classes\REP-based\StoneCrusher.cs",
        ["Legion Revenant"] = @"Legion\Revenant\0LegionRevenant.cs",
        ["Chaos Avenger"] = @"Chaos\ChaosAvengerPreReqs.cs",
        ["Verus DoomKnight"] = @"Other\Classes\VerusDoomKnight.cs",
        ["Void Highlord"] = @"Nation\VHL\0VoidHighlord.cs",
        ["Dragon of Time"] = @"Other\Classes\DragonOfTime.cs",
        ["LightCaster"] = @"Other\Classes\LightCaster.cs",
        ["King's Echo"] = @"Other\Classes\KingsEcho.cs",
        ["Blaze Binder"] = @"Other\Classes\Daily-Classes\BlazeBinder.cs",
        ["Shaman"] = @"Other\Classes\REP-based\Shaman.cs",
    };

    private static readonly string[] GenericF2pDps =
    [
        "King's Echo", "Legion Revenant", "Chaos Avenger", "Verus DoomKnight",
        "Void Highlord", "Dragon of Time", "LightCaster", "StoneCrusher"
    ];

    private static readonly Dictionary<string, UltraTacticMeta> PresetTactics = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ultra_dailies_f2p"] = new UltraTacticMeta
        {
            PresetId = "ultra_dailies_f2p",
            OptionsStorage = "UltraDailies",
            IsMultiMap = true,
            MechanicsSummary = "Auto Urutan TimeInn Trio (Ezrajal Pause CounterAttack -> Warden Heal/Taunt -> Engineer Drone->Boss) + Ultra Tyndarius (Left/Right Orb + Taunt) + Auto Boost Gear, Enh & Potion.",
            RoleFallbacks =
            [
                ["ArchPaladin", "Lord Of Order", "StoneCrusher"],
                ["Lord Of Order", "StoneCrusher", "ArchPaladin"],
                ["StoneCrusher", "Legion Revenant", "LightCaster", "Dragon of Time"],
                GenericF2pDps
            ]
        },
        ["ultra_ezrajal"] = new UltraTacticMeta
        {
            PresetId = "ultra_ezrajal",
            OptionsStorage = "UltraEzrajal-v2",
            MechanicsSummary = "Auto stop serangan & skill saat Counter Attack aktif, Auto-Enhancement & Potion F2P.",
            RoleFallbacks =
            [
                ["ArchPaladin", "Lord Of Order"],
                ["StoneCrusher", "Legion Revenant"],
                ["Lord Of Order", "StoneCrusher", "LightCaster"],
                GenericF2pDps
            ]
        },
        ["ultra_warden"] = new UltraTacticMeta
        {
            PresetId = "ultra_warden",
            OptionsStorage = "UltraWarden-v2",
            MechanicsSummary = "Rotasi 2 Taunter tiap 5 detik (0s / 5s) + Heal timing penahan HP drop 1% + Auto-Enhancement.",
            RoleFallbacks =
            [
                ["ArchPaladin", "Legion Revenant", "Chaos Avenger"],
                ["StoneCrusher", "Lord Of Order", "ArchPaladin"],
                ["Lord Of Order", "LightCaster", "StoneCrusher"],
                GenericF2pDps
            ]
        },
        ["ultra_engineer"] = new UltraTacticMeta
        {
            PresetId = "ultra_engineer",
            OptionsStorage = "UltraEngineer-v2",
            MechanicsSummary = "Prioritas otomatis hancurkan Defense Drone -> Attack Drone -> Ultra Engineer saat shield mati.",
            RoleFallbacks =
            [
                ["Legion Revenant", "ArchPaladin", "Blaze Binder"],
                ["Lord Of Order", "StoneCrusher"],
                ["ArchPaladin", "Verus DoomKnight", "Chaos Avenger"],
                GenericF2pDps
            ]
        },
        ["ultra_tyndarius"] = new UltraTacticMeta
        {
            PresetId = "ultra_tyndarius",
            OptionsStorage = "UltraAvatarTyndarius-v2",
            MechanicsSummary = "1 Taunter khusus Orb Kiri, 1 Killer hancurkan Orb Kanan, 2 Taunter rotasi 5 detik di Boss.",
            RoleFallbacks =
            [
                ["ArchPaladin", "Legion Revenant"],
                ["StoneCrusher", "Legion Revenant", "Chaos Avenger"],
                ["Lord Of Order", "StoneCrusher"],
                GenericF2pDps
            ]
        },
        ["ultra_dage"] = new UltraTacticMeta
        {
            PresetId = "ultra_dage",
            OptionsStorage = "UltraDage-v2",
            MechanicsSummary = "Anti-Heal (Health Vamp / Lifesteal) + Rotasi 2 Taunter 5 detik + Auto WalkTo ke platform aman saat Noxious Decay.",
            RoleFallbacks =
            [
                ["ArchPaladin", "Chaos Avenger", "Legion Revenant"],
                ["StoneCrusher", "Verus DoomKnight", "Legion Revenant"],
                ["Verus DoomKnight", "Legion Revenant", "Void Highlord"],
                ["King's Echo", "Void Highlord", "Chaos Avenger", "Legion Revenant", "Dragon of Time"]
            ]
        },
        ["ultra_nulgath"] = new UltraTacticMeta
        {
            PresetId = "ultra_nulgath",
            OptionsStorage = "UltraNulgath-v2",
            MechanicsSummary = "Fokus hancurkan Overfiend Blade dulu sebelum Ultra Nulgath + 2-Taunter Enrage Loop.",
            RoleFallbacks =
            [
                ["Legion Revenant", "Chaos Avenger", "ArchPaladin"],
                ["ArchPaladin", "Verus DoomKnight", "StoneCrusher"],
                ["Lord Of Order", "StoneCrusher"],
                GenericF2pDps
            ]
        },
        ["ultra_drago"] = new UltraTacticMeta
        {
            PresetId = "ultra_drago",
            OptionsStorage = "UltraDrago-v2",
            MechanicsSummary = "Prioritas Executioner Dene -> Bowmaster -> King Drago + Rotasi 2 Taunter + Seal Heal.",
            RoleFallbacks =
            [
                ["Legion Revenant", "Chaos Avenger", "ArchPaladin"],
                ["ArchPaladin", "StoneCrusher", "Verus DoomKnight"],
                ["Lord Of Order", "StoneCrusher"],
                GenericF2pDps
            ]
        },
        ["ultra_darkon"] = new UltraTacticMeta
        {
            PresetId = "ultra_darkon",
            OptionsStorage = "UltraDarkon-v2",
            MechanicsSummary = "2-Taunter timing fase Darkon + LightCaster/AP Heal sync + Quixotic buff loop.",
            RoleFallbacks =
            [
                ["Legion Revenant", "Chaos Avenger"],
                ["StoneCrusher", "Verus DoomKnight", "LightCaster"],
                ["ArchPaladin", "Lord Of Order"],
                ["Lord Of Order", "LightCaster", "Dragon of Time", "King's Echo", "Void Highlord"]
            ]
        },
        ["champion_drakath"] = new UltraTacticMeta
        {
            PresetId = "champion_drakath",
            OptionsStorage = "ChampionDrakath-v2",
            MechanicsSummary = "Deteksi HP threshold tiap 2 Juta (18M..4M) + Rotasi 3 Taunter otomatis + Fase Burst 2M.",
            RoleFallbacks =
            [
                ["ArchPaladin", "Chaos Avenger"],
                ["Lord Of Order", "StoneCrusher"],
                ["StoneCrusher", "Legion Revenant", "Verus DoomKnight"],
                ["King's Echo", "Legion Revenant", "Void Highlord", "Dragon of Time"]
            ]
        },
        ["ultra_speaker"] = new UltraTacticMeta
        {
            PresetId = "ultra_speaker",
            OptionsStorage = "UltraSpeaker-v2",
            MechanicsSummary = "3-Taunter rotasi presisi 0s/4s/8s + Auto WalkTo zona Listen/Truth/Equal mengikuti mekanik boss.",
            RoleFallbacks =
            [
                ["Lord Of Order", "ArchPaladin"],
                ["StoneCrusher", "Legion Revenant", "ArchPaladin"],
                ["ArchPaladin", "Legion Revenant", "Verus DoomKnight"],
                ["Verus DoomKnight", "Legion Revenant", "Chaos Avenger", "King's Echo", "Void Highlord"]
            ]
        },
        ["ultra_gramiel"] = new UltraTacticMeta
        {
            PresetId = "ultra_gramiel",
            OptionsStorage = "UltraGramiel-v2",
            MechanicsSummary = "Sinkronisasi hancurkan Crystal Kiri/Kanan serentak + Shatter Taunt cycle.",
            RoleFallbacks =
            [
                ["Legion Revenant", "ArchPaladin"],
                ["Lord Of Order", "StoneCrusher"],
                ["ArchPaladin", "Verus DoomKnight"],
                ["Void Highlord", "Chaos Avenger", "King's Echo", "Dragon of Time"]
            ]
        }
    };

    public static UltraTacticMeta? GetTacticMeta(string presetId)
    {
        return PresetTactics.TryGetValue(presetId ?? string.Empty, out UltraTacticMeta? meta) ? meta : null;
    }

    public static string? MapProgressionIdToPresetId(string progressionItemId)
    {
        return (progressionItemId ?? string.Empty).ToLowerInvariant() switch
        {
            "ult_dailies" => "ultra_dailies_f2p",
            "ult_ezrajal" => "ultra_ezrajal",
            "ult_warden" => "ultra_warden",
            "ult_engineer" => "ultra_engineer",
            "ult_tyndarius" => "ultra_tyndarius",
            "ult_drakath" => "champion_drakath",
            "ult_drago" => "ultra_drago",
            "ult_dage" => "ultra_dage",
            "ult_nulgath" => "ultra_nulgath",
            "ult_darkon" => "ultra_darkon",
            "ult_speaker" => "ultra_speaker",
            "ult_gramiel" => "ultra_gramiel",
            _ => null
        };
    }

    public static bool TryGetClassFarmScript(string className, out string relativeScriptPath)
    {
        if (!string.IsNullOrWhiteSpace(className) && ClassFarmScripts.TryGetValue(className.Trim(), out string? path))
        {
            relativeScriptPath = path;
            return true;
        }
        relativeScriptPath = string.Empty;
        return false;
    }

    public static bool MemberOwnsClass(ArmyMemberTelemetry member, string className)
    {
        if (string.IsNullOrWhiteSpace(className))
            return true;
        return string.Equals(member.ClassName, className, StringComparison.OrdinalIgnoreCase)
            || member.OwnedKeyItems.Contains(className, StringComparer.OrdinalIgnoreCase);
    }

    public static (List<ArmyRoleAssignment> Assignments, int ReadyCount, int MissingCount) AutoAssignF2pSquad(
        ArmyCompPreset preset,
        List<ArmyMemberTelemetry> playing)
    {
        UltraTacticMeta? meta = GetTacticMeta(preset.Id);
        List<ArmyRoleAssignment> result = [];
        List<ArmyMemberTelemetry> pool = [.. playing];
        HashSet<int> usedPids = [];
        Dictionary<int, (ArmyMemberTelemetry Member, string ChosenClass)> matchedBySlot = new();

        int slotCount = preset.Roles.Count;
        // Build ordered candidate classes for each slot
        string[][] slotCandidates = new string[slotCount][];
        for (int i = 0; i < slotCount; i++)
        {
            string primary = preset.Roles[i].ClassName;
            string[] fb = meta != null && i < meta.RoleFallbacks.Length ? meta.RoleFallbacks[i] : [];
            slotCandidates[i] = new[] { primary }
                .Concat(fb)
                .Where(c => !string.IsNullOrWhiteSpace(c))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }

        // Constrained greedy matching: fill slots with fewest capable accounts first, preserving most constrained accounts
        List<int> slotOrder = Enumerable.Range(0, slotCount)
            .OrderBy(i => pool.Count(m => slotCandidates[i].Any(c => MemberOwnsClass(m, c))))
            .ThenBy(i => i)
            .ToList();

        foreach (int slotIdx in slotOrder)
        {
            string[] candidates = slotCandidates[slotIdx];
            var validMatches = new List<(ArmyMemberTelemetry Member, int ClassRankIndex, int Flexibility)>();

            foreach (ArmyMemberTelemetry m in pool)
            {
                if (usedPids.Contains(m.Pid))
                    continue;

                int classIdx = Array.FindIndex(candidates, c => MemberOwnsClass(m, c));
                if (classIdx >= 0)
                {
                    int flex = Enumerable.Range(0, slotCount)
                        .Count(s => !matchedBySlot.ContainsKey(s) && slotCandidates[s].Any(c => MemberOwnsClass(m, c)));
                    validMatches.Add((m, classIdx, flex));
                }
            }

            if (validMatches.Count > 0)
            {
                var best = validMatches
                    .OrderBy(x => x.ClassRankIndex)
                    .ThenBy(x => x.Flexibility)
                    .ThenBy(x => x.Member.Username, StringComparer.OrdinalIgnoreCase)
                    .First();

                usedPids.Add(best.Member.Pid);
                matchedBySlot[slotIdx] = (best.Member, candidates[best.ClassRankIndex]);
            }
        }

        // Assign any remaining unmapped accounts to remaining unfilled slots with primary F2P class (so UI offers 1-click Farm Hero)
        List<ArmyMemberTelemetry> leftovers = pool.Where(m => !usedPids.Contains(m.Pid)).ToList();
        int leftIdx = 0;
        int ready = 0;
        int missing = 0;

        for (int i = 0; i < slotCount; i++)
        {
            ArmyRoleAssignment baseRole = preset.Roles[i];
            string assignedUser = baseRole.AccountUsername;
            string assignedClass = baseRole.ClassName;

            if (matchedBySlot.TryGetValue(i, out var match))
            {
                assignedUser = match.Member.Username;
                assignedClass = match.ChosenClass;
                ready++;
            }
            else if (leftIdx < leftovers.Count)
            {
                ArmyMemberTelemetry fallbackMember = leftovers[leftIdx++];
                assignedUser = fallbackMember.Username;
                assignedClass = baseRole.ClassName;
                if (MemberOwnsClass(fallbackMember, assignedClass))
                    ready++;
                else
                    missing++;
            }

            result.Add(new ArmyRoleAssignment
            {
                SlotIndex = baseRole.SlotIndex,
                AccountUsername = assignedUser,
                RoleName = baseRole.RoleName,
                ClassName = assignedClass,
                WeaponName = baseRole.WeaponName,
                HelmName = baseRole.HelmName,
                CapeName = baseRole.CapeName,
                PotionOrScroll = baseRole.PotionOrScroll,
                MinConsumableStock = baseRole.MinConsumableStock,
                SkillMode = baseRole.SkillMode
            });
        }

        return (result, ready, missing);
    }

    public static string? WriteUltraV2Config(string presetId, List<ArmyRoleAssignment> assignments, int armySize)
    {
        UltraTacticMeta? meta = GetTacticMeta(presetId);
        if (meta == null || string.IsNullOrWhiteSpace(meta.OptionsStorage))
            return null;

        string dir = Path.Combine(ClientFileSources.SkuaDIR, "options");
        Directory.CreateDirectory(dir);
        string cfgPath = Path.Combine(dir, $"{meta.OptionsStorage}.cfg");

        static string Norm(string cls) =>
            string.Equals(cls, "Lord Of Order", StringComparison.OrdinalIgnoreCase) ? "Lord of Order" : cls.Trim();

        string C(int idx, string fallback) =>
            idx < assignments.Count && !string.IsNullOrWhiteSpace(assignments[idx].ClassName)
                ? Norm(assignments[idx].ClassName)
                : Norm(fallback);

        int maxUltraSlots = Math.Max(1, Math.Min(4, assignments.Count));
        List<string> lines =
        [
            $"Options:ArmySize={Math.Clamp(armySize, 1, maxUltraSlots)}",
            "Options:DoEnh=True",
            "Options:UsePotions=True",
            "Options:PotionQuantity=10",
            "Options:SkipOption=True"
        ];

        for (int i = 0; i < Math.Min(4, assignments.Count); i++)
        {
            ArmyRoleAssignment r = assignments[i];
            string cls = Norm(r.ClassName);
            if (!string.IsNullOrWhiteSpace(cls))
            {
                string val = string.IsNullOrWhiteSpace(r.AccountUsername) ? cls : $"{cls},{r.AccountUsername.Trim()}";
                lines.Add($"Options:Class{i + 1}={val}");
            }
        }

        switch (presetId.ToLowerInvariant())
        {
            case "ultra_dailies_f2p":
                lines.Add($"Options:WardenTaunter1={C(0, "ArchPaladin")}");
                lines.Add($"Options:WardenTaunter2={C(2, "StoneCrusher")}");
                lines.Add($"Options:Ball1Taunter={C(2, "StoneCrusher")}");
                lines.Add($"Options:Ball2Killer={C(3, "King's Echo")}");
                lines.Add($"Options:TynTaunter1={C(0, "ArchPaladin")}");
                lines.Add($"Options:TynTaunter2={C(1, "Lord of Order")}");
                break;

            case "ultra_warden":
            case "ultra_nulgath":
                lines.Add($"Options:a={C(0, "ArchPaladin")}");
                lines.Add($"Options:b={C(1, "StoneCrusher")}");
                break;

            case "ultra_dage":
                lines.Add($"Options:a={C(0, "ArchPaladin")}");
                lines.Add($"Options:b={C(1, "StoneCrusher")}");
                lines.Add($"Options:primaryDecayer={C(2, "Verus DoomKnight")}");
                lines.Add($"Options:secondaryDecayer=");
                break;

            case "ultra_tyndarius":
                lines.Add($"Options:Ball1Taunter={C(1, "StoneCrusher")}");
                lines.Add($"Options:Ball2Killer={C(3, "King's Echo")}");
                lines.Add($"Options:TynTaunter1={C(0, "ArchPaladin")}");
                lines.Add($"Options:TynTaunter2={C(2, "Lord of Order")}");
                break;

            case "ultra_drago":
            case "ultra_darkon":
                lines.Add($"Options:PrimaryTaunter={C(0, "Legion Revenant")}");
                lines.Add($"Options:SecondaryTaunter={C(1, "StoneCrusher")}");
                break;

            case "champion_drakath":
                lines.Add($"Options:a={C(0, "ArchPaladin")}");
                lines.Add($"Options:b={C(1, "Lord of Order")}");
                lines.Add($"Options:c={C(2, "StoneCrusher")}");
                lines.Add($"Options:d=");
                lines.Add("Options:SoloTaunt=False");
                lines.Add("Options:HowManyTaunts=Three");
                lines.Add("Options:ThresholdBuffer=250000");
                break;

            case "ultra_speaker":
                lines.Add($"Options:Taunter1={C(0, "Lord of Order")}");
                lines.Add($"Options:Taunter2={C(1, "StoneCrusher")}");
                lines.Add($"Options:Taunter3={C(2, "ArchPaladin")}");
                break;

            case "ultra_gramiel":
                lines.Add($"Options:LeftCrystalT1={C(0, "Legion Revenant")}");
                lines.Add($"Options:RightCrystalT1={C(1, "Lord of Order")}");
                lines.Add($"Options:LeftCrystalT2={C(2, "ArchPaladin")}");
                lines.Add($"Options:RightCrystalT2={C(3, "Void Highlord")}");
                break;
        }

        File.WriteAllLines(cfgPath, lines);
        return cfgPath;
    }
}
