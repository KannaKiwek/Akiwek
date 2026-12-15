using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Skua.Core.Models;
using Skua.Core.Models.Native;

namespace Skua.Plugin.ArmyHub;

public sealed class UltraTacticMeta
{
    public string PresetId { get; init; } = string.Empty;
    public string OptionsStorage { get; init; } = string.Empty;
    public bool IsMultiMap { get; init; }
    public string MechanicsSummary { get; init; } = string.Empty;
    public string[] PrimaryMetaClasses { get; init; } = Array.Empty<string>();
    public string[][] RoleFallbacks { get; init; } = Array.Empty<string[]>();
}

public static class UltraF2pTactician
{
    public static readonly (string ClassName, string ScriptRelPath)[] MandatoryUltraMetaClasses =
    [
        ("ArchPaladin", @"Good\ArchPaladin.cs"),
        ("StoneCrusher", @"Other\Classes\REP-based\StoneCrusher.cs"),
        ("Shaman", @"Other\Classes\REP-based\Shaman.cs"),
        ("Lord of Order", @"Dailies\LordOfOrder.cs"),
        ("King's Echo", @"Other\Classes\KingsEcho.cs"),
        ("Verus DoomKnight", @"Other\Classes\VerusDoomKnight.cs"),
        ("ArchFiend", @"Nation\Various\Archfiend.cs"),
        ("Dragon of Time", @"Other\Classes\DragonOfTime.cs"),
        ("Legion Revenant", @"Legion\Revenant\0LegionRevenant.cs")
    ];

    public static List<ArmyUltraClassStep> BuildMandatoryUltraClassSteps()
    {
        List<ArmyUltraClassStep> steps = [];
        foreach (var (cls, rel) in MandatoryUltraMetaClasses)
        {
            string full = Path.Combine(ClientFileSources.SkuaScriptsDIR, rel);
            if (File.Exists(full))
                steps.Add(new ArmyUltraClassStep { ClassName = cls, ScriptPath = full });
        }
        return steps;
    }

