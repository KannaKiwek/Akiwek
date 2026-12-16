using Skua.Core.Models;
using Skua.Core.Models.Native;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;

namespace Skua.Manager.Avalonia.Services;

public sealed record ManagerChapterInfo(
    string Name,
    string RelativeScriptPath,
    string FullScriptPath,
    int CheckSlot,
    int CheckValue);

public sealed record ManagerUltraPresetSpec(
    string Id,
    string DisplayName,
    string OptionsStorage,
    string ScriptPath,
    string[][] RoleFallbacks,
    (string RoleName, string DefaultClass, string Potion)[] Roles);

/// <summary>
/// Cross-process IPC helper enabling KannaKiwek Manager to read live telemetry,
/// write army_config.json, dispatch serialized ArmyCommandQueue envelopes,
/// discover F2P story/event chapters, and generate Ultrasv2/*.cfg files.
/// </summary>
public static partial class ArmyLiveIpcHelper
{
    private static readonly JsonSerializerOptions _jsonOptions = new() { WriteIndented = false };
    private static readonly TimeSpan StaleThreshold = TimeSpan.FromSeconds(75);
    private static readonly Mutex _configMutex = new(false, @"Local\KannaKiwek.ArmyCoordinator.ConfigLock");

    static ArmyLiveIpcHelper()
    {
        _ = System.Threading.Tasks.Task.Run(Skua.Core.Services.ArmyCoordinatorService.CleanupStaleRuntimeFiles);
    }

    private static readonly object _questLookupLock = new();
    private static Dictionary<int, (int Slot, int Value)>? _questLookup;
    private static readonly object _advancedSkillModesLock = new();
    private static Dictionary<string, List<string>>? _advancedSkillModes;