    private static readonly Dictionary<string, string> ClassFarmScripts = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Lord of Order"] = @"Dailies\LordOfOrder.cs",
        ["Lord Of Order"] = @"Dailies\LordOfOrder.cs",
        ["ArchPaladin"] = @"Good\ArchPaladin.cs",
        ["StoneCrusher"] = @"Other\Classes\REP-based\StoneCrusher.cs",
        ["Legion Revenant"] = @"Legion\Revenant\0LegionRevenant.cs",
        ["Chaos Avenger"] = @"Chaos\ChaosAvengerPreReqs.cs",
        ["Verus DoomKnight"] = @"Other\Classes\VerusDoomKnight.cs",
        ["Void Highlord"] = @"Nation\VHL\0VoidHighlord.cs",
        ["Dragon of Time"] = @"Other\Classes\DragonOfTime.cs",
        ["LightCaster"] = @"Other\Classes\LightCaster.cs",
        ["King's Echo"] = @"Other\Classes\KingsEcho.cs",
        ["ArchFiend"] = @"Nation\Various\Archfiend.cs",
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
            PrimaryMetaClasses = ["ArchPaladin", "Lord of Order", "StoneCrusher", "King's Echo"],
            RoleFallbacks =
            [
                ["ArchPaladin", "Lord of Order", "StoneCrusher"],
                ["Lord of Order", "StoneCrusher", "ArchPaladin"],
                ["StoneCrusher", "Legion Revenant", "LightCaster", "Dragon of Time"],
                GenericF2pDps
            ]
        },
        ["ultra_ezrajal"] = new UltraTacticMeta
        {
            PresetId = "ultra_ezrajal",
            OptionsStorage = "UltraEzrajal-v2",
            MechanicsSummary = "Auto stop serangan & skill saat Counter Attack aktif, Auto-Enhancement & Potion F2P.",
            PrimaryMetaClasses = ["Verus DoomKnight", "Lord of Order", "StoneCrusher", "King's Echo"],
            RoleFallbacks =
            [
                ["Verus DoomKnight", "ArchPaladin", "Legion Revenant"],
                ["Lord of Order", "StoneCrusher"],
                ["StoneCrusher", "ArchPaladin"],
                GenericF2pDps
            ]
        },
        ["ultra_warden"] = new UltraTacticMeta
        {
            PresetId = "ultra_warden",
            OptionsStorage = "UltraWarden-v2",
            MechanicsSummary = "Rotasi 2 Taunter tiap 5 detik (0s / 5s) + Heal timing penahan HP drop 1% + Auto-Enhancement.",
            PrimaryMetaClasses = ["Verus DoomKnight", "ArchPaladin", "Lord of Order", "King's Echo"],
            RoleFallbacks =
            [
                ["Verus DoomKnight", "ArchPaladin", "Chaos Avenger"],
                ["ArchPaladin", "StoneCrusher", "Lord of Order"],
                ["Lord of Order", "StoneCrusher"],
                GenericF2pDps
            ]
        },
        ["ultra_engineer"] = new UltraTacticMeta
        {
            PresetId = "ultra_engineer",
            OptionsStorage = "UltraEngineer-v2",
            MechanicsSummary = "Prioritas otomatis hancurkan Defense Drone -> Attack Drone -> Ultra Engineer saat shield mati.",
            PrimaryMetaClasses = ["Verus DoomKnight", "Lord of Order", "StoneCrusher", "King's Echo"],
            RoleFallbacks =
            [
                ["Verus DoomKnight", "ArchPaladin", "Legion Revenant"],
                ["Lord of Order", "StoneCrusher"],
                ["StoneCrusher", "ArchPaladin"],
                GenericF2pDps
            ]
        },
        ["ultra_tyndarius"] = new UltraTacticMeta
        {
            PresetId = "ultra_tyndarius",
            OptionsStorage = "UltraAvatarTyndarius-v2",
            MechanicsSummary = "1 Taunter khusus Orb Kiri, 1 Killer hancurkan Orb Kanan, 2 Taunter rotasi 5 detik di Boss.",
            PrimaryMetaClasses = ["ArchPaladin", "Verus DoomKnight", "Lord of Order", "King's Echo"],
            RoleFallbacks =
            [
                ["ArchPaladin", "StoneCrusher"],
                ["Verus DoomKnight", "StoneCrusher", "Legion Revenant"],
                ["Lord of Order", "StoneCrusher"],
                GenericF2pDps
            ]
        },
        ["ultra_dage"] = new UltraTacticMeta
        {
            PresetId = "ultra_dage",
            OptionsStorage = "UltraDage-v2",
            MechanicsSummary = "Anti-Heal (Health Vamp / Lifesteal) + Rotasi 2 Taunter 5 detik + Auto WalkTo ke platform aman saat Noxious Decay.",
            PrimaryMetaClasses = ["ArchPaladin", "StoneCrusher", "Verus DoomKnight", "King's Echo"],
            RoleFallbacks =
            [
                ["ArchPaladin", "Chaos Avenger"],
                ["StoneCrusher", "Verus DoomKnight"],
                ["Verus DoomKnight", "Void Highlord"],
                ["King's Echo", "Void Highlord", "Chaos Avenger", "Dragon of Time"]
            ]
        },
        ["ultra_nulgath"] = new UltraTacticMeta
        {
            PresetId = "ultra_nulgath",
            OptionsStorage = "UltraNulgath-v2",
            MechanicsSummary = "Fokus hancurkan Overfiend Blade dulu sebelum Ultra Nulgath + 2-Taunter Enrage Loop.",
            PrimaryMetaClasses = ["Lord of Order", "ArchPaladin", "Verus DoomKnight", "King's Echo"],
            RoleFallbacks =
            [
                ["Lord of Order", "StoneCrusher"],
                ["ArchPaladin", "StoneCrusher"],
                ["Verus DoomKnight", "Dragon of Time"],
                GenericF2pDps
            ]
        },
        ["ultra_drago"] = new UltraTacticMeta
        {
            PresetId = "ultra_drago",
            OptionsStorage = "UltraDrago-v2",
            MechanicsSummary = "Prioritas Executioner Dene -> Bowmaster -> King Drago + Rotasi 2 Taunter + Seal Heal.",
            PrimaryMetaClasses = ["ArchPaladin", "Verus DoomKnight", "Lord of Order", "King's Echo"],
            RoleFallbacks =
            [
                ["ArchPaladin", "Legion Revenant"],
                ["Verus DoomKnight", "StoneCrusher"],
                ["Lord of Order", "StoneCrusher"],
                GenericF2pDps
            ]
        },
        ["ultra_darkon"] = new UltraTacticMeta
        {
            PresetId = "ultra_darkon",
            OptionsStorage = "UltraDarkon-v2",
            MechanicsSummary = "2-Taunter timing fase Darkon (LoO + VDK) + SC Haste & King's Echo DPS.",
            PrimaryMetaClasses = ["Lord of Order", "Verus DoomKnight", "StoneCrusher", "King's Echo"],
            RoleFallbacks =
            [
                ["Lord of Order", "ArchPaladin"],
                ["Verus DoomKnight", "StoneCrusher"],
                ["StoneCrusher", "ArchPaladin"],
                ["King's Echo", "LightCaster", "Dragon of Time", "Void Highlord"]
            ]
        },
        ["champion_drakath"] = new UltraTacticMeta
        {
            PresetId = "champion_drakath",
            OptionsStorage = "ChampionDrakath-v2",
            MechanicsSummary = "Deteksi HP threshold tiap 2 Juta (18M..4M) + Rotasi 3 Taunter otomatis + Shaman anti-dodge Fase 2M.",
            PrimaryMetaClasses = ["ArchPaladin", "Lord of Order", "StoneCrusher", "Shaman"],
            RoleFallbacks =
            [
                ["ArchPaladin", "Chaos Avenger"],
                ["Lord of Order", "StoneCrusher"],
                ["StoneCrusher", "Verus DoomKnight"],
                ["Shaman", "King's Echo", "Legion Revenant", "Dragon of Time"]
            ]
        },
        ["ultra_speaker"] = new UltraTacticMeta
        {
            PresetId = "ultra_speaker",
            OptionsStorage = "UltraSpeaker-v2",
            MechanicsSummary = "3-Taunter rotasi presisi 0s/4s/8s + Auto WalkTo zona Listen/Truth/Equal mengikuti mekanik boss.",
            PrimaryMetaClasses = ["Lord of Order", "StoneCrusher", "ArchPaladin", "Verus DoomKnight"],
            RoleFallbacks =
            [
                ["Lord of Order", "ArchPaladin"],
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
            PrimaryMetaClasses = ["StoneCrusher", "Lord of Order", "ArchPaladin", "ArchFiend"],
            RoleFallbacks =
            [
                ["StoneCrusher", "Verus DoomKnight"],
                ["Lord of Order", "StoneCrusher"],
                ["ArchPaladin", "Verus DoomKnight"],
                ["ArchFiend", "Verus DoomKnight", "Shaman", "Void Highlord"]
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

    private static readonly object _vaultCacheLock = new();
    private static DateTime _vaultCacheLoadedUtc = DateTime.MinValue;
    private static Dictionary<string, AccountVaultSnapshot> _vaultCache = new(StringComparer.OrdinalIgnoreCase);

    public static string NormalizeClassName(string? className)
    {
        string trimmed = (className ?? string.Empty).Trim();
        return string.Equals(trimmed, "Lord of Order", StringComparison.OrdinalIgnoreCase)
            ? "Lord of Order"
            : trimmed;
    }

    public static Dictionary<string, AccountVaultSnapshot> LoadVaultSnapshotsCached(bool forceRefresh = false)
    {
        lock (_vaultCacheLock)
        {
            if (!forceRefresh && _vaultCache.Count > 0 && (DateTime.UtcNow - _vaultCacheLoadedUtc).TotalSeconds < 15)
                return _vaultCache;

            Dictionary<string, AccountVaultSnapshot> map = new(StringComparer.OrdinalIgnoreCase);
            try
            {
                string dir = Path.Combine(ClientFileSources.SkuaDIR, "vault_snapshots");
                if (Directory.Exists(dir))
                {
                    if (KannaKiwekRustBridge.TryLoadVaultSnapshots(dir, out List<AccountVaultSnapshot> fastSnaps))
                    {
                        foreach (AccountVaultSnapshot s in fastSnaps)
                        {
                            if (!string.IsNullOrWhiteSpace(s.Username))
                                map[s.Username] = s;
                        }
                    }
                    else
                    {
                        foreach (string file in Directory.EnumerateFiles(dir, "*.json"))
                        {
                            try
                            {
                                AccountVaultSnapshot? s = JsonSerializer.Deserialize<AccountVaultSnapshot>(File.ReadAllText(file));
                                if (s != null && !string.IsNullOrWhiteSpace(s.Username))
                                    map[s.Username] = s;
                            }
                            catch { }
                        }
                    }
                }
            }
            catch { }

            _vaultCache = map;
            _vaultCacheLoadedUtc = DateTime.UtcNow;
            return _vaultCache;
        }
    }

    public static void ClearStaleUltraSyncFiles()
    {
        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        string[] dirs =
        [
            Path.Combine(appData, "Skua"),
            Path.Combine(appData, "Skua", "Options"),
            ClientFileSources.SkuaDIR,
            ClientFileSources.SkuaOptionsDIR
        ];

        foreach (string dir in dirs.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
                continue;
            try
            {
                foreach (string file in Directory.EnumerateFiles(dir, "*.sync", SearchOption.TopDirectoryOnly))
                {
                    try { File.WriteAllText(file, string.Empty); }
                    catch
                    {
                        try { File.Delete(file); } catch { }
                    }
                }
            }
            catch { }
        }
    }

    public static bool MemberOwnsClass(ArmyMemberTelemetry member, string className)
    {
        return MemberOwnsClass(member, className, LoadVaultSnapshotsCached());
    }

    public static bool MemberOwnsClass(
        ArmyMemberTelemetry member,
        string className,
        IReadOnlyDictionary<string, AccountVaultSnapshot>? snapshots)
    {
        if (string.IsNullOrWhiteSpace(className))
            return true;

        string target = NormalizeClassName(className);
        if (string.Equals(NormalizeClassName(member.ClassName), target, StringComparison.OrdinalIgnoreCase)
            || member.OwnedKeyItems.Any(k => string.Equals(NormalizeClassName(k), target, StringComparison.OrdinalIgnoreCase)))
            return true;

        if (snapshots != null && snapshots.TryGetValue(member.Username, out AccountVaultSnapshot? snap))
        {
            if (string.Equals(NormalizeClassName(snap.CurrentClass), target, StringComparison.OrdinalIgnoreCase))
                return true;
            if (snap.Items.Any(i => string.Equals(NormalizeClassName(i.Name), target, StringComparison.OrdinalIgnoreCase)))
                return true;
        }

        return false;
    }

    public static (List<ArmyRoleAssignment> Assignments, int ReadyCount, int MissingCount) AutoAssignF2pSquad(
        ArmyCompPreset preset,
        List<ArmyMemberTelemetry> playing,
        string? preferredLeaderUsername = null,
        bool strictMetaClasses = true)
    {
        UltraTacticMeta? meta = GetTacticMeta(preset.Id);
        Dictionary<string, AccountVaultSnapshot> snapshots = LoadVaultSnapshotsCached(forceRefresh: true);
        List<ArmyRoleAssignment> result = [];
        List<ArmyMemberTelemetry> pool = [.. playing];
        int slotCount = meta != null ? Math.Min(4, preset.Roles.Count) : preset.Roles.Count;

        // Build ordered candidate classes for each slot (normalized)
        // In Strict Meta mode, each slot ONLY accepts the authoritative #1 Best-For-Ultra Meta class!
        string[][] slotCandidates = new string[slotCount][];
        for (int i = 0; i < slotCount; i++)
        {
            string primary = meta != null && i < meta.PrimaryMetaClasses.Length && !string.IsNullOrWhiteSpace(meta.PrimaryMetaClasses[i])
                ? NormalizeClassName(meta.PrimaryMetaClasses[i])
                : NormalizeClassName(preset.Roles[i].ClassName);
            if (strictMetaClasses && meta != null)
            {
                slotCandidates[i] = [primary];
            }
            else
            {
                string[] fb = meta != null && i < meta.RoleFallbacks.Length ? meta.RoleFallbacks[i] : [];
                slotCandidates[i] = new[] { primary }
                    .Concat(fb.Select(NormalizeClassName))
                    .Where(c => !string.IsNullOrWhiteSpace(c))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToArray();
            }
        }

        // Precompute owned classes per member (live telemetry + vault snapshot)
        HashSet<string>[] ownedPerMember = new HashSet<string>[pool.Count];
        for (int a = 0; a < pool.Count; a++)
        {
            HashSet<string> owned = new(StringComparer.OrdinalIgnoreCase);
            ArmyMemberTelemetry m = pool[a];
            if (!string.IsNullOrWhiteSpace(m.ClassName))
                owned.Add(NormalizeClassName(m.ClassName));
            foreach (string k in m.OwnedKeyItems)
                owned.Add(NormalizeClassName(k));
            if (snapshots.TryGetValue(m.Username, out AccountVaultSnapshot? snap))
            {
                if (!string.IsNullOrWhiteSpace(snap.CurrentClass))
                    owned.Add(NormalizeClassName(snap.CurrentClass));
                foreach (VaultItemEntry item in snap.Items)
                {
                    if (!string.IsNullOrWhiteSpace(item.Name))
                        owned.Add(NormalizeClassName(item.Name));
                }
            }
            ownedPerMember[a] = owned;
        }

        List<(int AccIdx, string ClassName, int Rank)>[] slotOptions = new List<(int, string, int)>[slotCount];
        for (int s = 0; s < slotCount; s++)
        {
            slotOptions[s] = [];
            for (int a = 0; a < pool.Count; a++)
            {
                for (int r = 0; r < slotCandidates[s].Length; r++)
                {
                    string cls = slotCandidates[s][r];
                    if (ownedPerMember[a].Contains(cls))
                        slotOptions[s].Add((a, cls, r));
                }
            }
        }

        string prefLeader = (preferredLeaderUsername ?? string.Empty).Trim();
        bool hasPrefLeader = !string.IsNullOrWhiteSpace(prefLeader);
        bool enforceUniqueClasses = meta != null;

        int bestFilled = -1;
        int bestLeaderInc = -1;
        int bestRankSum = int.MaxValue;
        int bestRosterScore = -1;
        Dictionary<int, (int AccIdx, string ChosenClass)> matchedBySlot = new();

        bool[] usedAcc = new bool[pool.Count];
        HashSet<string> usedClasses = new(StringComparer.OrdinalIgnoreCase);
        (int AccIdx, string ClassName)?[] current = new (int, string)?[slotCount];

        void Search(int slot, int filled, int rankSum, int leaderInc, int rosterScore)
        {
            if (slot == slotCount)
            {
                bool better = filled > bestFilled
                    || (filled == bestFilled && leaderInc > bestLeaderInc)
                    || (filled == bestFilled && leaderInc == bestLeaderInc && rankSum < bestRankSum)
                    || (filled == bestFilled && leaderInc == bestLeaderInc && rankSum == bestRankSum && rosterScore > bestRosterScore);
                if (better)
                {
                    bestFilled = filled;
                    bestLeaderInc = leaderInc;
                    bestRankSum = rankSum;
                    bestRosterScore = rosterScore;
                    matchedBySlot = new Dictionary<int, (int, string)>();
                    for (int i = 0; i < slotCount; i++)
                    {
                        if (current[i].HasValue)
                            matchedBySlot[i] = current[i]!.Value;
                    }
                }
                return;
            }

            if (filled + (slotCount - slot) < bestFilled)
                return;

            foreach (var opt in slotOptions[slot])
            {
                if (usedAcc[opt.AccIdx])
                    continue;
                if (enforceUniqueClasses && usedClasses.Contains(opt.ClassName))
                    continue;

                usedAcc[opt.AccIdx] = true;
                if (enforceUniqueClasses)
                    usedClasses.Add(opt.ClassName);
                current[slot] = (opt.AccIdx, opt.ClassName);

                int addLeader = hasPrefLeader && string.Equals(pool[opt.AccIdx].Username, prefLeader, StringComparison.OrdinalIgnoreCase) ? 1 : 0;
                int addRoster = pool[opt.AccIdx].Level + (ownedPerMember[opt.AccIdx].Count * 10);
                Search(slot + 1, filled + 1, rankSum + opt.Rank, leaderInc + addLeader, rosterScore + addRoster);

                current[slot] = null;
                if (enforceUniqueClasses)
                    usedClasses.Remove(opt.ClassName);
                usedAcc[opt.AccIdx] = false;
            }

            Search(slot + 1, filled, rankSum, leaderInc, rosterScore);
        }

        Search(0, 0, 0, 0, 0);

        HashSet<int> usedAccIndices = matchedBySlot.Values.Select(v => v.AccIdx).ToHashSet();
        HashSet<string> finalUsedClasses = matchedBySlot.Values
            .Select(v => NormalizeClassName(v.ChosenClass))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        List<int> leftoverIndices = Enumerable.Range(0, pool.Count)
            .Where(i => !usedAccIndices.Contains(i))
            .OrderByDescending(i => hasPrefLeader && string.Equals(pool[i].Username, prefLeader, StringComparison.OrdinalIgnoreCase) ? 1 : 0)
            .ThenByDescending(i => ownedPerMember[i].Count)
            .ThenByDescending(i => pool[i].Level)
            .ToList();

        int leftIdx = 0;
        int ready = 0;
        int missing = 0;

        for (int i = 0; i < slotCount; i++)
        {
            ArmyRoleAssignment baseRole = preset.Roles[i];
            string assignedUser = baseRole.AccountUsername;
            string assignedClass = NormalizeClassName(baseRole.ClassName);

            if (matchedBySlot.TryGetValue(i, out var match))
            {
                assignedUser = pool[match.AccIdx].Username;
                assignedClass = NormalizeClassName(match.ChosenClass);
                ready++;
            }
            else if (leftIdx < leftoverIndices.Count)
            {
                int fallbackIdx = leftoverIndices[leftIdx++];
                ArmyMemberTelemetry fallbackMember = pool[fallbackIdx];
                assignedUser = fallbackMember.Username;
                assignedClass = enforceUniqueClasses
                    ? (slotCandidates[i].FirstOrDefault(c => !finalUsedClasses.Contains(c)) ?? NormalizeClassName(baseRole.ClassName))
                    : NormalizeClassName(baseRole.ClassName);
                finalUsedClasses.Add(assignedClass);

                if (ownedPerMember[fallbackIdx].Contains(assignedClass))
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
            string.Equals(cls, "Lord of Order", StringComparison.OrdinalIgnoreCase) ? "Lord of Order" : cls.Trim();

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
                lines.Add($"Options:a={C(0, "Verus DoomKnight")}");
                lines.Add($"Options:b={C(1, "ArchPaladin")}");
                break;

            case "ultra_nulgath":
                lines.Add($"Options:a={C(0, "Lord of Order")}");
                lines.Add($"Options:b={C(1, "ArchPaladin")}");
                break;

            case "ultra_dage":
                lines.Add($"Options:a={C(0, "ArchPaladin")}");
                lines.Add($"Options:b={C(1, "StoneCrusher")}");
                lines.Add($"Options:primaryDecayer={C(2, "Verus DoomKnight")}");
                lines.Add($"Options:secondaryDecayer=");
                break;

            case "ultra_tyndarius":
                lines.Add($"Options:Ball1Taunter={C(1, "Verus DoomKnight")}");
                lines.Add($"Options:Ball2Killer={C(3, "King's Echo")}");
                lines.Add($"Options:TynTaunter1={C(0, "ArchPaladin")}");
                lines.Add($"Options:TynTaunter2={C(2, "Lord of Order")}");
                break;

            case "ultra_drago":
                lines.Add($"Options:PrimaryTaunter={C(0, "ArchPaladin")}");
                lines.Add($"Options:SecondaryTaunter={C(1, "Verus DoomKnight")}");
                break;

            case "ultra_darkon":
                lines.Add($"Options:PrimaryTaunter={C(0, "Lord of Order")}");
                lines.Add($"Options:SecondaryTaunter={C(1, "Verus DoomKnight")}");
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
                lines.Add($"Options:LeftCrystalT1={C(0, "StoneCrusher")}");
                lines.Add($"Options:RightCrystalT1={C(1, "Lord of Order")}");
                lines.Add($"Options:LeftCrystalT2={C(2, "ArchPaladin")}");
                lines.Add($"Options:RightCrystalT2={C(3, "ArchFiend")}");
                break;
        }

        File.WriteAllLines(cfgPath, lines);
        ClearStaleUltraSyncFiles();
        return cfgPath;
    }
}