    private static readonly Dictionary<string, string> _classFarmScripts = new(StringComparer.OrdinalIgnoreCase)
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
        ["ArchFiend"] = @"Nation\Various\Archfiend.cs",
        ["Blaze Binder"] = @"Other\Classes\Daily-Classes\BlazeBinder.cs",
        ["Shaman"] = @"Other\Classes\REP-based\Shaman.cs"
    };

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
            {
                steps.Add(new ArmyUltraClassStep
                {
                    ClassName = cls,
                    ScriptPath = full
                });
            }
        }
        return steps;
    }

    private static readonly string[] _genericF2pDps =
    [
        "King's Echo", "Legion Revenant", "Chaos Avenger", "Verus DoomKnight",
        "Void Highlord", "Dragon of Time", "LightCaster", "StoneCrusher"
    ];

    public static readonly ManagerUltraPresetSpec[] UltraPresets =
    [
        new(
            "ultra_dailies_f2p",
            "Ultra Dailies Trio + Tyndarius (4-Man F2P)",
            "UltraDailies",
            @"Ultrasv2\UltraDailies.cs",
            [
                ["ArchPaladin", "Lord of Order", "StoneCrusher"],
                ["Lord of Order", "StoneCrusher", "ArchPaladin"],
                ["StoneCrusher", "Legion Revenant", "LightCaster", "Dragon of Time"],
                _genericF2pDps
            ],
            [
                ("Warden T1 / Tyn T1", "ArchPaladin", "Scroll of Enrage"),
                ("Tyn T2 / Support", "Lord of Order", "Fate Tonic"),
                ("Warden T2 / Ball1 T", "StoneCrusher", "Scroll of Enrage"),
                ("Ball2 / Burst DPS", "King's Echo", "Potent Battle Elixir")
            ]),
        new(
            "ultra_ezrajal",
            "Ultra Ezrajal Daily (4-Man Meta F2P)",
            "UltraEzrajal-v2",
            @"Ultrasv2\UltraEzrajalv2.cs",
            [
                ["Verus DoomKnight", "ArchPaladin", "Legion Revenant"],
                ["Lord of Order", "StoneCrusher"],
                ["StoneCrusher", "ArchPaladin"],
                ["King's Echo", "Void Highlord", "Dragon of Time", "Legion Revenant"]
            ],
            [
                ("Defense Shred / DPS", "Verus DoomKnight", "Potent Battle Elixir"),
                ("Support / Buff", "Lord of Order", "Fate Tonic"),
                ("Haste / Mana Buff", "StoneCrusher", "Sage Tonic"),
                ("Burst DPS", "King's Echo", "Potent Malevolence Elixir")
            ]),
        new(
            "ultra_warden",
            "Ultra Warden Daily (4-Man Meta F2P)",
            "UltraWarden-v2",
            @"Ultrasv2\UltraWardenv2.cs",
            [
                ["Verus DoomKnight", "ArchPaladin", "Chaos Avenger"],
                ["ArchPaladin", "StoneCrusher", "Lord of Order"],
                ["Lord of Order", "StoneCrusher"],
                ["King's Echo", "Legion Revenant", "Void Highlord", "Dragon of Time"]
            ],
            [
                ("Taunter 1 (0s)", "Verus DoomKnight", "Scroll of Enrage"),
                ("Taunter 2 (5s)", "ArchPaladin", "Scroll of Enrage"),
                ("Support / Buff", "Lord of Order", "Fate Tonic"),
                ("Burst DPS", "King's Echo", "Potent Malevolence Elixir")
            ]),
        new(
            "ultra_engineer",
            "Ultra Engineer Daily (4-Man Meta F2P)",
            "UltraEngineer-v2",
            @"Ultrasv2\UltraEngineerv2.cs",
            [
                ["Verus DoomKnight", "ArchPaladin", "Legion Revenant"],
                ["Lord of Order", "StoneCrusher"],
                ["StoneCrusher", "ArchPaladin"],
                ["King's Echo", "Void Highlord", "Dragon of Time", "Legion Revenant"]
            ],
            [
                ("Drone Shred / DPS", "Verus DoomKnight", "Potent Battle Elixir"),
                ("Support / Buff", "Lord of Order", "Fate Tonic"),
                ("Haste / Mana Buff", "StoneCrusher", "Sage Tonic"),
                ("Burst DPS", "King's Echo", "Potent Malevolence Elixir")
            ]),
        new(
            "ultra_tyndarius",
            "Ultra Avatar Tyndarius Daily (4-Man Meta F2P)",
            "UltraAvatarTyndarius-v2",
            @"Ultrasv2\UltraAvatarTyndariusv2.cs",
            [
                ["ArchPaladin", "StoneCrusher"],
                ["Verus DoomKnight", "StoneCrusher", "Legion Revenant"],
                ["Lord of Order", "StoneCrusher"],
                ["King's Echo", "Dragon of Time", "Void Highlord", "Legion Revenant"]
            ],
            [
                ("Boss Taunt 1", "ArchPaladin", "Scroll of Enrage"),
                ("Ball 1 Taunter", "Verus DoomKnight", "Scroll of Enrage"),
                ("Boss Taunt 2", "Lord of Order", "Scroll of Enrage"),
                ("Ball 2 / DPS", "King's Echo", "Potent Battle Elixir")
            ]),
        new(
            "ultra_speaker",
            "Ultra Speaker Weekly (4-Man Meta F2P)",
            "UltraSpeaker-v2",
            @"Ultrasv2\UltraSpeakerv2.cs",
            [
                ["Lord of Order", "ArchPaladin"],
                ["StoneCrusher", "Legion Revenant", "ArchPaladin"],
                ["ArchPaladin", "Legion Revenant", "Verus DoomKnight"],
                ["Verus DoomKnight", "Legion Revenant", "Chaos Avenger", "King's Echo", "Void Highlord"]
            ],
            [
                ("Taunt 1 (0s)", "Lord of Order", "Scroll of Enrage"),
                ("Taunt 2 (4s)", "StoneCrusher", "Scroll of Enrage"),
                ("Taunt 3 (8s)", "ArchPaladin", "Scroll of Enrage"),
                ("Main DPS / Debuff", "Verus DoomKnight", "Potent Battle Elixir")
            ]),
        new(
            "champion_drakath",
            "Champion Drakath Weekly (4-Man Meta F2P)",
            "ChampionDrakath-v2",
            @"Ultrasv2\ChampionDrakathv2.cs",
            [
                ["ArchPaladin", "Chaos Avenger"],
                ["Lord of Order", "StoneCrusher"],
                ["StoneCrusher", "Verus DoomKnight"],
                ["Shaman", "King's Echo", "Legion Revenant", "Dragon of Time"]
            ],
            [
                ("Taunter 1 (Primary)", "ArchPaladin", "Scroll of Enrage"),
                ("Taunter 2 (Support)", "Lord of Order", "Scroll of Enrage"),
                ("Taunter 3", "StoneCrusher", "Scroll of Enrage"),
                ("2M Anti-Dodge DPS", "Shaman", "Potent Malevolence Elixir")
            ]),
        new(
            "ultra_dage",
            "Ultra Dage Weekly (4-Man Meta F2P)",
            "UltraDage-v2",
            @"Ultrasv2\UltraDagev2.cs",
            [
                ["ArchPaladin", "Chaos Avenger"],
                ["StoneCrusher", "Verus DoomKnight"],
                ["Verus DoomKnight", "Void Highlord"],
                ["King's Echo", "Void Highlord", "Chaos Avenger", "Dragon of Time"]
            ],
            [
                ("Taunt 1 (0s)", "ArchPaladin", "Scroll of Enrage"),
                ("Taunt 2 (5s)", "StoneCrusher", "Scroll of Enrage"),
                ("Primary Decayer", "Verus DoomKnight", "Scroll of Life Steal"),
                ("Health-Vamp DPS", "King's Echo", "Scroll of Life Steal")
            ]),
        new(
            "ultra_nulgath",
            "Ultra Nulgath Weekly (4-Man Meta F2P)",
            "UltraNulgath-v2",
            @"Ultrasv2\UltraNulgathv2.cs",
            [
                ["Lord of Order", "StoneCrusher"],
                ["ArchPaladin", "StoneCrusher"],
                ["Verus DoomKnight", "Dragon of Time"],
                ["King's Echo", "Dragon of Time", "Void Highlord", "Chaos Avenger"]
            ],
            [
                ("Loop Taunt 1 (0s)", "Lord of Order", "Scroll of Enrage"),
                ("Loop Taunt 2 (5s)", "ArchPaladin", "Scroll of Enrage"),
                ("Blade Shred / Debuff", "Verus DoomKnight", "Potent Battle Elixir"),
                ("Blade & Boss DPS", "King's Echo", "Potent Malevolence Elixir")
            ]),
        new(
            "ultra_darkon",
            "Ultra Darkon Weekly (4-Man Meta F2P)",
            "UltraDarkon-v2",
            @"Ultrasv2\UltraDarkonv2.cs",
            [
                ["Lord of Order", "ArchPaladin"],
                ["Verus DoomKnight", "StoneCrusher"],
                ["StoneCrusher", "ArchPaladin"],
                ["King's Echo", "LightCaster", "Dragon of Time", "Void Highlord"]
            ],
            [
                ("Primary Taunter (0s)", "Lord of Order", "Scroll of Enrage"),
                ("Secondary Taunter (5s)", "Verus DoomKnight", "Scroll of Enrage"),
                ("Heal / Haste", "StoneCrusher", "Sage Tonic"),
                ("Main DPS", "King's Echo", "Potent Malevolence Elixir")
            ]),
        new(
            "ultra_drago",
            "Ultra Drago Weekly (4-Man Meta F2P)",
            "UltraDrago-v2",
            @"Ultrasv2\UltraDragov2.cs",
            [
                ["ArchPaladin", "Legion Revenant"],
                ["Verus DoomKnight", "StoneCrusher"],
                ["Lord of Order", "StoneCrusher"],
                ["King's Echo", "Chaos Avenger", "Void Highlord", "Dragon of Time"]
            ],
            [
                ("Primary Taunter", "ArchPaladin", "Scroll of Enrage"),
                ("Secondary Taunter", "Verus DoomKnight", "Scroll of Enrage"),
                ("Support", "Lord of Order", "Fate Tonic"),
                ("Executioner / Boss DPS", "King's Echo", "Potent Malevolence Elixir")
            ]),
        new(
            "ultra_gramiel",
            "Ultra Gramiel Weekly (4-Man Meta F2P)",
            "UltraGramiel-v2",
            @"Ultrasv2\UltraGramielv2.cs",
            [
                ["StoneCrusher", "Verus DoomKnight"],
                ["Lord of Order", "StoneCrusher"],
                ["ArchPaladin", "Verus DoomKnight"],
                ["ArchFiend", "Verus DoomKnight", "Shaman", "Void Highlord"]
            ],
            [
                ("Left Crystal T1", "StoneCrusher", "Scroll of Enrage"),
                ("Right Crystal T1", "Lord of Order", "Scroll of Enrage"),
                ("Left Crystal T2", "ArchPaladin", "Scroll of Enrage"),
                ("Right Crystal T2", "ArchFiend", "Scroll of Enrage")
            ])
    ];

    public static string LiveDir => Path.Combine(ClientFileSources.SkuaDIR, "army_live");
    public static string ConfigPath => Path.Combine(LiveDir, "army_config.json");
    public static string ActivityLogPath => Path.Combine(LiveDir, "activity_log.json");
    public static string BroadcastCmdPath => Path.Combine(LiveDir, "cmd_all.json");
    public static string TargetCmdPath(int pid) => Path.Combine(LiveDir, $"cmd_pid_{pid}.json");

    [GeneratedRegex(@"Story\.(?:KillQuest|MapItemQuest|BuyQuest|ChainQuest|QuestProgression)\s*\(\s*(\d+)", RegexOptions.Compiled)]
    private static partial Regex PrimaryQuestRegex();

    [GeneratedRegex(@"(?:Core\.isCompletedBefore|Core\.EnsureAccept|Core\.EnsureComplete|Bot\.Quests\.UpdateQuest|Bot\.Quests\.EnsureAccept|Bot\.Quests\.EnsureComplete)\s*\(\s*(\d+)", RegexOptions.Compiled)]
    private static partial Regex SecondaryQuestRegex();

    [GeneratedRegex(@"(?:isCompletedBefore|QuestProgression)\s*\(\s*(\d+)\s*\)", RegexOptions.Compiled)]
    private static partial Regex CompletionGateRegex();

    [GeneratedRegex(@"(?:public|private|internal)\s+(?:static\s+)?void\s+([A-Za-z0-9_]+)\s*\(", RegexOptions.Compiled)]
    private static partial Regex MethodDeclRegex();

    [GeneratedRegex(@"\.([A-Za-z0-9_]+)\s*\(", RegexOptions.Compiled)]
    private static partial Regex MemberCallRegex();

    [GeneratedRegex(@"(\d+)", RegexOptions.Compiled)]
    private static partial Regex SortNumberRegex();

    public static bool TryGetClassFarmScript(string className, out string relativePath)
    {
        if (!string.IsNullOrWhiteSpace(className) && _classFarmScripts.TryGetValue(className.Trim(), out string? p))
        {
            relativePath = p;
            return true;
        }
        relativePath = string.Empty;
        return false;
    }

    public static ArmySharedConfig LoadConfig()
    {
        if (KannaKiwekRustBridge.TryLoadConfig(ConfigPath, out ArmySharedConfig shmCfg))
            return shmCfg;
        return WithLock(() => ReadJson<ArmySharedConfig>(ConfigPath) ?? new ArmySharedConfig());
    }

    public static void SaveConfig(ArmySharedConfig config)
    {
        KannaKiwekRustBridge.TrySaveConfig(config);
        WithLock(() =>
        {
            Directory.CreateDirectory(LiveDir);
            WriteJsonAtomic(ConfigPath, config);
        });
    }

    public static List<ArmyMemberTelemetry> ReadLiveMembers()
    {
        List<ArmyMemberTelemetry> list = [];
        if (KannaKiwekRustBridge.TryReadLiveMembers(StaleThreshold, out List<ArmyMemberTelemetry> shmList))
        {
            list = shmList;
        }
        else
        {
            try
            {
                if (!Directory.Exists(LiveDir))
                    return list;

                DateTime cutoff = DateTime.UtcNow - StaleThreshold;
                foreach (string file in Directory.EnumerateFiles(LiveDir, "pid_*.json"))
                {
                    ArmyMemberTelemetry? m = ReadJson<ArmyMemberTelemetry>(file);
                    if (m == null || m.LastHeartbeatUtc < cutoff)
                        continue;
                    list.Add(m);
                }
            }
            catch { }
        }

        return list.OrderBy(m => m.Username, StringComparer.OrdinalIgnoreCase).ThenBy(m => m.Pid).ToList();
    }

    public static List<AccountVaultSnapshot> ReadVaultSnapshots()
    {
        string dir = Path.Combine(ClientFileSources.SkuaDIR, "vault_snapshots");
        if (!Directory.Exists(dir))
            return [];

        if (KannaKiwekRustBridge.TryLoadVaultSnapshots(dir, out List<AccountVaultSnapshot> fastSnaps))
            return fastSnaps;

        List<AccountVaultSnapshot> result = [];
        foreach (string file in Directory.EnumerateFiles(dir, "*.json"))
        {
            AccountVaultSnapshot? snap = ReadJson<AccountVaultSnapshot>(file);
            if (snap != null && !string.IsNullOrWhiteSpace(snap.Username))
                result.Add(snap);
        }
        return result;
    }

    public static void SendBroadcastCommand(string action, Dictionary<string, string>? parameters = null)
    {
        if (KannaKiwekRustBridge.TrySendCommand(0, action, parameters))
            return;
        SendEnvelope(BroadcastCmdPath, action, parameters);
    }

    public static void SendTargetedCommand(int pid, string action, Dictionary<string, string>? parameters = null)
    {
        if (KannaKiwekRustBridge.TrySendCommand(pid, action, parameters))
            return;
        SendEnvelope(TargetCmdPath(pid), action, parameters);
    }

    public static void AppendActivityLog(string message)
    {
        if (string.IsNullOrWhiteSpace(message))
            return;

        string formatted = $"[{DateTime.Now:HH:mm:ss}] {message.Trim()}";
        if (KannaKiwekRustBridge.TryAppendActivityLog(formatted))
            return;

        WithLock(() =>
        {
            Directory.CreateDirectory(LiveDir);
            List<string> logs = ReadJson<List<string>>(ActivityLogPath) ?? [];
            logs.Add(formatted);
            if (logs.Count > 80)
                logs = logs.Skip(logs.Count - 80).ToList();
            WriteJsonAtomic(ActivityLogPath, logs);
        });
    }

    public static List<string> ReadActivityLog()
    {
        if (KannaKiwekRustBridge.TryReadActivityLogs(out List<string> shmLogs))
            return shmLogs;
        return WithLock(() => ReadJson<List<string>>(ActivityLogPath) ?? []);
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

    private static string NormalizeUltraClassName(string? cls)
    {
        string trimmed = (cls ?? string.Empty).Trim();
        if (string.Equals(trimmed, "Lord Of Order", StringComparison.OrdinalIgnoreCase))
            return "Lord of Order";
        return trimmed;
    }

    public static string CanonicalUltraClassFamily(string? cls)
    {
        string norm = NormalizeUltraClassName(cls).ToLowerInvariant();
        return norm switch
        {
            "chrono shadowhunter" or "chrono shadowslayer" => "chrono_shadowhunter",
            "quantum chronomancer" or "continuum chronomancer" => "quantum_chronomancer",
            "obsidian paladin chronomancer" or "paladin chronomancer" => "paladin_chronomancer",
            "interstellar knight" or "infinity knight" => "infinity_knight",
            "shadowweaver of time" or "shadowstalker of time" or "shadowwalker of time" => "swot",
            "phantom chronomancer" or "phantasm chronomancer" => "phantom_chronomancer",
            "stonecrusher" or "infinity titan" => "stonecrusher",
            _ => norm
        };
    }

    public static List<string> ParsePinnedUltraUsernames(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return [];
        return raw
            .Split([',', ';', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(s => s.Trim())
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    // Hybrid Best-For-Ultra slot options:
    // Suitable owned Calendar classes rank first (0..k); the FINAL entry is ALWAYS the farmable F2P Meta Anchor.
    // Calendar classes are never farmed; strict mechanic anchors (LoO, Speaker taunters, Drakath AP) remain locked.
    private static readonly Dictionary<string, string[][]> HybridStrictSlotOptions = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ultra_dailies_f2p"] =
        [
            ["Obsidian Paladin Chronomancer", "Paladin Chronomancer", "ArchPaladin"],
            ["Lord of Order"],
            ["Quantum Chronomancer", "Continuum Chronomancer", "StoneCrusher"],
            ["Chrono ShadowHunter", "Chrono ShadowSlayer", "Interstellar Knight", "Infinity Knight", "ShadowWeaver of Time", "ShadowStalker of Time", "ShadowWalker of Time", "King's Echo"]
        ],
        ["ultra_ezrajal"] =
        [
            ["Quantum Chronomancer", "Continuum Chronomancer", "Verus DoomKnight"],
            ["Lord of Order"],
            ["Obsidian Paladin Chronomancer", "Paladin Chronomancer", "StoneCrusher"],
            ["Chrono ShadowHunter", "Chrono ShadowSlayer", "Interstellar Knight", "Infinity Knight", "ShadowWeaver of Time", "ShadowStalker of Time", "ShadowWalker of Time", "King's Echo"]
        ],
        ["ultra_warden"] =
        [
            ["Quantum Chronomancer", "Continuum Chronomancer", "Verus DoomKnight"],
            ["Obsidian Paladin Chronomancer", "Paladin Chronomancer", "ArchPaladin"],
            ["Lord of Order"],
            ["Chrono ShadowHunter", "Chrono ShadowSlayer", "Interstellar Knight", "Infinity Knight", "ShadowWeaver of Time", "ShadowStalker of Time", "ShadowWalker of Time", "King's Echo"]
        ],
        ["ultra_engineer"] =
        [
            ["Quantum Chronomancer", "Continuum Chronomancer", "Verus DoomKnight"],
            ["Lord of Order"],
            ["Obsidian Paladin Chronomancer", "Paladin Chronomancer", "StoneCrusher"],
            ["Chrono ShadowHunter", "Chrono ShadowSlayer", "Interstellar Knight", "Infinity Knight", "ShadowWeaver of Time", "ShadowStalker of Time", "ShadowWalker of Time", "King's Echo"]
        ],
        ["ultra_tyndarius"] =
        [
            ["Obsidian Paladin Chronomancer", "Paladin Chronomancer", "ArchPaladin"],
            ["Quantum Chronomancer", "Continuum Chronomancer", "Verus DoomKnight"],
            ["Lord of Order"],
            ["Chrono ShadowHunter", "Chrono ShadowSlayer", "Interstellar Knight", "Infinity Knight", "ShadowWeaver of Time", "ShadowStalker of Time", "ShadowWalker of Time", "King's Echo"]
        ],
        ["ultra_speaker"] =
        [
            ["Lord of Order"],
            ["StoneCrusher"],
            ["ArchPaladin"],
            ["Quantum Chronomancer", "Continuum Chronomancer", "Chrono ShadowHunter", "Chrono ShadowSlayer", "Verus DoomKnight"]
        ],
        ["champion_drakath"] =
        [
            ["ArchPaladin"],
            ["Lord of Order"],
            ["Quantum Chronomancer", "Continuum Chronomancer", "StoneCrusher"],
            ["Chrono ShadowHunter", "Chrono ShadowSlayer", "Shaman"]
        ],
        ["ultra_dage"] =
        [
            ["ArchPaladin"],
            ["Quantum Chronomancer", "Continuum Chronomancer", "StoneCrusher"],
            ["Verus DoomKnight"],
            ["Chrono ShadowHunter", "Chrono ShadowSlayer", "Interstellar Knight", "Infinity Knight", "King's Echo"]
        ],
        ["ultra_nulgath"] =
        [
            ["Lord of Order"],
            ["Obsidian Paladin Chronomancer", "Paladin Chronomancer", "ArchPaladin"],
            ["Quantum Chronomancer", "Continuum Chronomancer", "Verus DoomKnight"],
            ["Chrono ShadowHunter", "Chrono ShadowSlayer", "Interstellar Knight", "Infinity Knight", "ShadowWeaver of Time", "ShadowStalker of Time", "ShadowWalker of Time", "King's Echo"]
        ],
        ["ultra_darkon"] =
        [
            ["Lord of Order"],
            ["Quantum Chronomancer", "Continuum Chronomancer", "Verus DoomKnight"],
            ["Obsidian Paladin Chronomancer", "Paladin Chronomancer", "StoneCrusher"],
            ["Chrono ShadowHunter", "Chrono ShadowSlayer", "Interstellar Knight", "Infinity Knight", "Phantom Chronomancer", "Phantasm Chronomancer", "King's Echo"]
        ],
        ["ultra_drago"] =
        [
            ["Obsidian Paladin Chronomancer", "Paladin Chronomancer", "ArchPaladin"],
            ["Quantum Chronomancer", "Continuum Chronomancer", "Verus DoomKnight"],
            ["Lord of Order"],
            ["Chrono ShadowHunter", "Chrono ShadowSlayer", "Interstellar Knight", "Infinity Knight", "King's Echo"]
        ],
        ["ultra_gramiel"] =
        [
            ["Quantum Chronomancer", "Continuum Chronomancer", "StoneCrusher"],
            ["Lord of Order"],
            ["Obsidian Paladin Chronomancer", "Paladin Chronomancer", "ArchPaladin"],
            ["Chrono ShadowHunter", "Chrono ShadowSlayer", "Interstellar Knight", "Infinity Knight", "ArchFiend"]
        ]
    };

    private static string[] GetAllowedClassesForSlot(ManagerUltraPresetSpec spec, int slotIndex, bool strictMetaClasses)
    {
        string[]? hybrid = HybridStrictSlotOptions.TryGetValue(spec.Id, out string[][]? rows) && slotIndex < rows.Length
            ? rows[slotIndex]
            : null;

        if (strictMetaClasses)
            return hybrid ?? [NormalizeUltraClassName(spec.Roles[slotIndex].DefaultClass)];

        IEnumerable<string> combined = (hybrid ?? [NormalizeUltraClassName(spec.Roles[slotIndex].DefaultClass)])
            .Concat(slotIndex < spec.RoleFallbacks.Length ? spec.RoleFallbacks[slotIndex] : []);
        return combined
            .Select(NormalizeUltraClassName)
            .Where(c => !string.IsNullOrWhiteSpace(c))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private sealed record UltraCandidateAccount(
        string Username,
        int Level,
        HashSet<string> OwnedClasses);

    private static (Dictionary<int, (int AccountIndex, string ClassName)> Matched, int FilledCount)
        SolveBestUniqueUltraAssignment(
            ManagerUltraPresetSpec spec,
            IReadOnlyList<UltraCandidateAccount> candidates,
            string? preferredLeaderUsername,
            bool strictMetaClasses = true,
            IReadOnlyCollection<string>? pinnedUsernames = null)
    {
        int slotCount = Math.Min(4, spec.Roles.Length);
        int accountCount = candidates.Count;
        string prefLeader = (preferredLeaderUsername ?? string.Empty).Trim();
        bool hasPrefLeader = !string.IsNullOrWhiteSpace(prefLeader)
            && !string.Equals(prefLeader, "Auto (Akun Pertama)", StringComparison.OrdinalIgnoreCase);

        HashSet<string> pinnedSet = pinnedUsernames != null && pinnedUsernames.Count > 0
            ? new HashSet<string>(pinnedUsernames.Where(u => !string.IsNullOrWhiteSpace(u)).Select(u => u.Trim()), StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        bool[] isPinned = new bool[accountCount];
        int totalPinnedPresent = 0;
        for (int a = 0; a < accountCount; a++)
        {
            if (pinnedSet.Contains(candidates[a].Username))
            {
                isPinned[a] = true;
                totalPinnedPresent++;
            }
        }
        int maxNonPinnedAllowed = Math.Max(0, slotCount - Math.Min(slotCount, totalPinnedPresent));

        // Precompute feasible (accountIdx, className, rank) per slot
        // In Hybrid Meta mode, each slot accepts suitable owned Calendar upgrades (ranked best-first) + its authoritative F2P Anchor.
        List<(int AccIdx, string ClassName, int Rank)>[] slotOptions = new List<(int, string, int)>[slotCount];
        for (int s = 0; s < slotCount; s++)
        {
            slotOptions[s] = [];
            string[] allowed = GetAllowedClassesForSlot(spec, s, strictMetaClasses);
            for (int a = 0; a < accountCount; a++)
            {
                for (int r = 0; r < allowed.Length; r++)
                {
                    string norm = NormalizeUltraClassName(allowed[r]);
                    if (candidates[a].OwnedClasses.Contains(norm))
                        slotOptions[s].Add((a, norm, r));
                }
            }
        }

        int bestFilled = -1;
        int bestPinnedFilled = -1;
        int bestLeaderIncluded = -1;
        int bestRankSum = int.MaxValue;
        int bestRosterScore = -1;
        Dictionary<int, (int AccountIndex, string ClassName)> bestMatched = new();

        bool[] usedAcc = new bool[accountCount];
        HashSet<string> usedFamilies = new(StringComparer.OrdinalIgnoreCase);
        (int AccIdx, string ClassName)?[] current = new (int, string)?[slotCount];

        void Search(int slot, int filled, int pinnedFilled, int nonPinnedUsed, int rankSum, int leaderInc, int rosterScore)
        {
            if (slot == slotCount)
            {
                bool better = filled > bestFilled
                    || (filled == bestFilled && pinnedFilled > bestPinnedFilled)
                    || (filled == bestFilled && pinnedFilled == bestPinnedFilled && leaderInc > bestLeaderIncluded)
                    || (filled == bestFilled && pinnedFilled == bestPinnedFilled && leaderInc == bestLeaderIncluded && rankSum < bestRankSum)
                    || (filled == bestFilled && pinnedFilled == bestPinnedFilled && leaderInc == bestLeaderIncluded && rankSum == bestRankSum && rosterScore > bestRosterScore);
                if (better)
                {
                    bestFilled = filled;
                    bestPinnedFilled = pinnedFilled;
                    bestLeaderIncluded = leaderInc;
                    bestRankSum = rankSum;
                    bestRosterScore = rosterScore;
                    bestMatched = new Dictionary<int, (int, string)>();
                    for (int i = 0; i < slotCount; i++)
                    {
                        if (current[i].HasValue)
                            bestMatched[i] = current[i]!.Value;
                    }
                }
                return;
            }

            // Pruning: even if all remaining slots are filled, cannot beat bestFilled
            if (filled + (slotCount - slot) < bestFilled)
                return;

            foreach (var opt in slotOptions[slot])
            {
                string family = CanonicalUltraClassFamily(opt.ClassName);
                if (usedAcc[opt.AccIdx] || usedFamilies.Contains(family))
                    continue;
                int nextNonPinned = nonPinnedUsed + (isPinned[opt.AccIdx] ? 0 : 1);
                if (nextNonPinned > maxNonPinnedAllowed)
                    continue;

                usedAcc[opt.AccIdx] = true;
                usedFamilies.Add(family);
                current[slot] = (opt.AccIdx, opt.ClassName);

                int addPinned = isPinned[opt.AccIdx] ? 1 : 0;
                int addLeader = hasPrefLeader && string.Equals(candidates[opt.AccIdx].Username, prefLeader, StringComparison.OrdinalIgnoreCase) ? 1 : 0;
                int addRoster = candidates[opt.AccIdx].Level + (candidates[opt.AccIdx].OwnedClasses.Count * 10);
                Search(slot + 1, filled + 1, pinnedFilled + addPinned, nextNonPinned, rankSum + opt.Rank, leaderInc + addLeader, rosterScore + addRoster);

                current[slot] = null;
                usedFamilies.Remove(family);
                usedAcc[opt.AccIdx] = false;
            }

            // Allow leaving this slot unfilled only if fewer than 4 accounts can fill all slots uniquely
            Search(slot + 1, filled, pinnedFilled, nonPinnedUsed, rankSum, leaderInc, rosterScore);
        }

        Search(0, 0, 0, 0, 0, 0, 0);
        return (bestMatched, bestFilled);
    }

    public static (List<string> SelectedUsernames, List<string> ParkedUsernames, bool AllSlotsOwned)
        SelectAccountsForUltraLaunch(
            string presetId,
            IReadOnlyList<string> candidateUsernames,
            string? preferredLeaderUsername,
            IReadOnlyList<ArmyMemberTelemetry> liveMembers,
            IReadOnlyList<AccountVaultSnapshot> snapshots,
            bool allowExtraHelpersIfMissingHero,
            bool strictMetaClasses = true,
            IReadOnlyCollection<string>? pinnedUsernames = null)
    {
        if (candidateUsernames.Count <= 4)
            return ([.. candidateUsernames], [], true);

        ManagerUltraPresetSpec spec = UltraPresets.FirstOrDefault(p => string.Equals(p.Id, presetId, StringComparison.OrdinalIgnoreCase))
            ?? UltraPresets[0];

        Dictionary<string, ArmyMemberTelemetry> liveByUser = liveMembers
            .GroupBy(m => m.Username, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        Dictionary<string, AccountVaultSnapshot> snapByUser = snapshots
            .GroupBy(s => s.Username, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.LastUpdatedUtc).First(), StringComparer.OrdinalIgnoreCase);

        List<UltraCandidateAccount> candidates = [];
        foreach (string username in candidateUsernames)
        {
            HashSet<string> owned = new(StringComparer.OrdinalIgnoreCase);
            int level = 1;
            if (liveByUser.TryGetValue(username, out ArmyMemberTelemetry? tel))
            {
                level = Math.Max(level, tel.Level);
                if (!string.IsNullOrWhiteSpace(tel.ClassName))
                    owned.Add(NormalizeUltraClassName(tel.ClassName));
                foreach (string k in tel.OwnedKeyItems)
                    owned.Add(NormalizeUltraClassName(k));
            }
            if (snapByUser.TryGetValue(username, out AccountVaultSnapshot? snap))
            {
                level = Math.Max(level, snap.Level);
                if (!string.IsNullOrWhiteSpace(snap.CurrentClass))
                    owned.Add(NormalizeUltraClassName(snap.CurrentClass));
                foreach (VaultItemEntry item in snap.Items)
                {
                    if (!string.IsNullOrWhiteSpace(item.Name))
                        owned.Add(NormalizeUltraClassName(item.Name));
                }
            }
            candidates.Add(new UltraCandidateAccount(username, level, owned));
        }

        HashSet<string> pinnedSet = pinnedUsernames != null && pinnedUsernames.Count > 0
            ? new HashSet<string>(pinnedUsernames.Where(u => !string.IsNullOrWhiteSpace(u)).Select(u => u.Trim()), StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        int slotCount = Math.Min(4, spec.Roles.Length);
        var (matched, filledCount) = SolveBestUniqueUltraAssignment(spec, candidates, preferredLeaderUsername, strictMetaClasses, pinnedSet);
        bool allOwned = filledCount >= Math.Min(slotCount, candidateUsernames.Count);

        // If hero farming is needed and AutoFarmHero is enabled, allow all 5 accounts to launch so extras help carry the farm first
        if (!allOwned && allowExtraHelpersIfMissingHero)
            return ([.. candidateUsernames], [], false);

        HashSet<int> chosenIdx = matched.Values.Select(v => v.AccountIndex).ToHashSet();
        if (chosenIdx.Count < slotCount)
        {
            foreach (int idx in Enumerable.Range(0, candidates.Count)
                .Where(i => !chosenIdx.Contains(i))
                .OrderByDescending(i => pinnedSet.Contains(candidates[i].Username) ? 1 : 0)
                .ThenByDescending(i => !string.IsNullOrWhiteSpace(preferredLeaderUsername)
                    && string.Equals(candidates[i].Username, preferredLeaderUsername.Trim(), StringComparison.OrdinalIgnoreCase) ? 1 : 0)
                .ThenByDescending(i => candidates[i].OwnedClasses.Count)
                .ThenByDescending(i => candidates[i].Level))
            {
                chosenIdx.Add(idx);
                if (chosenIdx.Count >= slotCount)
                    break;
            }
        }

        List<string> selectedUsers = chosenIdx
            .OrderBy(i => !string.IsNullOrWhiteSpace(preferredLeaderUsername)
                && string.Equals(candidates[i].Username, preferredLeaderUsername.Trim(), StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ThenBy(i => pinnedSet.Contains(candidates[i].Username) ? 0 : 1)
            .ThenBy(i => i)
            .Select(i => candidates[i].Username)
            .ToList();

        HashSet<string> selectedSet = new(selectedUsers, StringComparer.OrdinalIgnoreCase);
        List<string> parkedUsers = candidateUsernames.Where(u => !selectedSet.Contains(u)).ToList();
        return (selectedUsers, parkedUsers, allOwned);
    }

    public static (List<ArmyMemberTelemetry> SelectedSquad, List<ArmyRoleAssignment> Assignments, string ScriptFullPath, List<(ArmyMemberTelemetry Member, string ClassName, string FarmFullPath)> MissingHeroJobs)
        PrepareUltraPresetForSquad(
            string presetId,
            List<ArmyMemberTelemetry> squadMembers,
            List<AccountVaultSnapshot> snapshots,
            string? preferredLeaderUsername = null,
            bool strictMetaClasses = true,
            IReadOnlyCollection<string>? pinnedUsernames = null,
            bool writeCfg = true)
    {
        ManagerUltraPresetSpec spec = UltraPresets.FirstOrDefault(p => string.Equals(p.Id, presetId, StringComparison.OrdinalIgnoreCase))
            ?? UltraPresets[0];

        Dictionary<string, AccountVaultSnapshot> snapByUser = snapshots
            .GroupBy(s => s.Username, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.LastUpdatedUtc).First(), StringComparer.OrdinalIgnoreCase);

        List<UltraCandidateAccount> candidates = [];
        foreach (ArmyMemberTelemetry m in squadMembers)
        {
            HashSet<string> owned = new(StringComparer.OrdinalIgnoreCase);
            int level = Math.Max(1, m.Level);
            if (!string.IsNullOrWhiteSpace(m.ClassName))
                owned.Add(NormalizeUltraClassName(m.ClassName));
            foreach (string k in m.OwnedKeyItems)
                owned.Add(NormalizeUltraClassName(k));

            if (snapByUser.TryGetValue(m.Username, out AccountVaultSnapshot? snap))
            {
                level = Math.Max(level, snap.Level);
                if (!string.IsNullOrWhiteSpace(snap.CurrentClass))
                    owned.Add(NormalizeUltraClassName(snap.CurrentClass));
                foreach (VaultItemEntry item in snap.Items)
                {
                    if (!string.IsNullOrWhiteSpace(item.Name))
                        owned.Add(NormalizeUltraClassName(item.Name));
                }
            }
            candidates.Add(new UltraCandidateAccount(m.Username, level, owned));
        }

        HashSet<string> pinnedSet = pinnedUsernames != null && pinnedUsernames.Count > 0
            ? new HashSet<string>(pinnedUsernames.Where(u => !string.IsNullOrWhiteSpace(u)).Select(u => u.Trim()), StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        int slotCount = Math.Min(4, spec.Roles.Length);
        var (matched, _) = SolveBestUniqueUltraAssignment(spec, candidates, preferredLeaderUsername, strictMetaClasses, pinnedSet);

        HashSet<int> usedAccIdx = matched.Values.Select(v => v.AccountIndex).ToHashSet();
        HashSet<string> usedFamilies = matched.Values
            .Select(v => CanonicalUltraClassFamily(v.ClassName))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        List<int> leftoverIdx = Enumerable.Range(0, squadMembers.Count)
            .Where(i => !usedAccIdx.Contains(i))
            .OrderByDescending(i => pinnedSet.Contains(squadMembers[i].Username) ? 1 : 0)
            .ThenByDescending(i => !string.IsNullOrWhiteSpace(preferredLeaderUsername)
                && string.Equals(squadMembers[i].Username, preferredLeaderUsername.Trim(), StringComparison.OrdinalIgnoreCase) ? 1 : 0)
            .ThenByDescending(i => candidates[i].OwnedClasses.Count)
            .ThenByDescending(i => candidates[i].Level)
            .ToList();

        int leftCursor = 0;
        List<ArmyRoleAssignment> assignments = [];
        List<ArmyMemberTelemetry> selectedSquad = [];
        List<(ArmyMemberTelemetry Member, string ClassName, string FarmFullPath)> missingJobs = [];

        for (int i = 0; i < slotCount; i++)
        {
            var baseRole = spec.Roles[i];
            int accIdx = -1;
            string chosenClass;

            if (matched.TryGetValue(i, out var hit))
            {
                accIdx = hit.AccountIndex;
                chosenClass = NormalizeUltraClassName(hit.ClassName);
            }
            else if (leftCursor < leftoverIdx.Count)
            {
                accIdx = leftoverIdx[leftCursor++];
                // Unfilled slot ALWAYS assigns the farmable F2P Meta Anchor (never a Calendar class!)
                chosenClass = strictMetaClasses
                    ? NormalizeUltraClassName(baseRole.DefaultClass)
                    : (spec.RoleFallbacks[i]
                        .Select(NormalizeUltraClassName)
                        .FirstOrDefault(c => !usedFamilies.Contains(CanonicalUltraClassFamily(c)))
                        ?? NormalizeUltraClassName(baseRole.DefaultClass));
                usedFamilies.Add(CanonicalUltraClassFamily(chosenClass));
            }
            else
            {
                continue;
            }

            ArmyMemberTelemetry member = squadMembers[accIdx];
            selectedSquad.Add(member);

            assignments.Add(new ArmyRoleAssignment
            {
                SlotIndex = i + 1,
                AccountUsername = member.Username,
                RoleName = baseRole.RoleName,
                ClassName = chosenClass,
                PotionOrScroll = baseRole.Potion,
                MinConsumableStock = 20,
                SkillMode = "Base"
            });

            if (!candidates[accIdx].OwnedClasses.Contains(chosenClass) && TryGetClassFarmScript(chosenClass, out string relFarm))
            {
                string fullFarm = Path.Combine(ClientFileSources.SkuaScriptsDIR, relFarm);
                if (File.Exists(fullFarm))
                    missingJobs.Add((member, chosenClass, fullFarm));
            }
        }

        // Order SelectedSquad so PreferredLeader (if inside the 4 selected accounts) is index 0
        if (!string.IsNullOrWhiteSpace(preferredLeaderUsername))
        {
            int leaderIdx = selectedSquad.FindIndex(m =>
                string.Equals(m.Username, preferredLeaderUsername.Trim(), StringComparison.OrdinalIgnoreCase));
            if (leaderIdx > 0)
            {
                ArmyMemberTelemetry leaderMember = selectedSquad[leaderIdx];
                selectedSquad.RemoveAt(leaderIdx);
                selectedSquad.Insert(0, leaderMember);
            }
        }

        if (writeCfg)
            WriteUltraCfg(spec, assignments);
        string scriptFull = Path.Combine(ClientFileSources.SkuaScriptsDIR, spec.ScriptPath);
        return (selectedSquad, assignments, scriptFull, missingJobs);
    }

    public static (List<ArmyMemberTelemetry> Wave2Squad, List<ArmyRoleAssignment> Wave2Assignments, string OptionsStorage, string ScriptFullPath, List<(ArmyMemberTelemetry Member, string ClassName, string FarmFullPath)> MissingHeroJobs)?
        BuildWave2UltraPlan(
            string presetId,
            List<ArmyMemberTelemetry> allMembers,
            List<ArmyMemberTelemetry> wave1Squad,
            List<AccountVaultSnapshot> snapshots,
            string? preferredLeaderUsername = null,
            bool strictMetaClasses = true,
            IReadOnlyCollection<string>? pinnedUsernames = null)
    {
        HashSet<string> wave1Set = wave1Squad
            .Select(m => m.Username)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        List<ArmyMemberTelemetry> parked = allMembers
            .Where(m => !wave1Set.Contains(m.Username))
            .ToList();

        if (parked.Count == 0)
            return null;

        ManagerUltraPresetSpec spec = UltraPresets.FirstOrDefault(p => string.Equals(p.Id, presetId, StringComparison.OrdinalIgnoreCase))
            ?? UltraPresets[0];

        // Wave 2 MUST include the parked 5th+ account(s) + core pinned accounts (revus, charisna) + strongest Wave-1 helper
        List<string> wave2Pinned = parked
            .Select(m => m.Username)
            .Concat(pinnedUsernames ?? [])
            .Where(u => !string.IsNullOrWhiteSpace(u))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(4)
            .ToList();

        var (w2Squad, w2Assignments, w2Script, w2Missing) = PrepareUltraPresetForSquad(
            presetId,
            allMembers,
            snapshots,
            preferredLeaderUsername,
            strictMetaClasses,
            wave2Pinned,
            writeCfg: false);

        return (w2Squad, w2Assignments, spec.OptionsStorage, w2Script, w2Missing);
    }

    private static void WriteUltraCfg(ManagerUltraPresetSpec spec, List<ArmyRoleAssignment> assignments)
    {
        string dir = Path.Combine(ClientFileSources.SkuaDIR, "options");
        Directory.CreateDirectory(dir);
        string cfgPath = Path.Combine(dir, $"{spec.OptionsStorage}.cfg");

        static string Norm(string cls) => NormalizeUltraClassName(cls);

        string C(int idx, string fallback) =>
            idx < assignments.Count && !string.IsNullOrWhiteSpace(assignments[idx].ClassName)
                ? Norm(assignments[idx].ClassName)
                : Norm(fallback);

        int armySize = Math.Clamp(assignments.Count, 1, 4);
        List<string> lines =
        [
            $"Options:ArmySize={armySize}",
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
                lines.Add($"Options:Class{i + 1}={cls},{r.AccountUsername.Trim()}");
        }

        switch (spec.Id.ToLowerInvariant())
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
            case "ultra_tyndarius":
                lines.Add($"Options:Ball1Taunter={C(1, "Verus DoomKnight")}");
                lines.Add($"Options:Ball2Killer={C(3, "King's Echo")}");
                lines.Add($"Options:TynTaunter1={C(0, "ArchPaladin")}");
                lines.Add($"Options:TynTaunter2={C(2, "Lord of Order")}");
                break;
            case "ultra_speaker":
                lines.Add($"Options:Taunter1={C(0, "Lord of Order")}");
                lines.Add($"Options:Taunter2={C(1, "StoneCrusher")}");
                lines.Add($"Options:Taunter3={C(2, "ArchPaladin")}");
                break;
            case "champion_drakath":
                lines.Add($"Options:a={C(0, "ArchPaladin")}");
                lines.Add($"Options:b={C(1, "Lord of Order")}");
                lines.Add($"Options:c={C(2, "StoneCrusher")}");
                lines.Add("Options:d=");
                lines.Add("Options:SoloTaunt=False");
                lines.Add("Options:HowManyTaunts=Three");
                lines.Add("Options:ThresholdBuffer=250000");
                break;
            case "ultra_dage":
                lines.Add($"Options:a={C(0, "ArchPaladin")}");
                lines.Add($"Options:b={C(1, "StoneCrusher")}");
                lines.Add($"Options:primaryDecayer={C(2, "Verus DoomKnight")}");
                lines.Add("Options:secondaryDecayer=");
                break;
            case "ultra_nulgath":
                lines.Add($"Options:a={C(0, "Lord of Order")}");
                lines.Add($"Options:b={C(1, "ArchPaladin")}");
                break;
            case "ultra_darkon":
                lines.Add($"Options:PrimaryTaunter={C(0, "Lord of Order")}");
                lines.Add($"Options:SecondaryTaunter={C(1, "Verus DoomKnight")}");
                break;
            case "ultra_drago":
                lines.Add($"Options:PrimaryTaunter={C(0, "ArchPaladin")}");
                lines.Add($"Options:SecondaryTaunter={C(1, "Verus DoomKnight")}");
                break;
            case "ultra_gramiel":
                lines.Add($"Options:LeftCrystalT1={C(0, "StoneCrusher")}");
                lines.Add($"Options:RightCrystalT1={C(1, "Lord of Order")}");
                lines.Add($"Options:LeftCrystalT2={C(2, "ArchPaladin")}");
                lines.Add($"Options:RightCrystalT2={C(3, "ArchFiend")}");
                break;
        }

        File.WriteAllLines(cfgPath, lines);
    }

    public static List<ManagerChapterInfo> DiscoverChaptersForMission(string relativeFolder, bool includeMember)
    {
        if (string.IsNullOrWhiteSpace(relativeFolder))
            return [];

        string root = Path.GetFullPath(ClientFileSources.SkuaScriptsDIR);
        string folderPath = Path.GetFullPath(Path.Combine(root, relativeFolder));
        if (!Directory.Exists(folderPath))
            return [];

        string questFile = File.Exists(ClientFileSources.SkuaQuestsFile)
            ? ClientFileSources.SkuaQuestsFile
            : Path.Combine(AppContext.BaseDirectory, "QuestData.json");

        if (KannaKiwekRustBridge.TryDiscoverChapters(root, relativeFolder, questFile, includeMember, out List<RustDiscoveredChapter> rustChapters))
        {
            return rustChapters
                .Select(c => new ManagerChapterInfo(c.Name, c.RelativeScriptPath, c.FullScriptPath, c.CheckSlot, c.CheckValue))
                .ToList();
        }

        Dictionary<int, (int Slot, int Value)> lookup = GetQuestLookup();

        // Always index Core*.cs methods across the whole folder (and Story subfolder) so wrapper scripts resolve quest slots
        Dictionary<string, (HashSet<int> Gates, HashSet<int> All)> coreMethodQuests = new(StringComparer.OrdinalIgnoreCase);
        foreach (string coreFile in Directory.GetFiles(folderPath, "Core*.cs", SearchOption.AllDirectories))
        {
            string coreContent;
            try { coreContent = File.ReadAllText(coreFile); }
            catch { continue; }

            MatchCollection decls = MethodDeclRegex().Matches(coreContent);
            for (int i = 0; i < decls.Count; i++)
            {
                string mName = decls[i].Groups[1].Value;
                if (string.Equals(mName, "ScriptMain", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(mName, "DoAll", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                int start = decls[i].Index;
                int end = (i + 1 < decls.Count) ? decls[i + 1].Index : coreContent.Length;
                string body = coreContent.Substring(start, end - start);
                var (gates, all) = ExtractQuestIdsAndGates(body);
                if (gates.Count > 0 || all.Count > 0)
                    coreMethodQuests[mName] = (gates, all);
            }
        }

        // If this event folder has a dedicated Story\ subfolder with runnable chapters (e.g. Seasonal\Frostvale\Story),
        // scope Play Party Semua Chapter to Story\ so root shops/class-farms/account-checkers are never mixed in.
        string scanPath = folderPath;
        string storySubDir = Path.Combine(folderPath, "Story");
        if (Directory.Exists(storySubDir))
        {
            bool hasStoryScripts = Directory.GetFiles(storySubDir, "*.cs", SearchOption.AllDirectories)
                .Any(f => !Path.GetFileName(f).StartsWith("Core", StringComparison.OrdinalIgnoreCase));
            if (hasStoryScripts)
                scanPath = storySubDir;
        }

        List<ManagerChapterInfo> entries = [];
        foreach (string f in Directory.GetFiles(scanPath, "*.cs", SearchOption.AllDirectories))
        {
            string name = Path.GetFileName(f);
            string rel = Path.GetRelativePath(root, f);
            if (IsChapterFileExcluded(name))
                continue;

            if (!includeMember && (rel.Contains("[mem]", StringComparison.OrdinalIgnoreCase)
                || rel.Contains("[member]", StringComparison.OrdinalIgnoreCase)
                || rel.Contains("[upholder]", StringComparison.OrdinalIgnoreCase)
                || rel.Contains("(mem)", StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            string content;
            try { content = File.ReadAllText(f); }
            catch { continue; }

            // Strictly block multi-account switchers / reloggers (e.g. CheckForDonatedACs / CoreArmyLite)
            if (IsUnsafeMultiAccountScript(content))
                continue;

            var (gateIds, qIds) = ExtractQuestIdsAndGates(content);
            foreach (Match mc in MemberCallRegex().Matches(content))
            {
                string called = mc.Groups[1].Value;
                if (coreMethodQuests.TryGetValue(called, out var coreData))
                {
                    foreach (int g in coreData.Gates)
                        gateIds.Add(g);
                    foreach (int q in coreData.All)
                        qIds.Add(q);
                }
            }

            int bestSlot = 0;
            int bestVal = 0;

            var gateGroup = gateIds
                .Where(lookup.ContainsKey)
                .Select(q => lookup[q])
                .GroupBy(x => x.Slot)
                .OrderByDescending(g => g.Count())
                .ThenByDescending(g => g.Max(x => x.Value))
                .FirstOrDefault();

            var bestGroup = gateGroup ?? qIds
                .Where(lookup.ContainsKey)
                .Select(q => lookup[q])
                .GroupBy(x => x.Slot)
                .OrderByDescending(g => g.Count())
                .ThenByDescending(g => g.Max(x => x.Value))
                .FirstOrDefault();

            if (bestGroup != null)
            {
                bestSlot = bestGroup.Key;
                bestVal = bestGroup.Max(x => x.Value);
            }

            entries.Add(new ManagerChapterInfo(Path.GetFileNameWithoutExtension(name), rel, f, bestSlot, bestVal));
        }

        return entries
            .OrderBy(e => NaturalSortKey(Path.GetDirectoryName(e.RelativeScriptPath) ?? string.Empty))
            .ThenBy(e => NaturalSortKey(e.Name))
            .ToList();
    }

    private static (HashSet<int> Gates, HashSet<int> All) ExtractQuestIdsAndGates(string text)
    {
        HashSet<int> gates = [];
        HashSet<int> all = [];

        foreach (Match m in CompletionGateRegex().Matches(text))
        {
            if (int.TryParse(m.Groups[1].Value, out int q))
            {
                gates.Add(q);
                all.Add(q);
            }
        }
        foreach (Match m in PrimaryQuestRegex().Matches(text))
        {
            if (int.TryParse(m.Groups[1].Value, out int q))
                all.Add(q);
        }
        foreach (Match m in SecondaryQuestRegex().Matches(text))
        {
            if (int.TryParse(m.Groups[1].Value, out int q))
                all.Add(q);
        }

        return (gates, all);
    }

    private static bool IsChapterFileExcluded(string fileName)
    {
        return fileName.StartsWith("Core", StringComparison.OrdinalIgnoreCase)
            || fileName.EndsWith("Template.cs", StringComparison.OrdinalIgnoreCase)
            || fileName.EndsWith("Shop.cs", StringComparison.OrdinalIgnoreCase)
            || fileName.EndsWith("Shops.cs", StringComparison.OrdinalIgnoreCase)
            || fileName.EndsWith("Badges.cs", StringComparison.OrdinalIgnoreCase)
            || fileName.Contains("Merge", StringComparison.OrdinalIgnoreCase)
            || fileName.Contains("[Place Holder]", StringComparison.OrdinalIgnoreCase)
            || string.Equals(fileName, "CheckForDonatedACs.cs", StringComparison.OrdinalIgnoreCase)
            || fileName.StartsWith("00DoAll", StringComparison.OrdinalIgnoreCase)
            || fileName.StartsWith("0DoAll", StringComparison.OrdinalIgnoreCase)
            || fileName.StartsWith("00Complete", StringComparison.OrdinalIgnoreCase)
            || fileName.StartsWith("0Complete", StringComparison.OrdinalIgnoreCase)
            || fileName.StartsWith("0All", StringComparison.OrdinalIgnoreCase)
            || fileName.StartsWith("All", StringComparison.OrdinalIgnoreCase)
            || fileName.StartsWith("00Seven", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsUnsafeMultiAccountScript(string content)
    {
        return content.Contains("CoreArmyLite", StringComparison.OrdinalIgnoreCase)
            || content.Contains("doForAllAccountDetails", StringComparison.OrdinalIgnoreCase);
    }

    private static string NaturalSortKey(string input)
        => SortNumberRegex().Replace(input ?? string.Empty, m => m.Value.PadLeft(6, '0')).ToLowerInvariant();

    private static Dictionary<int, (int Slot, int Value)> GetQuestLookup()
    {
        lock (_questLookupLock)
        {
            if (_questLookup is { Count: > 0 })
                return _questLookup;

            Dictionary<int, (int Slot, int Value)> dict = new();
            string[] candidates =
            [
                ClientFileSources.SkuaQuestsFile,
                Path.Combine(AppContext.BaseDirectory, "QuestData.json")
            ];

            foreach (string path in candidates)
            {
                if (!File.Exists(path))
                    continue;
                try
                {
                    using FileStream fs = File.OpenRead(path);
                    using JsonDocument doc = JsonDocument.Parse(fs);
                    if (doc.RootElement.ValueKind != JsonValueKind.Array)
                        continue;

                    foreach (JsonElement el in doc.RootElement.EnumerateArray())
                    {
                        int id = el.TryGetProperty("ID", out var idP) && idP.TryGetInt32(out int pid) ? pid : 0;
                        int slot = el.TryGetProperty("Slot", out var slP) && slP.TryGetInt32(out int psl) ? psl : 0;
                        int val = el.TryGetProperty("Value", out var vlP) && vlP.TryGetInt32(out int pvl) ? pvl : 0;
                        if (id > 0 && slot > 0 && val > 0)
                            dict[id] = (slot, val);
                    }

                    if (dict.Count > 0)
                        break;
                }
                catch { }
            }

            if (dict.Count > 0)
                _questLookup = dict;
            return dict;
        }
    }

    private static void SendEnvelope(string path, string action, Dictionary<string, string>? parameters)
    {
        WithLock(() =>
        {
            Directory.CreateDirectory(LiveDir);
            ArmyCommandQueue queue = ReadCommandQueue(path);
            long nextSeq = queue.LastSeq + 1;
            queue.LastSeq = nextSeq;
            queue.Commands.Add(new ArmyCommandEnvelope
            {
                Seq = nextSeq,
                CreatedUtc = DateTime.UtcNow,
                Action = action,
                Params = parameters != null
                    ? new Dictionary<string, string>(parameters, StringComparer.OrdinalIgnoreCase)
                    : new(StringComparer.OrdinalIgnoreCase)
            });
            if (queue.Commands.Count > 16)
                queue.Commands = queue.Commands.Skip(queue.Commands.Count - 16).ToList();
            WriteJsonAtomic(path, queue);
        });
    }

    private static ArmyCommandQueue ReadCommandQueue(string path)
    {
        ArmyCommandQueue? q = ReadJson<ArmyCommandQueue>(path);
        if (q != null && (q.LastSeq > 0 || q.Commands.Count > 0))
            return q;

        ArmyCommandEnvelope? legacy = ReadJson<ArmyCommandEnvelope>(path);
        if (legacy != null && legacy.Seq > 0)
            return new ArmyCommandQueue { LastSeq = legacy.Seq, Commands = [legacy] };

        return new ArmyCommandQueue();
    }

    private static T? ReadJson<T>(string path) where T : class
    {
        try
        {
            if (!File.Exists(path))
                return null;
            using FileStream fs = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return JsonSerializer.Deserialize<T>(fs, _jsonOptions);
        }
        catch
        {
            return null;
        }
    }

    private static void WriteJsonAtomic<T>(string targetPath, T payload)
    {
        try
        {
            string tmp = $"{targetPath}.{Environment.ProcessId}.{Guid.NewGuid():N}.tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(payload, _jsonOptions));
            File.Move(tmp, targetPath, overwrite: true);
        }
        catch { }
    }

    private static T WithLock<T>(Func<T> action)
    {
        bool acquired = false;
        try { acquired = _configMutex.WaitOne(1500); }
        catch (AbandonedMutexException) { acquired = true; }

        try { return action(); }
        finally
        {
            if (acquired)
            {
                try { _configMutex.ReleaseMutex(); } catch { }
            }
        }
    }

    private static void WithLock(Action action) => WithLock(() => { action(); return true; });

    private static readonly string[] _farmClassPriority =
    [
        "Legion Revenant", "ArchMage", "Arcana Invoker", "Dragon of Time", "Blaze Binder",
        "King's Echo", "Vampire Lord", "Evolved Shaman", "Shaman", "ShadowScythe General",
        "Eternal Inversionist", "Dark Lord", "Scarlet Sorceress", "Chaos Slayer Mystic",
        "Master Ranger", "ArchPaladin", "Blood Sorceress", "Royal BattleMage", "Mage"
    ];

    private static readonly string[] _soloClassPriority =
    [
        "Void Highlord", "Chaos Avenger", "King's Echo", "Verus DoomKnight",
        "ShadowWeaver of Time", "Legion Revenant", "LightCaster", "Dragon of Time",
        "ArchPaladin", "Legion DoomKnight", "Cryomancer", "Glacial Berserker",
        "StoneCrusher", "Yami no Ronin", "Lord of Order", "Lord Of Order"
    ];

    private static readonly string[] _dodgeClassPriority =
    [
        "Yami no Ronin", "ShadowWeaver of Time", "Horc Evader", "Great Thief",
        "TimeKeeper", "TimeKiller", "SwordMaster", "Rogue"
    ];

    public static int EnsurePartyRoomNumber(ArmySharedConfig cfg)
    {
        if (cfg.PrivatePartyRoomNumber < 1000 || cfg.PrivatePartyRoomNumber > 999999)
            cfg.PrivatePartyRoomNumber = Random.Shared.Next(10000, 99999);
        return cfg.PrivatePartyRoomNumber;
    }

    public static int GenerateRandomPartyRoomNumber() => Random.Shared.Next(10000, 99999);

    /// <summary>
    /// Synchronizes CBO_Storage(&lt;username&gt;).txt for every squad account before launching or dispatching scripts.
    /// Guarantees Private Party Room + optimal owned Farm/Solo/Boss/Dodge classes (with Party Synergy)
    /// take effect immediately even on already-open tabs!
    /// </summary>
    public static int SyncPartyAndPreQuestCboForSquad(IReadOnlyList<string> usernames, ArmySharedConfig cfg)
    {
        if (usernames == null || usernames.Count == 0)
            return 0;

        int roomNr = EnsurePartyRoomNumber(cfg);
        List<AccountVaultSnapshot> vaults = ReadVaultSnapshots();
        Dictionary<string, AccountVaultSnapshot> vaultByUser = vaults
            .GroupBy(v => v.Username, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        int updated = 0;
        int partySize = usernames.Count;
        Directory.CreateDirectory(ClientFileSources.SkuaOptionsDIR);

        for (int idx = 0; idx < usernames.Count; idx++)
        {
            string username = (usernames[idx] ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(username))
                continue;

            string? farmClass = null;
            string? soloClass = null;
            string? dodgeClass = null;

            if (cfg.AutoClassEnhanceBeforeQuest && vaultByUser.TryGetValue(username, out AccountVaultSnapshot? snap))
            {
                List<VaultItemEntry> ownedClasses = snap.Items
                    .Where(i => string.Equals(i.Category, "Class", StringComparison.OrdinalIgnoreCase)
                                && (!i.Upgrade || snap.IsMember))
                    .ToList();

                farmClass = PickBestVaultClass(ownedClasses, _farmClassPriority);
                soloClass = PickSynergyVaultSoloClass(ownedClasses, cfg.PartySynergyClassesEnabled, partySize, idx)
                            ?? PickBestVaultClass(ownedClasses, _soloClassPriority)
                            ?? farmClass;
                farmClass ??= soloClass;
                dodgeClass = PickBestVaultClass(ownedClasses, _dodgeClassPriority) ?? soloClass;
            }

            try
            {
                string path = Path.Combine(ClientFileSources.SkuaOptionsDIR, $"CBO_Storage({username.ToLowerInvariant()}).txt");
                List<string> lines = File.Exists(path)
                    ? File.ReadAllLines(path).ToList()
                    :
                    [
                        "SoloClassSelect: Generic",
                        "SoloEquipCheck: False",
                        "SoloModeSelect: Base",
                        "FarmClassSelect: Generic",
                        "FarmEquipCheck: False",
                        "FarmModeSelect: Base",
                        "DodgeClassSelect: Generic",
                        "DodgeEquipCheck: False",
                        "DodgeModeSelect: Base",
                        "BossClassSelect: Generic",
                        "BossEquipCheck: False",
                        "BossModeSelect: Base",
                        "PrivateRooms: True",
                        "PublicDifficult: True",
                        "BankMiscAC: True",
                        "LoggerInChat: True",
                        "MessageBoxCheck: False",
                        "RestCheck: False",
                        "DisableAutoEnhance: False",
                        "DisableBestGear: False",
                        "AntiLag: True",
                        "IncognitoMode: False",
                        $"PrivateRoomNr: {roomNr}",
                        "ActionDelayNr: 700",
                        "ExitCombatNr: 1600",
                        "HuntDelayNr: 100",
                        "QuestTriesNr: 20",
                        "QuestMaxNr: 150",
                        "StopLocationSelect: None",
                        "doGoldBoost: False",
                        "doClassBoost: False",
                        "doRepBoost: False",
                        "doExpBoost: False"
                    ];

                string? GetKey(string key)
                {
                    string prefix = key + ":";
                    int lineIdx = lines.FindIndex(l => l.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
                    return lineIdx >= 0 ? lines[lineIdx][prefix.Length..].Trim() : null;
                }

                void SetKey(string key, string value)
                {
                    string prefix = key + ":";
                    int lineIdx = lines.FindIndex(l => l.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
                    string formatted = $"{key}: {value}";
                    if (lineIdx >= 0)
                        lines[lineIdx] = formatted;
                    else
                        lines.Add(formatted);
                }

                string? prevSoloClass = GetKey("SoloClassSelect");
                string? prevSoloMode = GetKey("SoloModeSelect");
                string? prevFarmClass = GetKey("FarmClassSelect");
                string? prevFarmMode = GetKey("FarmModeSelect");
                string? prevBossClass = GetKey("BossClassSelect");
                string? prevBossMode = GetKey("BossModeSelect");
                string? prevDodgeClass = GetKey("DodgeClassSelect");
                string? prevDodgeMode = GetKey("DodgeModeSelect");

                SetKey("PrivateRooms", cfg.PrivatePartyRoomEnabled ? "True" : "False");
                SetKey("PrivateRoomNr", cfg.PrivatePartyRoomEnabled ? roomNr.ToString() : "0");
                SetKey("DisableAutoEnhance", "False");
                SetKey("AntiLag", cfg.PartyAntiLagEnabled ? "True" : "False");
                SetKey("doGoldBoost", cfg.PartyAutoBoostsEnabled ? "True" : "False");
                SetKey("doClassBoost", cfg.PartyAutoBoostsEnabled ? "True" : "False");
                SetKey("doRepBoost", cfg.PartyAutoBoostsEnabled ? "True" : "False");
                SetKey("doExpBoost", cfg.PartyAutoBoostsEnabled ? "True" : "False");

                if (!string.IsNullOrWhiteSpace(soloClass))
                {
                    SetKey("SoloClassSelect", soloClass);
                    SetKey("SoloModeSelect", ResolveOptimalSkillMode(soloClass, "Solo", prevSoloClass, prevSoloMode));
                    SetKey("BossClassSelect", soloClass);
                    SetKey("BossModeSelect", ResolveOptimalSkillMode(soloClass, "Boss", prevBossClass, prevBossMode));
                }
                if (!string.IsNullOrWhiteSpace(farmClass))
                {
                    SetKey("FarmClassSelect", farmClass);
                    SetKey("FarmModeSelect", ResolveOptimalSkillMode(farmClass, "Farm", prevFarmClass, prevFarmMode));
                }
                if (!string.IsNullOrWhiteSpace(dodgeClass))
                {
                    SetKey("DodgeClassSelect", dodgeClass);
                    SetKey("DodgeModeSelect", ResolveOptimalSkillMode(dodgeClass, "Dodge", prevDodgeClass, prevDodgeMode));
                }

                string tmp = $"{path}.{Environment.ProcessId}.tmp";
                File.WriteAllLines(tmp, lines);
                File.Move(tmp, path, overwrite: true);
                updated++;
            }
            catch { }
        }

        return updated;
    }

    private static string? PickBestVaultClass(List<VaultItemEntry> ownedClasses, string[] priorityList)
    {
        if (ownedClasses.Count == 0)
            return null;

        foreach (int minCp in new[] { 302500, 3600, 0 })
        {
            foreach (string candidate in priorityList)
            {
                VaultItemEntry? match = ownedClasses.FirstOrDefault(c =>
                    string.Equals(c.Name, candidate, StringComparison.OrdinalIgnoreCase) && c.Quantity >= minCp);
                if (match != null)
                    return match.Name;
            }
        }

        return ownedClasses.OrderByDescending(c => c.Quantity).FirstOrDefault()?.Name;
    }

    private static string? PickSynergyVaultSoloClass(List<VaultItemEntry> ownedClasses, bool synergyEnabled, int partySize, int slotIndex)
    {
        if (!synergyEnabled || partySize < 3)
            return null;

        if (slotIndex == 1)
            return PickBestVaultClass(ownedClasses, ["Lord of Order", "Lord Of Order", "StoneCrusher", "ArchPaladin"]);
        if (slotIndex == 2 && partySize >= 4)
            return PickBestVaultClass(ownedClasses, ["ArchPaladin", "StoneCrusher", "Verus DoomKnight", "Lord of Order", "Lord Of Order"]);

        return null;
    }

    private static Dictionary<string, List<string>> GetAdvancedSkillModes()
    {
        lock (_advancedSkillModesLock)
        {
            if (_advancedSkillModes is { Count: > 0 })
                return _advancedSkillModes;

            Dictionary<string, List<string>> map = new(StringComparer.OrdinalIgnoreCase);
            string[] candidates =
            [
                Path.Combine(ClientFileSources.SkuaDIR, "AdvancedSkills.json"),
                Path.Combine(AppContext.BaseDirectory, "AdvancedSkills.json")
            ];

            foreach (string path in candidates)
            {
                if (!File.Exists(path))
                    continue;
                try
                {
                    using FileStream fs = File.OpenRead(path);
                    using JsonDocument doc = JsonDocument.Parse(fs);
                    if (doc.RootElement.ValueKind != JsonValueKind.Object)
                        continue;

                    foreach (JsonProperty clsProp in doc.RootElement.EnumerateObject())
                    {
                        if (clsProp.Value.ValueKind != JsonValueKind.Object)
                            continue;
                        List<string> modes = [];
                        foreach (JsonProperty modeProp in clsProp.Value.EnumerateObject())
                        {
                            if (!string.IsNullOrWhiteSpace(modeProp.Name))
                                modes.Add(modeProp.Name);
                        }
                        if (modes.Count > 0)
                            map[clsProp.Name] = modes;
                    }

                    if (map.Count > 0)
                        break;
                }
                catch { }
            }

            if (map.Count > 0)
                _advancedSkillModes = map;
            return map;
        }
    }

    private static string ResolveOptimalSkillMode(string className, string role, string? existingClass = null, string? existingMode = null)
    {
        static string EnsureValidCboMode(string? candidate)
            => !string.IsNullOrWhiteSpace(candidate)
               && Enum.TryParse<Skua.Core.Models.Skills.ClassUseMode>(candidate.Trim(), ignoreCase: true, out var parsed)
                ? parsed.ToString()
                : "Base";

        Dictionary<string, List<string>> allModes = GetAdvancedSkillModes();
        allModes.TryGetValue(className, out List<string>? modes);
        if ((modes == null || modes.Count == 0) && string.Equals(className, "Lord Of Order", StringComparison.OrdinalIgnoreCase))
            allModes.TryGetValue("Lord of Order", out modes);

        if (!string.IsNullOrWhiteSpace(existingClass)
            && !string.IsNullOrWhiteSpace(existingMode)
            && string.Equals(className, existingClass, StringComparison.OrdinalIgnoreCase))
        {
            if (modes == null || modes.Count == 0)
                return EnsureValidCboMode(existingMode);
            string? preserved = modes.FirstOrDefault(m => string.Equals(m, existingMode, StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrWhiteSpace(preserved))
                return EnsureValidCboMode(preserved);
        }

        if (modes == null || modes.Count == 0)
            return "Base";

        string[] prefs = role switch
        {
            "Farm" => ["Farm", "Atk", "Base"],
            "Dodge" => ["Dodge", "Def", "Solo", "Base"],
            _ => ["Solo", "Atk", "Base"]
        };

        foreach (string p in prefs)
        {
            string? hit = modes.FirstOrDefault(m => string.Equals(m, p, StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrWhiteSpace(hit))
                return EnsureValidCboMode(hit);
        }

        return EnsureValidCboMode(modes[0]);
    }
}
