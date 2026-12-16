using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
using Skua.Core.Interfaces;
using Skua.Core.Interfaces.Services;
using Skua.Core.Messaging;
using Skua.Core.Models;
using Skua.Core.Models.Items;
using Skua.Core.Models.Monsters;
using Skua.Core.Models.Native;
using Skua.Core.Models.Shops;

namespace Skua.Core.Services;

/// <summary>
/// Cross-process Army Coordinator providing live per-tab telemetry, private room guard,
/// ready-check barriers, role/comp equipping, shared goal support mode, and group wipe/stall recovery.
/// </summary>
public sealed class ArmyCoordinatorService : IArmyCoordinatorService
{
    private static readonly JsonSerializerOptions _jsonOptions = new() { WriteIndented = false };
    private static readonly TimeSpan StaleThreshold = TimeSpan.FromSeconds(75);
    private static readonly TimeSpan CommandExpiry = TimeSpan.FromSeconds(30);

    private static readonly HashSet<string> PrepSafeMaps = new(StringComparer.OrdinalIgnoreCase)
    {
        "alchemyacademy", "spellcraft", "forge", "museum", "battleon", "yulgar", "house", "classhalla", "classhallb", "classhallc"
    };

    private static readonly HashSet<string> UltraFourManMaps = new(StringComparer.OrdinalIgnoreCase)
    {
        "ultraezrajal", "ultrawarden", "ultraengineer", "ultratyndarius",
        "championdrakath", "ultradage", "ultranulgath", "ultradarkon",
        "ultradrago", "ultraspeaker", "ultragramiel", "astralshrine", "flameusurper"
    };

    private static bool IsUltraScriptPath(string? scriptPath)
    {
        if (string.IsNullOrWhiteSpace(scriptPath))
            return false;
        if (scriptPath.Contains(@"\Ultrasv2\", StringComparison.OrdinalIgnoreCase)
            || scriptPath.Contains("/Ultrasv2/", StringComparison.OrdinalIgnoreCase)
            || scriptPath.Contains(@"\Ultrasv3\", StringComparison.OrdinalIgnoreCase)
            || scriptPath.Contains("/Ultrasv3/", StringComparison.OrdinalIgnoreCase))
            return true;
        string file = Path.GetFileName(scriptPath);
        return file.StartsWith("Ultra", StringComparison.OrdinalIgnoreCase)
            || file.StartsWith("ChampionDrakath", StringComparison.OrdinalIgnoreCase);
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

    private static readonly string[] TrackedConsumableNames =
    [
        "Scroll of Enrage",
        "Potent Malevolence Elixir",
        "Potent Battle Elixir",
        "Potent Honor Potion",
        "Fate Tonic",
        "Sage Tonic",
        "Felicitous Philtre",
        "Scroll of Life Steal",
        // Live Roadmap & TempInv farm reagents (synced over Zero-Disk Rust SHM)
        "Exalted Node",
        "Exalted Relic Piece",
        "Exalted Artillery Shard",
        "Exalted Forgemetal",
        "Ezrajal Insignia",
        "Warden Insignia",
        "Engineer Insignia",
        "Champion Drakath Insignia",
        "Roentgenium of Nulgath",
        "Elders' Blood",
        "Tainted Gem",
        "Dark Crystal Shard",
        "Diamond of Nulgath",
        "Totem of Nulgath",
        "Gem of Nulgath",
        "Blood Gem of the Archfiend",
        "Exalted Crown",
        "Spellscroll",
        "Conquest Wreath",
        "Legion Token",
        "Fragment of the Queen",
        "Fragment of Mount Doomskull",
        "Void Aura"
    ];

    private static readonly int[] BuiltInTrackedSlots =
    [
        10, 21, 25, 278, 283, 327, 400, 412, 468, 472, 488, 544
    ];

    private static readonly string[] BuiltInTrackedItems =
    [
        "Void Highlord",
        "Legion Revenant",
        "Lord of Order",
        "ArchPaladin",
        "Chaos Avenger",
        "Dragon of Time",
        "Verus DoomKnight",
        "StoneCrusher",
        "Infinity Titan",
        "King's Echo",
        "ArchFiend",
        "LightCaster",
        "Chrono ShadowHunter",
        "Chrono ShadowSlayer",
        "Quantum Chronomancer",
        "Continuum Chronomancer",
        "Obsidian Paladin Chronomancer",
        "Paladin Chronomancer",
        "Interstellar Knight",
        "Infinity Knight",
        "ShadowWeaver of Time",
        "ShadowStalker of Time",
        "ShadowWalker of Time",
        "Phantom Chronomancer",
        "Phantasm Chronomancer",
        "Legion DoomKnight",
        "ShadowScythe General",
        "Scarlet Sorceress",
        "ArchMage",
        "Arcana Invoker",
        "Blaze Binder",
        "Shaman",
        "Frostval Barbarian",
        "Vampire Lord",
        "Dark Lord",
        "Cryomancer",
        "Dual Necrotic Sword of Doom",
        "Necrotic Sword of Doom",
        "Exalted Apotheosis",
        "Apostate Alpha",
        "Thaumaturgus Alpha",
        "Apostate Omega",
        "Thaumaturgus Omega",
        "Apostate Ultima",
        "Thaumaturgus Ultima",
        "Exalted Penultima",
        "Exalted Unity",
        "Void Crystal A",
        "Void Crystal B",
        "Sin of the Abyss",
        "Hollowborn Oblivion Blade",
        "Necrotic Blade of the Underworld",
        "Empowered Blade of Chaos",
        "Burning Blade of Abezeth",
        "Burning Blade",
        "ArchFiend DoomLord",
        "Radiant Goddess of War",
        "Armor of Awe",
        "Polly Roger",
        "Cape of Awe",
        "Blinding Light of Destiny",
        "Sepulchure's DoomKnight Armor",
        "Awescended"
    ];

    private static readonly string[] F2pBoostWeapons =
    [
        "Dual Necrotic Sword of Doom",
        "Necrotic Sword of Doom",
        "Exalted Apotheosis",
        "Apostate Alpha",
        "Thaumaturgus Alpha",
        "Apostate Omega",
        "Thaumaturgus Omega",
        "Apostate Ultima",
        "Thaumaturgus Ultima",
        "Exalted Penultima",
        "Exalted Unity",
        "Void Crystal A",
        "Void Crystal B",
        "Sin of the Abyss",
        "Hollowborn Oblivion Blade",
        "Necrotic Blade of the Underworld",
        "Empowered Blade of Chaos",
        "Burning Blade of Abezeth",
        "Burning Blade"
    ];

    private readonly Lazy<IScriptInterface> _lazyBot;
    private readonly Lazy<ILogService> _lazyLogger;
    private readonly object _lifecycleLock = new();
    private readonly Mutex _configMutex = new(false, @"Local\KannaKiwek.ArmyCoordinator.ConfigLock");
    private readonly Queue<DateTime> _recentDeathsUtc = new();
    private readonly Dictionary<int, DateTime> _relogCooldownByPid = new();
    private readonly Dictionary<int, int> _cachedSlotValues = new();
    private List<string> _cachedOwnedItems = [];
    private Dictionary<string, int> _cachedConsumables = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, int> _cachedBankQuantities = new(StringComparer.OrdinalIgnoreCase);
    private DateTime _ultraClassStageDispatchedUtc = DateTime.MinValue;
    private DateTime _ultraClassStageAllIdleSinceUtc = DateTime.MinValue;
    private DateTime _ultraWave1IdleSinceUtc = DateTime.MinValue;
    private DateTime _coordinatorVaultCacheUtc = DateTime.MinValue;
    private Dictionary<string, AccountVaultSnapshot> _coordinatorVaultCache = new(StringComparer.OrdinalIgnoreCase);

    private readonly SemaphoreSlim _commandGate = new(1, 1);
    private CancellationTokenSource? _cts;
    private CancellationTokenSource? _playlistCts;
    private Task? _loopTask;
    private bool _isRunning;
    private bool _partyListenerHooked;
    private volatile HashSet<string> _knownPeerUsernames = new(StringComparer.OrdinalIgnoreCase);
    private bool _partyOnSentThisSession;

    private long _lastBroadcastSeq;
    private long _lastTargetSeq;
    private int _tickCount;

    private string _lastActivitySignature = string.Empty;
    private DateTime _lastActivityUtc = DateTime.UtcNow;
    private bool _wasAlive = true;
    private DateTime _lastRoomGuardJoinUtc = DateTime.MinValue;
    private DateTime _lastDriftDetectedUtc = DateTime.MinValue;
    private DateTime _lastWipeResetUtc = DateTime.MinValue;
    private bool _supportModeActive;
    private bool _carryModeActive;
    private string _carryTargetUsername = string.Empty;
    private string _lastCarryTaskKey = string.Empty;
    private DateTime _carryActivatedUtc = DateTime.MinValue;
    private DateTime _lastCarryMoveUtc = DateTime.MinValue;
    private DateTime _carryAllIdleSinceUtc = DateTime.MinValue;
    private int _carryMoveInFlight;
    private DateTime _lastSupportMoveUtc = DateTime.MinValue;
    private int _supportMoveInFlight;
    private DateTime _stagedStepDispatchedUtc = DateTime.MinValue;
    private DateTime _stagedStepAllIdleSinceUtc = DateTime.MinValue;
    private DateTime _stagedParticipantsWaitSinceUtc = DateTime.MinValue;
    private bool _bankLoadedOnce;
    private string _lastCarryAssistLoggedKey = string.Empty;
    private bool _prunedBloatedSlotsThisSession;

    private volatile string _activeCommandActivity = string.Empty;
    private volatile bool _activeCommandBusy;
    private DateTime _activeCommandUpdatedUtc = DateTime.MinValue;
    private DateTime _lastServerMismatchUtc = DateTime.MinValue;
    private DateTime _lastServerSyncUtc = DateTime.MinValue;
    private int _serverSyncInFlight;
    private int _preQuestPrepInFlight;
    private string _lastPreQuestSignature = string.Empty;
    private DateTime _lastPreQuestCompletedUtc = DateTime.MinValue;
    private string? _cachedPreQuestFarmClass;
    private string? _cachedPreQuestSoloClass;
    private DateTime _lastPartyKeepAliveUtc = DateTime.MinValue;
    private DateTime _lastPartyPacketUtc = DateTime.MinValue;
    private DateTime _lastWrongPartyLeaveUtc = DateTime.MinValue;
    private DateTime _lastWrongPartyCheckUtc = DateTime.MinValue;
    private int _wrongPartyConfirmCount;
    private ArmyMemberTelemetry? _lastTelemetrySnapshot;
    private readonly object _partyStateLock = new();
    private readonly HashSet<string> _packetPartyMembers = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (DateTime LastInviteUtc, int Attempts)> _peerInviteHistory = new(StringComparer.OrdinalIgnoreCase);
    private DateTime _lastIdleFollowMoveUtc = DateTime.MinValue;
    private int _idleFollowMoveInFlight;

    private static readonly object _advancedSkillModesLock = new();
    private static Dictionary<string, List<string>>? _advancedSkillModes;

    private static readonly string[] FarmClassPriority =
    [
        "Legion Revenant", "ArchMage", "Arcana Invoker", "Dragon of Time", "Blaze Binder",
        "King's Echo", "Vampire Lord", "Evolved Shaman", "Shaman", "ShadowScythe General",
        "Eternal Inversionist", "Dark Lord", "Scarlet Sorceress", "Chaos Slayer Mystic",
        "Master Ranger", "ArchPaladin", "Blood Sorceress", "Royal BattleMage", "Mage"
    ];

    private static readonly string[] SoloClassPriority =
    [
        "Void Highlord", "Chaos Avenger", "King's Echo", "Verus DoomKnight",
        "ShadowWeaver of Time", "Legion Revenant", "LightCaster", "Dragon of Time",
        "ArchPaladin", "Legion DoomKnight", "Cryomancer", "Glacial Berserker",
        "StoneCrusher", "Yami no Ronin", "Lord of Order", "Lord Of Order"
    ];

    private static readonly string[] DodgeClassPriority =
    [
        "Yami no Ronin", "ShadowWeaver of Time", "Horc Evader", "Great Thief",
        "TimeKeeper", "TimeKiller", "SwordMaster", "Rogue"
    ];

    private static readonly HashSet<string> WizardArchetypeClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Legion Revenant", "ArchMage", "Blaze Binder", "LightCaster", "StoneCrusher",
        "Shaman", "Evolved Shaman", "Scarlet Sorceress", "Blood Sorceress", "Vampire Lord",
        "Dark Lord", "Cryomancer", "Dragon of Time", "Frostval Barbarian", "Frost SpiritReaver",
        "Oracle", "Mage", "Healer", "Necromancer", "Pyromancer", "Royal BattleMage", "Troll Spellsmith"
    };

    private static readonly HashSet<ItemCategory> WeaponCategories =
    [
        ItemCategory.Sword, ItemCategory.Axe, ItemCategory.Dagger, ItemCategory.Gun,
        ItemCategory.HandGun, ItemCategory.Rifle, ItemCategory.Bow, ItemCategory.Mace,
        ItemCategory.Gauntlet, ItemCategory.Polearm, ItemCategory.Staff, ItemCategory.Wand, ItemCategory.Whip
    ];

    public event Action? OpenArmyHubRequested;

    public ArmyCoordinatorService(Lazy<IScriptInterface> bot, Lazy<ILogService> logger)
    {
        _lazyBot = bot;
        _lazyLogger = logger;
    }

    private static string LiveDir => Path.Combine(ClientFileSources.SkuaDIR, "army_live");
    private static string ConfigPath => Path.Combine(LiveDir, "army_config.json");
    private static string ActivityLogPath => Path.Combine(LiveDir, "activity_log.json");
    private static string BroadcastCmdPath => Path.Combine(LiveDir, "cmd_all.json");
    private static string SelfPidPath => Path.Combine(LiveDir, $"pid_{Environment.ProcessId}.json");
    private static string TargetCmdPath(int pid) => Path.Combine(LiveDir, $"cmd_pid_{pid}.json");

    public void Start()
    {
        lock (_lifecycleLock)
        {
            if (_isRunning)
                return;

            Directory.CreateDirectory(LiveDir);
            _lastBroadcastSeq = KannaKiwekRustBridge.TryGetCommandSeq(0, out long bSeq)
                ? bSeq
                : ReadCommandQueueLatestSeq(BroadcastCmdPath);
            _lastTargetSeq = KannaKiwekRustBridge.TryGetCommandSeq(Environment.ProcessId, out long tSeq)
                ? tSeq
                : ReadCommandQueueLatestSeq(TargetCmdPath(Environment.ProcessId));
            _lastActivityUtc = DateTime.UtcNow;

            EnsurePartyAutoAcceptHooked();

            _isRunning = true;
            _cts = new CancellationTokenSource();
            _ = Task.Run(CleanupStaleRuntimeFiles);
            _loopTask = Task.Run(() => LoopAsync(_cts.Token));
        }
    }

    public static void CleanupStaleRuntimeFiles()
    {
        try
        {
            DateTime tmpCutoff = DateTime.UtcNow.AddMinutes(-5);
            if (Directory.Exists(LiveDir))
            {
                foreach (string file in Directory.EnumerateFiles(LiveDir))
                {
                    try
                    {
                        string name = Path.GetFileName(file);
                        if (name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase))
                        {
                            if (File.GetLastWriteTimeUtc(file) < tmpCutoff)
                                File.Delete(file);
                            continue;
                        }

                        int parsedPid = 0;
                        if (name.StartsWith("pid_", StringComparison.OrdinalIgnoreCase) && name.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                            int.TryParse(name.Substring(4, name.Length - 9), out parsedPid);
                        else if (name.StartsWith("cmd_pid_", StringComparison.OrdinalIgnoreCase) && name.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                            int.TryParse(name.Substring(8, name.Length - 13), out parsedPid);

                        if (parsedPid > 0 && parsedPid != Environment.ProcessId && !IsOsProcessAlive(parsedPid))
                            File.Delete(file);
                    }
                    catch { }
                }
            }

            string tabsDir = Path.Combine(Path.GetTempPath(), "VibeSkuaTabs");
            if (Directory.Exists(tabsDir))
            {
                foreach (string file in Directory.EnumerateFiles(tabsDir))
                {
                    try
                    {
                        string name = Path.GetFileName(file);
                        if (name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase))
                        {
                            if (File.GetLastWriteTimeUtc(file) < tmpCutoff)
                                File.Delete(file);
                            continue;
                        }

                        int dotIdx = name.IndexOf('.');
                        if (dotIdx > 0 && int.TryParse(name[..dotIdx], out int pid) && pid > 0 && pid != Environment.ProcessId && !IsOsProcessAlive(pid))
                            File.Delete(file);
                    }
                    catch { }
                }
            }
        }
        catch { }
    }

    private static bool IsOsProcessAlive(int pid)
    {
        try
        {
            using Process p = Process.GetProcessById(pid);
            return !p.HasExited;
        }
        catch
        {
            return false;
        }
    }

    public void Stop()
    {
        CancellationTokenSource? cts;
        lock (_lifecycleLock)
        {
            if (!_isRunning)
                return;
            _isRunning = false;
            cts = _cts;
            _cts = null;
        }

        try { StrongReferenceMessenger.Default.UnregisterAll(this, (int)MessageChannels.GameEvents); } catch { }
        _partyListenerHooked = false;
        CancelActivePlaylist();
        try { cts?.Cancel(); } catch { }
        try { cts?.Dispose(); } catch { }
        KannaKiwekRustBridge.TryRemoveTelemetry(Environment.ProcessId);
        try { if (File.Exists(SelfPidPath)) File.Delete(SelfPidPath); } catch { }
        try { if (File.Exists(TargetCmdPath(Environment.ProcessId))) File.Delete(TargetCmdPath(Environment.ProcessId)); } catch { }
    }

    private void CancelActivePlaylist()
    {
        CancellationTokenSource? prev = Interlocked.Exchange(ref _playlistCts, null);
        if (prev != null)
        {
            try { prev.Cancel(); } catch { }
            try { prev.Dispose(); } catch { }
        }
    }

    public List<ArmyMemberTelemetry> ReadLiveMembers()
    {
        List<ArmyMemberTelemetry> result = [];
        if (KannaKiwekRustBridge.TryReadLiveMembers(StaleThreshold, out List<ArmyMemberTelemetry> shmMembers))
        {
            result = shmMembers;
        }
        else
        {
            try
            {
                if (!Directory.Exists(LiveDir))
                    return result;

                DateTime cutoff = DateTime.UtcNow - StaleThreshold;
                foreach (string file in Directory.EnumerateFiles(LiveDir, "pid_*.json"))
                {
                    ArmyMemberTelemetry? entry = ReadJson<ArmyMemberTelemetry>(file);
                    if (entry == null)
                        continue;

                    if (entry.LastHeartbeatUtc < cutoff)
                    {
                        try { File.Delete(file); } catch { }
                        continue;
                    }

                    result.Add(entry);
                }
            }
            catch { }
        }

        _knownPeerUsernames = new HashSet<string>(
            result.Select(m => m.Username).Where(u => !string.IsNullOrWhiteSpace(u)),
            StringComparer.OrdinalIgnoreCase);

        string leaderUser = LoadConfig().LeaderUsername;
        return result
            .OrderByDescending(m => string.Equals(m.Username, leaderUser, StringComparison.OrdinalIgnoreCase))
            .ThenBy(m => m.Username, StringComparer.OrdinalIgnoreCase)
            .ThenBy(m => m.Pid)
            .ToList();
    }

    public ArmySharedConfig LoadConfig()
    {
        if (KannaKiwekRustBridge.TryLoadConfig(ConfigPath, out ArmySharedConfig shmCfg))
            return shmCfg;
        return WithConfigLock(() => ReadJson<ArmySharedConfig>(ConfigPath) ?? new ArmySharedConfig());
    }

    public void SaveConfig(ArmySharedConfig config)
    {
        KannaKiwekRustBridge.TrySaveConfig(config);
        WithConfigLock(() =>
        {
            Directory.CreateDirectory(LiveDir);
            WriteJsonAtomic(ConfigPath, config);
        });
    }

    public static void RecordIntentionalUserClose(
        IEnumerable<string>? usernames,
        IEnumerable<int>? pids,
        bool closedEntireHost)
    {
        try
        {
            using Mutex mutex = new(false, @"Local\KannaKiwek.ArmyCoordinator.ConfigLock");
            bool acquired = false;
            try
            {
                try { acquired = mutex.WaitOne(1500); }
                catch (AbandonedMutexException) { acquired = true; }

                ArmySharedConfig cfg = KannaKiwekRustBridge.TryLoadConfig(ConfigPath, out ArmySharedConfig shmCfg)
                    ? shmCfg
                    : (ReadJson<ArmySharedConfig>(ConfigPath) ?? new ArmySharedConfig());

                DateTime now = DateTime.UtcNow;
                if (closedEntireHost)
                    cfg.AllClientsClosedByUserUtc = now;

                cfg.IntentionallyClosedUsernamesUtc ??= new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
                cfg.IntentionallyClosedPids ??= new List<int>();

                if (usernames != null)
                {
                    foreach (string rawUser in usernames)
                    {
                        string u = (rawUser ?? string.Empty).Trim();
                        if (!string.IsNullOrWhiteSpace(u))
                            cfg.IntentionallyClosedUsernamesUtc[u] = now;
                    }
                }

                // Prune closed-username entries older than 30 minutes
                foreach (string staleKey in cfg.IntentionallyClosedUsernamesUtc
                    .Where(kv => (now - kv.Value).TotalMinutes > 30)
                    .Select(kv => kv.Key)
                    .ToList())
                {
                    cfg.IntentionallyClosedUsernamesUtc.Remove(staleKey);
                }

                if (pids != null)
                {
                    foreach (int pid in pids)
                    {
                        if (pid <= 0)
                            continue;
                        cfg.IntentionallyClosedPids.Remove(pid);
                        cfg.IntentionallyClosedPids.Add(pid);
                    }
                }

                if (cfg.IntentionallyClosedPids.Count > 32)
                    cfg.IntentionallyClosedPids = cfg.IntentionallyClosedPids.Skip(cfg.IntentionallyClosedPids.Count - 32).ToList();

                KannaKiwekRustBridge.TrySaveConfig(cfg);
                Directory.CreateDirectory(LiveDir);
                WriteJsonAtomic(ConfigPath, cfg);
            }
            finally
            {
                if (acquired)
                {
                    try { mutex.ReleaseMutex(); } catch { }
                }
            }
        }
        catch { }
    }

    public void SendBroadcastCommand(string action, Dictionary<string, string>? parameters = null)
    {
        if (KannaKiwekRustBridge.TrySendCommand(0, action, parameters))
            return;
        SendEnvelope(BroadcastCmdPath, action, parameters);
    }

    public void SendTargetedCommand(int targetPid, string action, Dictionary<string, string>? parameters = null)
    {
        if (KannaKiwekRustBridge.TrySendCommand(targetPid, action, parameters))
            return;
        SendEnvelope(TargetCmdPath(targetPid), action, parameters);
    }

    public int GeneratePrivateRoomNumber()
    {
        return Random.Shared.Next(10000, 99999);
    }

    public List<string> ReadActivityLog()
    {
        if (KannaKiwekRustBridge.TryReadActivityLogs(out List<string> shmLogs))
            return shmLogs;
        return WithConfigLock(() => ReadJson<List<string>>(ActivityLogPath) ?? new List<string>());
    }

    public void AppendActivityLog(string message)
    {
        if (string.IsNullOrWhiteSpace(message))
            return;

        string formatted = $"[{DateTime.Now:HH:mm:ss}] {message.Trim()}";
        if (KannaKiwekRustBridge.TryAppendActivityLog(formatted))
            return;

        WithConfigLock(() =>
        {
            Directory.CreateDirectory(LiveDir);
            List<string> list = ReadJson<List<string>>(ActivityLogPath) ?? new List<string>();
            list.Add(formatted);
            if (list.Count > 60)
                list = list.Skip(list.Count - 60).ToList();
            WriteJsonAtomic(ActivityLogPath, list);
        });
    }

    private void SetCommandActivity(string text)
    {
        _activeCommandActivity = text;
        _activeCommandUpdatedUtc = DateTime.UtcNow;
        _activeCommandBusy = !string.IsNullOrWhiteSpace(text);
    }

    private void ClearCommandActivity()
    {
        _activeCommandBusy = false;
        _activeCommandActivity = string.Empty;
        _activeCommandUpdatedUtc = DateTime.UtcNow;
    }

    private static string ResolveCurrentServerName(IScriptInterface bot)
    {
        try
        {
            string ip = bot.Player.ServerIP ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(ip))
            {
                var matched = bot.Servers.CachedServers?.FirstOrDefault(s => string.Equals(s.IP, ip, StringComparison.OrdinalIgnoreCase))
                    ?? bot.Servers.ServerList?.FirstOrDefault(s => string.Equals(s.IP, ip, StringComparison.OrdinalIgnoreCase));
                if (matched != null && !string.IsNullOrWhiteSpace(matched.Name))
                    return matched.Name.Trim();
            }

            return (bot.Servers.LastName ?? string.Empty).Trim();
        }
        catch
        {
            return string.Empty;
        }
    }

    private void SendEnvelope(string path, string action, Dictionary<string, string>? parameters)
    {
        WithConfigLock(() =>
        {
            Directory.CreateDirectory(LiveDir);
            ArmyCommandQueue queue = ReadCommandQueue(path);
            long nextSeq = queue.LastSeq + 1;
            ArmyCommandEnvelope envelope = new()
            {
                Seq = nextSeq,
                CreatedUtc = DateTime.UtcNow,
                Action = action,
                Params = parameters != null ? new Dictionary<string, string>(parameters, StringComparer.OrdinalIgnoreCase) : new(StringComparer.OrdinalIgnoreCase)
            };
            queue.LastSeq = nextSeq;
            queue.Commands.Add(envelope);
            if (queue.Commands.Count > 16)
                queue.Commands = queue.Commands.Skip(queue.Commands.Count - 16).ToList();
            WriteJsonAtomic(path, queue);
        });
    }

    private async Task LoopAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                Tick(token);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch
            {
                // Keep coordinator resilient across transient Flash/relogin states.
            }

            try
            {
                await Task.Delay(1500, token);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private static bool IsPlayerInGame(IScriptInterface bot)
    {
        try
        {
            if (bot.Servers.IsReloginInProgress || bot.Servers.IsLogoutInProgress)
                return false;
            return bot.Flash.IsWorldLoaded && (bot.Player.LoggedIn || bot.Player.Playing);
        }
        catch
        {
            return false;
        }
    }

    private void Tick(CancellationToken token)
    {
        _tickCount++;
        IScriptInterface bot = _lazyBot.Value;
        ArmySharedConfig config = LoadConfig();

        // Keep SHM heartbeat fresh BEFORE slow commands or Flash COM scans so peer tabs never see false timeouts
        if (_lastTelemetrySnapshot != null)
        {
            _lastTelemetrySnapshot.LastHeartbeatUtc = DateTime.UtcNow;
            KannaKiwekRustBridge.TryWriteTelemetry(Environment.ProcessId, _lastTelemetrySnapshot);
        }

        ProcessPendingCommands(bot, token);

        bool inGame = false;
        bool relogging = false;
        try
        {
            relogging = bot.Servers.IsReloginInProgress || bot.Servers.IsLogoutInProgress;
            inGame = !relogging && bot.Flash.IsWorldLoaded && (bot.Player.LoggedIn || bot.Player.Playing);
        }
        catch { }

        if (inGame)
        {
            if (!_partyOnSentThisSession)
            {
                _partyOnSentThisSession = true;
                try { bot.Send.Packet("%xt%zm%cmd%1%partyon%"); } catch { }
            }

            UpdateDeathAndStallTracking(bot);

            if (_tickCount == 1 || _tickCount % 12 == 0)
            {
                RefreshSlowInventoryAndSlots(bot, config);
            }
            else if (_tickCount % 2 == 0)
            {
                RefreshActiveGoalSlot(bot, config);
                RefreshFastBagAndTempTelemetry(bot);
            }

            EvaluateAutoServerSync(bot, config);
            EvaluateRoomGuard(bot, config);
            EvaluateReadyCheck(bot, config);
            EvaluateSharedGoalAndSupport(bot, config);
            EvaluateCarrySupport(bot, config);
            EvaluatePartyKeepAliveAndIdleFollow(bot, config);
        }
        else
        {
            _supportModeActive = false;
            _carryModeActive = false;
            _carryTargetUsername = string.Empty;
            _lastServerMismatchUtc = DateTime.MinValue;
            _bankLoadedOnce = false;
            _lastCarryAssistLoggedKey = string.Empty;
            _partyOnSentThisSession = false;
            _wrongPartyConfirmCount = 0;
            lock (_partyStateLock)
            {
                _packetPartyMembers.Clear();
                _peerInviteHistory.Clear();
            }
        }

        ArmyMemberTelemetry telemetry = BuildTelemetrySnapshot(bot, config, inGame, relogging);
        _lastTelemetrySnapshot = telemetry;
        if (!KannaKiwekRustBridge.TryWriteTelemetry(Environment.ProcessId, telemetry))
        {
            Directory.CreateDirectory(LiveDir);
            WriteJsonAtomic(SelfPidPath, telemetry);
        }

        if (inGame && IsLeaderTab(bot, config))
            EvaluateLeaderGroupAutomation(bot, config);
    }

    private void UpdateDeathAndStallTracking(IScriptInterface bot)
    {
        bool alive = true;
        try { alive = bot.Player.Alive; } catch { }

        DateTime now = DateTime.UtcNow;
        if (_wasAlive && !alive)
            _recentDeathsUtc.Enqueue(now);
        _wasAlive = alive;

        while (_recentDeathsUtc.Count > 0 && (now - _recentDeathsUtc.Peek()).TotalSeconds > 60)
            _recentDeathsUtc.Dequeue();

        string sig;
        try
        {
            int qSum = _cachedSlotValues.Values.Sum();
            sig = $"{bot.Map.FullName}|{bot.Player.Cell}|{bot.Player.Health}|{bot.Player.InCombat}|{qSum}";
        }
        catch
        {
            sig = string.Empty;
        }

        if (!string.Equals(sig, _lastActivitySignature, StringComparison.Ordinal))
        {
            _lastActivitySignature = sig;
            _lastActivityUtc = now;
        }
    }

    private void RefreshActiveGoalSlot(IScriptInterface bot, ArmySharedConfig config)
    {
        int activeSlot = config.CarryGoalSlot;
        if (activeSlot <= 0 && config.StagedQueueActive
            && config.StagedQueueIndex >= 0
            && config.StagedQueueIndex < config.StagedChapters.Count)
        {
            activeSlot = config.StagedChapters[config.StagedQueueIndex].CheckSlot;
        }

        if (activeSlot <= 0)
            return;

        try
        {
            int val = bot.Flash.CallGameFunction<int>("world.getQuestValue", activeSlot);
            _cachedSlotValues[activeSlot] = val;
        }
        catch { }
    }

    private void RefreshFastBagAndTempTelemetry(IScriptInterface bot)
    {
        try
        {
            Dictionary<string, int> updated = new(_cachedConsumables, StringComparer.OrdinalIgnoreCase);
            foreach (string item in TrackedConsumableNames)
            {
                int bagQty = 0;
                int tempQty = 0;
                try { bagQty = bot.Inventory.GetQuantity(item); } catch { }
                try { tempQty = bot.TempInv.GetQuantity(item); } catch { }
                _cachedBankQuantities.TryGetValue(item, out int bankQty);
                int total = bagQty + tempQty + bankQty;
                if (total > 0 || updated.ContainsKey(item))
                    updated[item] = total;
            }
            _cachedConsumables = updated;

            // Detect newly acquired/crafted BuiltInTrackedItems in Bag immediately (e.g. Exalted Apotheosis tiers)
            List<string> owned = _cachedOwnedItems;
            HashSet<string>? ownedSet = null;
            foreach (string keyItem in BuiltInTrackedItems)
            {
                try
                {
                    if (bot.Inventory.Contains(keyItem, 1))
                    {
                        ownedSet ??= new HashSet<string>(owned, StringComparer.OrdinalIgnoreCase);
                        ownedSet.Add(keyItem);
                    }
                }
                catch { }
            }
            if (ownedSet != null && ownedSet.Count > owned.Count)
                _cachedOwnedItems = [.. ownedSet];
        }
        catch { }
    }

    private void RefreshSlowInventoryAndSlots(IScriptInterface bot, ArmySharedConfig config)
    {
        if (!_prunedBloatedSlotsThisSession && config.ExtraTrackedSlots.Count > 45)
        {
            _prunedBloatedSlotsThisSession = true;
            HashSet<int> keep = new();
            if (config.CarryGoalSlot > 0)
                keep.Add(config.CarryGoalSlot);
            if (config.StagedQueueActive)
            {
                foreach (ArmyStagedChapterStep st in config.StagedChapters)
                {
                    if (st.CheckSlot > 0)
                        keep.Add(st.CheckSlot);
                }
            }

            List<int> trimmed = config.ExtraTrackedSlots
                .Where(s => s > 0 && keep.Contains(s))
                .Distinct()
                .ToList();

            if (trimmed.Count < 45)
            {
                foreach (int s in config.ExtraTrackedSlots.Where(s => s > 0).Reverse())
                {
                    if (trimmed.Count >= 45)
                        break;
                    if (!trimmed.Contains(s))
                        trimmed.Add(s);
                }
            }

            if (IsLeaderTab(bot, config) && trimmed.Count < config.ExtraTrackedSlots.Count)
            {
                int oldCount = config.ExtraTrackedSlots.Count;
                config.ExtraTrackedSlots = trimmed;
                SaveConfig(config);
                AppendActivityLog($"[ArmyHub] Merapikan ExtraTrackedSlots ({oldCount} → {trimmed.Count}) agar Flash tidak lag.");
            }
            else
            {
                config.ExtraTrackedSlots = trimmed;
            }
        }

        Dictionary<string, int> consumables = new(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, int> bankQtys = new(_cachedBankQuantities, StringComparer.OrdinalIgnoreCase);
        bool bankLoaded = false;
        try
        {
            bankLoaded = bot.Bank.Loaded;
            if (!bankLoaded && !_bankLoadedOnce && !bot.Player.InCombat && !bot.Manager.ScriptRunning)
            {
                _bankLoadedOnce = true;
                try { bot.Bank.Load(true); } catch { }
                bankLoaded = bot.Bank.Loaded;
            }
        }
        catch { }

        foreach (string item in TrackedConsumableNames)
        {
            int qty = 0;
            try
            {
                qty += bot.Inventory.GetQuantity(item);
                try { qty += bot.TempInv.GetQuantity(item); } catch { }
                if (bankLoaded)
                {
                    int bq = bot.Bank.GetQuantity(item);
                    bankQtys[item] = bq;
                    qty += bq;
                }
                else if (bankQtys.TryGetValue(item, out int cachedBq))
                {
                    qty += cachedBq;
                }
            }
            catch { }
            consumables[item] = qty;
        }
        _cachedBankQuantities = bankQtys;
        _cachedConsumables = consumables;

        HashSet<int> slots = new(BuiltInTrackedSlots);
        foreach (int extra in config.ExtraTrackedSlots)
        {
            if (extra > 0)
                slots.Add(extra);
        }

        foreach (int slot in slots)
        {
            try
            {
                int val = bot.Flash.CallGameFunction<int>("world.getQuestValue", slot);
                _cachedSlotValues[slot] = val;
            }
            catch { }
        }

        HashSet<string> itemsToCheck = new(BuiltInTrackedItems, StringComparer.OrdinalIgnoreCase);
        foreach (string extra in config.ExtraTrackedItems)
        {
            if (!string.IsNullOrWhiteSpace(extra))
                itemsToCheck.Add(extra.Trim());
        }

        List<string> owned = [];
        foreach (string item in itemsToCheck)
        {
            try
            {
                bool has = bot.Inventory.Contains(item, 1) || (bankLoaded && bot.Bank.Contains(item, 1));
                if (has)
                    owned.Add(item);
            }
            catch { }
        }
        _cachedOwnedItems = owned;
    }

    private void EvaluateAutoServerSync(IScriptInterface bot, ArmySharedConfig config)
    {
        if (!config.AutoSyncServerWithLeader || IsLeaderTab(bot, config))
        {
            _lastServerMismatchUtc = DateTime.MinValue;
            return;
        }

        if (Volatile.Read(ref _serverSyncInFlight) != 0)
            return;

        string targetServer = string.Empty;
        List<ArmyMemberTelemetry> peers = ReadLiveMembers().Where(m => m.Playing).ToList();
        if (peers.Count > 0)
        {
            ArmyMemberTelemetry? leader = (!string.IsNullOrWhiteSpace(config.LeaderUsername)
                ? peers.FirstOrDefault(m => string.Equals(m.Username, config.LeaderUsername, StringComparison.OrdinalIgnoreCase))
                : null)
                ?? peers.OrderBy(m => m.Pid).FirstOrDefault();
            if (leader != null && !string.IsNullOrWhiteSpace(leader.ServerName))
                targetServer = leader.ServerName.Trim();
        }

        if (string.IsNullOrWhiteSpace(targetServer))
            targetServer = (config.LeaderServerName ?? string.Empty).Trim();

        if (string.IsNullOrWhiteSpace(targetServer))
            return;

        string curServer = ResolveCurrentServerName(bot);
        if (string.IsNullOrWhiteSpace(curServer) || string.Equals(curServer, targetServer, StringComparison.OrdinalIgnoreCase))
        {
            _lastServerMismatchUtc = DateTime.MinValue;
            return;
        }

        DateTime now = DateTime.UtcNow;
        if (_lastServerMismatchUtc == DateTime.MinValue)
        {
            _lastServerMismatchUtc = now;
            return;
        }

        if ((now - _lastServerMismatchUtc).TotalSeconds < 4 || (now - _lastServerSyncUtc).TotalSeconds < 45)
            return;

        _lastServerSyncUtc = now;
        _ = Task.Run(() => ExecuteSyncServerAsync(bot, config, targetServer, isAuto: true));
    }

    private async Task ExecuteSyncServerAsync(IScriptInterface bot, ArmySharedConfig config, string targetServer, bool isAuto)
    {
        if (string.IsNullOrWhiteSpace(targetServer))
            return;

        if (Interlocked.CompareExchange(ref _serverSyncInFlight, 1, 0) != 0)
            return;

        try
        {
            string user = string.IsNullOrWhiteSpace(bot.Player.Username) ? $"PID-{Environment.ProcessId}" : bot.Player.Username;
            string curServer = ResolveCurrentServerName(bot);
            if (string.Equals(curServer, targetServer, StringComparison.OrdinalIgnoreCase))
            {
                if (!isAuto)
                    AppendActivityLog($"[{user}] Sudah berada di server {targetServer}.");
                return;
            }

            string fromLabel = string.IsNullOrWhiteSpace(curServer) ? "?" : curServer;
            string prefix = isAuto ? "Auto pindah" : "Pindah";
            SetCommandActivity($"{prefix} server {fromLabel} → {targetServer}...");
            AppendActivityLog($"[{user}] {prefix} server {fromLabel} → {targetServer}...");
            _lazyLogger.Value.ScriptLog($"[Army ServerSync] {prefix} server {fromLabel} -> {targetServer}...");

            if (bot.Manager.ScriptRunning)
                await bot.Manager.StopScript();

            bool ok = bot.Servers.Relogin(targetServer);
            AppendActivityLog(ok
                ? $"[{user}] Berhasil masuk server {targetServer}."
                : $"[{user}] Gagal pindah ke server {targetServer}.");

            if (ok && config.RoomGuardEnabled && !string.IsNullOrWhiteSpace(config.GuardMap))
                _lastRoomGuardJoinUtc = DateTime.MinValue;
        }
        catch (Exception ex)
        {
            _lazyLogger.Value.ScriptLog($"[Army ServerSync] Error: {ex.Message}");
        }
        finally
        {
            ClearCommandActivity();
            Interlocked.Exchange(ref _serverSyncInFlight, 0);
        }
    }

    private void EvaluateRoomGuard(IScriptInterface bot, ArmySharedConfig config)
    {
        if (!config.RoomGuardEnabled || string.IsNullOrWhiteSpace(config.GuardMap))
            return;

        try
        {
            if (bot.Map.Loading)
                return;

            string curMap = (bot.Map.Name ?? string.Empty).Trim();
            if (bot.Manager.ScriptRunning && PrepSafeMaps.Contains(curMap))
            {
                _lastDriftDetectedUtc = DateTime.MinValue;
                return;
            }

            int curRoom = bot.Map.RoomNumber;
            bool mapMismatch = !string.Equals(curMap, config.GuardMap, StringComparison.OrdinalIgnoreCase);
            bool roomMismatch = config.GuardRoom > 0 && curRoom > 0 && curRoom != config.GuardRoom;

            if (!mapMismatch && !roomMismatch)
            {
                _lastDriftDetectedUtc = DateTime.MinValue;
                return;
            }

            DateTime now = DateTime.UtcNow;
            if (_lastDriftDetectedUtc == DateTime.MinValue)
            {
                _lastDriftDetectedUtc = now;
                return;
            }

            if ((now - _lastDriftDetectedUtc).TotalSeconds < 4 || (now - _lastRoomGuardJoinUtc).TotalSeconds < 12)
                return;

            _lastRoomGuardJoinUtc = now;
            string dest = config.GuardRoom > 0 ? $"{config.GuardMap}-{config.GuardRoom}" : config.GuardMap;
            string cell = string.IsNullOrWhiteSpace(config.GuardCell) ? "Enter" : config.GuardCell;
            string pad = string.IsNullOrWhiteSpace(config.GuardPad) ? "Spawn" : config.GuardPad;
            string user = string.IsNullOrWhiteSpace(bot.Player.Username) ? $"PID-{Environment.ProcessId}" : bot.Player.Username;

            _lazyLogger.Value.ScriptLog($"[Army RoomGuard] Desync detected ({bot.Map.FullName}). Pulling back to {dest} [{cell}/{pad}]...");
            AppendActivityLog($"[{user}] Room Guard: tarik ke /{dest} [{cell}]...");
            _ = Task.Run(() =>
            {
                SetCommandActivity($"Room Guard: tarik ke /{dest} [{cell}]...");
                try
                {
                    SafeJoinMap(bot, config.GuardMap, config.GuardRoom, cell, pad);
                }
                catch { }
                finally
                {
                    ClearCommandActivity();
                }
            });
        }
        catch { }
    }

    private void EvaluateReadyCheck(IScriptInterface bot, ArmySharedConfig config)
    {
        if (!config.ReadyCheckActive || string.IsNullOrWhiteSpace(config.ReadyMap))
            return;

        try
        {
            if (bot.Map.Loading)
                return;

            string curMap = (bot.Map.Name ?? string.Empty).Trim();
            if (bot.Manager.ScriptRunning && PrepSafeMaps.Contains(curMap))
            {
                _lastDriftDetectedUtc = DateTime.MinValue;
                return;
            }

            int curRoom = bot.Map.RoomNumber;
            string targetCell = string.IsNullOrWhiteSpace(config.ReadyCell) ? "Enter" : config.ReadyCell;
            string targetPad = string.IsNullOrWhiteSpace(config.ReadyPad) ? "Spawn" : config.ReadyPad;

            bool wrongMap = !string.Equals(curMap, config.ReadyMap, StringComparison.OrdinalIgnoreCase)
                || (config.ReadyRoom > 0 && curRoom != config.ReadyRoom);

            if (wrongMap)
            {
                string dest = config.ReadyRoom > 0 ? $"{config.ReadyMap}-{config.ReadyRoom}" : config.ReadyMap;
                if ((DateTime.UtcNow - _lastRoomGuardJoinUtc).TotalSeconds >= 8)
                {
                    _lastRoomGuardJoinUtc = DateTime.UtcNow;
                    _ = Task.Run(() =>
                    {
                        try { SafeJoinMap(bot, config.ReadyMap, config.ReadyRoom, targetCell, targetPad); } catch { }
                    });
                }
            }
            else if (!string.Equals(bot.Player.Cell, targetCell, StringComparison.OrdinalIgnoreCase))
            {
                bot.Map.Jump(targetCell, targetPad);
            }
        }
        catch { }
    }

    private void EvaluateSharedGoalAndSupport(IScriptInterface bot, ArmySharedConfig config)
    {
        if (!config.SharedGoalEnabled || string.IsNullOrWhiteSpace(config.GoalItemName))
        {
            _supportModeActive = false;
            return;
        }

        int have = GetTotalItemQuantity(bot, config.GoalItemName);
        int target = Math.Max(1, config.GoalTargetQty);
        bool reached = have >= target;

        if (!reached || !config.StaySupportUntilAllDone)
        {
            if (_supportModeActive)
            {
                _supportModeActive = false;
                try { bot.Auto.Stop(); } catch { }
            }
            return;
        }

        List<ArmyMemberTelemetry> peers = ReadLiveMembers().Where(m => m.Playing).ToList();
        bool anyPending = peers.Any(p => !p.GoalReached && p.Pid != Environment.ProcessId);

        if (!anyPending)
        {
            if (_supportModeActive)
            {
                _supportModeActive = false;
                try { bot.Auto.Stop(); } catch { }
            }
            return;
        }

        ArmyMemberTelemetry? leader = peers.FirstOrDefault(p =>
                !string.IsNullOrWhiteSpace(config.LeaderUsername)
                && string.Equals(p.Username, config.LeaderUsername, StringComparison.OrdinalIgnoreCase)
                && !p.GoalReached
                && p.Pid != Environment.ProcessId)
            ?? peers
                .Where(p => !p.GoalReached && p.Pid != Environment.ProcessId)
                .OrderBy(p => p.Username, StringComparer.OrdinalIgnoreCase)
                .ThenBy(p => p.Pid)
                .FirstOrDefault();

        if (!_supportModeActive)
        {
            _supportModeActive = true;
            _lazyLogger.Value.ScriptLog($"[Army SharedGoal] Target '{config.GoalItemName}' x{target} tercapai ({have}). Masuk Support Mode menunggu rekan...");
            AppendActivityLog($"[{(string.IsNullOrWhiteSpace(bot.Player.Username) ? $"PID-{Environment.ProcessId}" : bot.Player.Username)}] Target tercapai ({have}/{target}) → masuk Support Mode.");
            if (bot.Manager.ScriptRunning)
                _ = Task.Run(async () => { try { await bot.Manager.StopScript(); } catch { } });
        }

        if (leader != null)
            FollowTargetAndAssist(bot, leader, "Support", isCarry: false);
    }

    private static bool TryGetPerUserCarryGoalItem(ArmySharedConfig config, string? username, out string itemName)
    {
        itemName = string.Empty;
        if (string.IsNullOrWhiteSpace(username) || config.CarryPerUserGoalItems == null || config.CarryPerUserGoalItems.Count == 0)
            return false;

        foreach (KeyValuePair<string, string> kvp in config.CarryPerUserGoalItems)
        {
            if (string.Equals(kvp.Key, username.Trim(), StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(kvp.Value))
            {
                itemName = kvp.Value.Trim();
                return true;
            }
        }
        return false;
    }

    private static bool HasCompletedCarryGoal(ArmyMemberTelemetry member, ArmySharedConfig config)
    {
        if (config.CarryGoalSlot > 0 && config.CarryGoalSlotValue > 0
            && member.TrackedSlotValues.TryGetValue(config.CarryGoalSlot, out int slotVal)
            && slotVal >= config.CarryGoalSlotValue)
        {
            return true;
        }

        if (TryGetPerUserCarryGoalItem(config, member.Username, out string perUserGoal))
        {
            return string.Equals(member.ClassName, perUserGoal, StringComparison.OrdinalIgnoreCase)
                || member.OwnedKeyItems.Contains(perUserGoal, StringComparer.OrdinalIgnoreCase);
        }

        if (!string.IsNullOrWhiteSpace(config.CarryGoalItemName))
        {
            return string.Equals(member.ClassName, config.CarryGoalItemName, StringComparison.OrdinalIgnoreCase)
                || member.OwnedKeyItems.Contains(config.CarryGoalItemName, StringComparer.OrdinalIgnoreCase);
        }

        return false;
    }

    private bool HasSelfCompletedCarryGoal(IScriptInterface bot, ArmySharedConfig config)
    {
        if (config.CarryGoalSlot > 0 && config.CarryGoalSlotValue > 0
            && _cachedSlotValues.TryGetValue(config.CarryGoalSlot, out int slotVal)
            && slotVal >= config.CarryGoalSlotValue)
        {
            return true;
        }

        string goalItem = TryGetPerUserCarryGoalItem(config, bot.Player?.Username, out string perUserGoal)
            ? perUserGoal
            : config.CarryGoalItemName;

        if (!string.IsNullOrWhiteSpace(goalItem))
        {
            try
            {
                if (string.Equals(bot.Player.CurrentClass?.Name, goalItem, StringComparison.OrdinalIgnoreCase))
                    return true;
                if (bot.Inventory.Contains(goalItem, 1)
                    || (bot.Bank.Loaded && bot.Bank.Contains(goalItem, 1))
                    || _cachedOwnedItems.Contains(goalItem, StringComparer.OrdinalIgnoreCase))
                    return true;
            }
            catch { }
        }

        return false;
    }

    private static List<ArmyMemberTelemetry> OrderTargetsByQueue(
        IEnumerable<ArmyMemberTelemetry> candidates,
        IReadOnlyList<string> explicitQueue)
    {
        if (explicitQueue.Count == 0)
            return candidates.OrderBy(m => m.Username, StringComparer.OrdinalIgnoreCase).ThenBy(m => m.Pid).ToList();

        return candidates
            .OrderBy(m =>
            {
                for (int i = 0; i < explicitQueue.Count; i++)
                {
                    if (string.Equals(explicitQueue[i], m.Username, StringComparison.OrdinalIgnoreCase))
                        return i;
                }
                return int.MaxValue;
            })
            .ThenBy(m => m.Username, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private void EvaluateCarrySupport(IScriptInterface bot, ArmySharedConfig config)
    {
        if (!config.CarrySupportEnabled)
        {
            _carryActivatedUtc = DateTime.MinValue;
            _lastCarryTaskKey = string.Empty;
            if (_carryModeActive)
            {
                _carryModeActive = false;
                _carryTargetUsername = string.Empty;
                try { bot.Auto.Stop(); } catch { }
            }
            return;
        }

        DateTime now = DateTime.UtcNow;
        string taskKey = $"{config.CarryTaskName}|{config.StagedQueueIndex}";
        if (_carryActivatedUtc == DateTime.MinValue || !string.Equals(_lastCarryTaskKey, taskKey, StringComparison.OrdinalIgnoreCase))
        {
            _lastCarryTaskKey = taskKey;
            _carryActivatedUtc = now;
        }

        bool inGrace = (now - _carryActivatedUtc).TotalSeconds < 20;
        string selfName = (bot.Player.Username ?? string.Empty).Trim();
        string selfLabel = string.IsNullOrWhiteSpace(selfName) ? $"PID-{Environment.ProcessId}" : selfName;
        bool hasExplicitTargets = config.CarryTargetUsernames.Count > 0;

        bool isListedTarget = hasExplicitTargets && config.CarryTargetUsernames.Contains(selfName, StringComparer.OrdinalIgnoreCase);
        bool selfGoalDone = HasSelfCompletedCarryGoal(bot, config);
        bool scriptRunning = false;
        try { scriptRunning = bot.Manager.ScriptRunning; } catch { }

        bool isActiveRunner = hasExplicitTargets
            ? (isListedTarget && !selfGoalDone && (scriptRunning || inGrace))
            : scriptRunning;

        if (isActiveRunner)
        {
            if (_carryModeActive)
            {
                _carryModeActive = false;
                _carryTargetUsername = string.Empty;
            }
            return;
        }

        // If this tab finished its CarryGoal while running script, stop own script cleanly and graduate to helper
        if (isListedTarget && selfGoalDone && scriptRunning)
        {
            try { _ = Task.Run(async () => { try { await bot.Manager.StopScript(); } catch { } }); } catch { }
            string goalLabel = !string.IsNullOrWhiteSpace(config.CarryGoalItemName) ? config.CarryGoalItemName : config.CarryTaskName;
            AppendActivityLog($"[{selfLabel}] Target '{goalLabel}' selesai! Pindah menjadi Carry Helper.");
        }

        List<ArmyMemberTelemetry> peers = ReadLiveMembers().Where(m => m.Playing).ToList();

        IEnumerable<ArmyMemberTelemetry> candidateTargets = hasExplicitTargets
            ? peers.Where(m => m.Pid != Environment.ProcessId
                && config.CarryTargetUsernames.Contains(m.Username, StringComparer.OrdinalIgnoreCase)
                && !HasCompletedCarryGoal(m, config)
                && (m.ScriptRunning || inGrace))
            : peers.Where(m => m.Pid != Environment.ProcessId && m.ScriptRunning);

        List<ArmyMemberTelemetry> activeTargets = OrderTargetsByQueue(candidateTargets, config.CarryTargetUsernames);

        if (activeTargets.Count == 0)
        {
            if (_carryModeActive && !inGrace)
            {
                _carryModeActive = false;
                _carryTargetUsername = string.Empty;
                try { bot.Auto.Stop(); } catch { }
                AppendActivityLog($"[{selfLabel}] Carry Support selesai (seluruh target rampung).");
            }
            return;
        }

        ArmyMemberTelemetry target;
        if (config.CarryFocusOneTargetAtATime)
        {
            target = (!string.IsNullOrWhiteSpace(config.CarryActiveFocusUsername)
                ? activeTargets.FirstOrDefault(t => string.Equals(t.Username, config.CarryActiveFocusUsername, StringComparison.OrdinalIgnoreCase))
                : null)
                ?? activeTargets[0];
        }
        else
        {
            HashSet<int> targetPids = activeTargets.Select(t => t.Pid).ToHashSet();
            List<ArmyMemberTelemetry> helpers = peers
                .Where(m => !targetPids.Contains(m.Pid) && !m.ScriptRunning)
                .OrderBy(m => m.Username, StringComparer.OrdinalIgnoreCase)
                .ThenBy(m => m.Pid)
                .ToList();

            int myIdx = helpers.FindIndex(h => h.Pid == Environment.ProcessId);
            if (myIdx < 0)
                myIdx = 0;

            target = activeTargets[myIdx % activeTargets.Count];
        }

        if (!_carryModeActive)
        {
            _carryModeActive = true;
            _carryTargetUsername = target.Username;
            string taskLabel = string.IsNullOrWhiteSpace(config.CarryTaskName) ? "tim" : config.CarryTaskName;
            AppendActivityLog($"[{selfLabel}] Masuk Carry Support ({taskLabel}) → fokus bantu {target.Username}.");
            if (scriptRunning)
                _ = Task.Run(async () => { try { await bot.Manager.StopScript(); } catch { } });
        }
        else if (!string.Equals(_carryTargetUsername, target.Username, StringComparison.OrdinalIgnoreCase))
        {
            _carryTargetUsername = target.Username;
            AppendActivityLog($"[{selfLabel}] Carry pindah fokus bantu {target.Username} di /{target.FullMapName} [{target.Cell}].");
        }

        FollowTargetAndAssist(bot, target, $"Carry {target.Username}", isCarry: true);
    }

    private void FollowTargetAndAssist(IScriptInterface bot, ArmyMemberTelemetry target, string modeLabel, bool isCarry)
    {
        try
        {
            string myServer = ResolveCurrentServerName(bot);
            if (!string.IsNullOrWhiteSpace(myServer)
                && !string.IsNullOrWhiteSpace(target.ServerName)
                && !string.Equals(myServer, target.ServerName, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            bool inFlight = isCarry
                ? Volatile.Read(ref _carryMoveInFlight) != 0
                : Volatile.Read(ref _supportMoveInFlight) != 0;

            if (bot.Map.Loading || inFlight || string.IsNullOrWhiteSpace(target.MapName))
                return;

            string dest = target.RoomNumber > 0 ? $"{target.MapName}-{target.RoomNumber}" : target.MapName;
            string tCell = string.IsNullOrWhiteSpace(target.Cell) ? "Enter" : target.Cell;
            string tPad = string.IsNullOrWhiteSpace(target.Pad) ? "Spawn" : target.Pad;

            bool sameMap = string.Equals(bot.Map.Name, target.MapName, StringComparison.OrdinalIgnoreCase)
                && (target.RoomNumber <= 0 || bot.Map.RoomNumber == target.RoomNumber);
            bool sameCell = string.Equals(bot.Player.Cell, tCell, StringComparison.OrdinalIgnoreCase);

            DateTime now = DateTime.UtcNow;
            DateTime lastMove = isCarry ? _lastCarryMoveUtc : _lastSupportMoveUtc;

            if (!sameMap)
            {
                if ((now - lastMove).TotalSeconds < 5)
                    return;

                if (isCarry)
                    _lastCarryMoveUtc = now;
                else
                    _lastSupportMoveUtc = now;

                if (isCarry && Interlocked.CompareExchange(ref _carryMoveInFlight, 1, 0) != 0)
                    return;
                if (!isCarry && Interlocked.CompareExchange(ref _supportMoveInFlight, 1, 0) != 0)
                    return;

                _ = Task.Run(() =>
                {
                    SetCommandActivity($"{modeLabel}: pindah ke /{dest} [{tCell}]...");
                    try
                    {
                        SafeJoinMap(bot, target.MapName, target.RoomNumber, tCell, tPad, target.Username);
                    }
                    catch { }
                    finally
                    {
                        ClearCommandActivity();
                        if (isCarry)
                            Interlocked.Exchange(ref _carryMoveInFlight, 0);
                        else
                            Interlocked.Exchange(ref _supportMoveInFlight, 0);
                    }
                });
            }
            else if (!sameCell)
            {
                if ((now - lastMove).TotalSeconds < 2)
                    return;

                if (isCarry)
                    _lastCarryMoveUtc = now;
                else
                    _lastSupportMoveUtc = now;

                try
                {
                    if (bot.Auto.IsRunning)
                        bot.Auto.Stop();
                    bot.Map.Jump(tCell, tPad);
                }
                catch { }
            }
            else
            {
                IReadOnlyList<Monster>? availMonsters = null;
                try { availMonsters = bot.Monsters.CurrentAvailableMonsters; } catch { }
                bool hasMonsters = target.InCombat || ((availMonsters?.Count ?? 0) > 0);
                if (hasMonsters && !bot.Auto.IsRunning)
                {
                    try
                    {
                        int[]? cellMapIds = availMonsters?
                            .Where(m => m.Alive && m.HP > 0)
                            .Select(m => m.MapID)
                            .Where(id => id > 0)
                            .ToArray();
                        bot.Auto.StartAutoAttack(manualMapIDs: cellMapIds is { Length: > 0 } ? cellMapIds : null);
                        if (isCarry)
                        {
                            string selfLabel = string.IsNullOrWhiteSpace(bot.Player.Username) ? $"PID {Environment.ProcessId}" : bot.Player.Username;
                            string logKey = $"{bot.Map.FullName}|{bot.Player.Cell}|{target.Username}";
                            if (!string.Equals(_lastCarryAssistLoggedKey, logKey, StringComparison.OrdinalIgnoreCase))
                            {
                                _lastCarryAssistLoggedKey = logKey;
                                AppendActivityLog($"[{selfLabel}] Carry menyerang monster di /{bot.Map.FullName} [{bot.Player.Cell}] bersama {target.Username}.");
                            }
                        }
                    }
                    catch { }
                }
                else if (!hasMonsters && bot.Auto.IsRunning)
                {
                    try { bot.Auto.Stop(); } catch { }
                }
            }
        }
        catch { }
    }

    private Dictionary<string, AccountVaultSnapshot> GetCoordinatorVaultSnapshots()
    {
        if (_coordinatorVaultCache.Count > 0 && (DateTime.UtcNow - _coordinatorVaultCacheUtc).TotalSeconds < 15)
            return _coordinatorVaultCache;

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

        _coordinatorVaultCache = map;
        _coordinatorVaultCacheUtc = DateTime.UtcNow;
        return _coordinatorVaultCache;
    }

    private bool CoordinatorMemberOwnsClass(ArmyMemberTelemetry m, string className)
    {
        if (string.IsNullOrWhiteSpace(className))
            return true;

        string target = string.Equals(className.Trim(), "Lord Of Order", StringComparison.OrdinalIgnoreCase)
            ? "Lord of Order"
            : className.Trim();

        if (string.Equals(m.ClassName?.Trim(), target, StringComparison.OrdinalIgnoreCase)
            || m.OwnedKeyItems.Any(k => string.Equals(k?.Trim(), target, StringComparison.OrdinalIgnoreCase)))
            return true;

        var snaps = GetCoordinatorVaultSnapshots();
        if (snaps.TryGetValue(m.Username, out AccountVaultSnapshot? snap))
        {
            if (string.Equals(snap.CurrentClass?.Trim(), target, StringComparison.OrdinalIgnoreCase))
                return true;
            if (snap.Items.Any(i => string.Equals(i.Name?.Trim(), target, StringComparison.OrdinalIgnoreCase)))
                return true;
        }
        return false;
    }

    private void EvaluateMandatoryUltraClassQueue(List<ArmyMemberTelemetry> members, ArmySharedConfig config)
    {
        if (!config.UltraClassQueueActive)
        {
            _ultraClassStageAllIdleSinceUtc = DateTime.MinValue;
            return;
        }

        if (config.UltraClassSteps.Count == 0 || config.UltraClassQueueIndex >= config.UltraClassSteps.Count)
        {
            config.UltraClassQueueActive = false;
            config.UltraClassQueueDispatchedIndex = -1;
            config.CarrySupportEnabled = false;
            config.CarryTargetUsernames.Clear();
            config.CarryActiveFocusUsername = string.Empty;
            config.CarryGoalItemName = string.Empty;
            config.CarryTaskName = string.Empty;
            SaveConfig(config);
            AppendActivityLog("[Wajib Class Ultra] Seluruh antrean class wajib Ultra selesai diproses untuk semua akun!");
            _ultraClassStageAllIdleSinceUtc = DateTime.MinValue;
            return;
        }

        // Auto-enroll any expected account that just finished logging in / relogging
        bool rosterUpdated = false;
        if (config.UltraClassExpectedUsernames.Count > 0)
        {
            foreach (ArmyMemberTelemetry m in members)
            {
                if (config.UltraClassExpectedUsernames.Contains(m.Username, StringComparer.OrdinalIgnoreCase)
                    && !config.UltraClassParticipantUsernames.Contains(m.Username, StringComparer.OrdinalIgnoreCase))
                {
                    config.UltraClassParticipantUsernames.Add(m.Username);
                    rosterUpdated = true;
                }
            }
        }

        List<ArmyMemberTelemetry> participants = config.UltraClassParticipantUsernames.Count > 0
            ? members.Where(m => config.UltraClassParticipantUsernames.Contains(m.Username, StringComparer.OrdinalIgnoreCase)).ToList()
            : members.ToList();

        if (participants.Count == 0)
            return;

        if (rosterUpdated)
            SaveConfig(config);

        // Fast-skip stages where all participating accounts already own the class, or dispatch the next missing stage
        while (config.UltraClassQueueIndex < config.UltraClassSteps.Count
            && config.UltraClassQueueDispatchedIndex != config.UltraClassQueueIndex)
        {
            ArmyUltraClassStep step = config.UltraClassSteps[config.UltraClassQueueIndex];
            if (string.IsNullOrWhiteSpace(step.ScriptPath) || !File.Exists(step.ScriptPath))
            {
                AppendActivityLog($"[Wajib Class Ultra {config.UltraClassQueueIndex + 1}/{config.UltraClassSteps.Count}] Script '{step.ClassName}' tidak ditemukan → lewati.");
                config.UltraClassQueueIndex++;
                config.UltraClassQueueDispatchedIndex = -1;
                SaveConfig(config);
                continue;
            }

            List<ArmyMemberTelemetry> missing = participants
                .Where(m => !CoordinatorMemberOwnsClass(m, step.ClassName))
                .ToList();

            if (missing.Count == 0)
            {
                AppendActivityLog($"[Wajib Class Ultra {config.UltraClassQueueIndex + 1}/{config.UltraClassSteps.Count}] Semua {participants.Count} akun sudah punya '{step.ClassName}' ✓ → lanjut class berikutnya...");
                config.UltraClassQueueIndex++;
                config.UltraClassQueueDispatchedIndex = -1;
                SaveConfig(config);
                continue;
            }

            List<ArmyMemberTelemetry> helpers = participants
                .Where(m => !missing.Any(x => x.Pid == m.Pid))
                .ToList();

            config.UltraClassQueueDispatchedIndex = config.UltraClassQueueIndex;
            config.ActiveUltraSquadUsernames.Clear();
            config.ActiveUltraPresetId = string.Empty;
            config.RoomGuardEnabled = false;
            config.StagedQueueActive = false;
            config.CarrySupportEnabled = true;
            config.CarryFocusOneTargetAtATime = true;
            config.CarryTaskName = $"Wajib Class Ultra ({config.UltraClassQueueIndex + 1}/{config.UltraClassSteps.Count}: {step.ClassName})";
            config.CarryGoalItemName = step.ClassName;
            config.CarryGoalSlot = 0;
            config.CarryGoalSlotValue = 0;
            config.CarryPerUserGoalItems.Clear();
            config.CarryTargetUsernames = missing.Select(m => m.Username).ToList();
            config.CarryActiveFocusUsername = config.CarryTargetUsernames[0];
            if (!config.ExtraTrackedItems.Contains(step.ClassName, StringComparer.OrdinalIgnoreCase))
                config.ExtraTrackedItems.Add(step.ClassName);
            SaveConfig(config);

            _ultraClassStageDispatchedUtc = DateTime.UtcNow;
            _ultraClassStageAllIdleSinceUtc = DateTime.MinValue;

            foreach (ArmyMemberTelemetry h in helpers)
            {
                if (h.ScriptRunning)
                    SendTargetedCommand(h.Pid, "StopScript");
            }

            foreach (ArmyMemberTelemetry runner in missing)
                SendTargetedCommand(runner.Pid, "RunScript", new Dictionary<string, string> { ["path"] = step.ScriptPath });

            AppendActivityLog($"[Wajib Class Ultra {config.UltraClassQueueIndex + 1}/{config.UltraClassSteps.Count}] Farm '{step.ClassName}': {missing.Count} akun ambil quest ({string.Join(", ", missing.Select(m => m.Username))}), {helpers.Count} akun bantu Carry (fokus {config.CarryActiveFocusUsername} dulu)!");
            return;
        }

        if (config.UltraClassQueueIndex >= config.UltraClassSteps.Count)
            return;

        // Monitor active stage
        ArmyUltraClassStep activeStep = config.UltraClassSteps[config.UltraClassQueueIndex];

        // If a newly logged-in participant lacks activeStep.ClassName and wasn't dispatched yet, enroll & start now
        foreach (ArmyMemberTelemetry late in participants)
        {
            if (!CoordinatorMemberOwnsClass(late, activeStep.ClassName)
                && !config.CarryTargetUsernames.Contains(late.Username, StringComparer.OrdinalIgnoreCase))
            {
                config.CarryTargetUsernames.Add(late.Username);
                SaveConfig(config);
                SendTargetedCommand(late.Pid, "RunScript", new Dictionary<string, string> { ["path"] = activeStep.ScriptPath });
                AppendActivityLog($"[Wajib Class Ultra] Akun {late.Username} baru online & belum punya '{activeStep.ClassName}' → mulai quest otomatis.");
            }
        }

        bool inGrace = _ultraClassStageDispatchedUtc != DateTime.MinValue
            && (DateTime.UtcNow - _ultraClassStageDispatchedUtc).TotalSeconds < 30;

        List<ArmyMemberTelemetry> activeTargets = participants
            .Where(m => config.CarryTargetUsernames.Contains(m.Username, StringComparer.OrdinalIgnoreCase)
                && !CoordinatorMemberOwnsClass(m, activeStep.ClassName)
                && (m.ScriptRunning || inGrace))
            .ToList();

        List<ArmyMemberTelemetry> orderedActive = OrderTargetsByQueue(activeTargets, config.CarryTargetUsernames);

        if (orderedActive.Count > 0)
        {
            _ultraClassStageAllIdleSinceUtc = DateTime.MinValue;
            bool focusStillActive = !string.IsNullOrWhiteSpace(config.CarryActiveFocusUsername)
                && orderedActive.Any(t => string.Equals(t.Username, config.CarryActiveFocusUsername, StringComparison.OrdinalIgnoreCase));
            if (!focusStillActive)
            {
                config.CarryActiveFocusUsername = orderedActive[0].Username;
                SaveConfig(config);
                AppendActivityLog($"[Wajib Class Ultra] Fokus Carry pindah bantu {config.CarryActiveFocusUsername} (sisa {orderedActive.Count} akun untuk '{activeStep.ClassName}').");
            }
        }
        else
        {
            if (_ultraClassStageAllIdleSinceUtc == DateTime.MinValue)
            {
                _ultraClassStageAllIdleSinceUtc = DateTime.UtcNow;
            }
            else if ((DateTime.UtcNow - _ultraClassStageAllIdleSinceUtc).TotalSeconds >= 15)
            {
                int ownedNow = participants.Count(m => CoordinatorMemberOwnsClass(m, activeStep.ClassName));
                AppendActivityLog($"[Wajib Class Ultra {config.UltraClassQueueIndex + 1}/{config.UltraClassSteps.Count}] Tahap '{activeStep.ClassName}' selesai ({ownedNow}/{participants.Count} akun sudah punya) → lanjut class berikutnya...");
                config.UltraClassQueueIndex++;
                config.UltraClassQueueDispatchedIndex = -1;
                _ultraClassStageAllIdleSinceUtc = DateTime.MinValue;
                SaveConfig(config);
            }
        }
    }

    private static void WriteUltraCfgForPreset(string presetId, string optionsStorage, List<ArmyRoleAssignment> assignments)
    {
        if (string.IsNullOrWhiteSpace(optionsStorage) || assignments.Count == 0)
            return;

        string dir = Path.Combine(ClientFileSources.SkuaDIR, "options");
        Directory.CreateDirectory(dir);
        string cfgPath = Path.Combine(dir, $"{optionsStorage}.cfg");

        static string Norm(string cls)
        {
            string c = cls?.Trim() ?? string.Empty;
            return c.Equals("Infinity Titan", StringComparison.OrdinalIgnoreCase) ? "StoneCrusher" : c;
        }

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

        switch ((presetId ?? string.Empty).Trim().ToLowerInvariant())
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

    private void EvaluateUltraWave2Transition(List<ArmyMemberTelemetry> members, ArmySharedConfig config)
    {
        if (!config.UltraWave2Pending || config.CarrySupportEnabled || config.UltraClassQueueActive || config.StagedQueueActive)
        {
            _ultraWave1IdleSinceUtc = DateTime.MinValue;
            return;
        }

        if (string.IsNullOrWhiteSpace(config.UltraWave2ScriptPath)
            || !File.Exists(config.UltraWave2ScriptPath)
            || config.UltraWave2SquadUsernames.Count == 0)
        {
            config.UltraWave2Pending = false;
            SaveConfig(config);
            _ultraWave1IdleSinceUtc = DateTime.MinValue;
            return;
        }

        // Wait at least 30s after Wave 1 dispatch so Wave-1 scripts have started running
        if (config.UltraWave1DispatchedUtc != DateTime.MinValue
            && (DateTime.UtcNow - config.UltraWave1DispatchedUtc).TotalSeconds < 30)
        {
            _ultraWave1IdleSinceUtc = DateTime.MinValue;
            return;
        }

        List<ArmyMemberTelemetry> wave1Members = config.ActiveUltraSquadUsernames.Count > 0
            ? members.Where(m => config.ActiveUltraSquadUsernames.Contains(m.Username, StringComparer.OrdinalIgnoreCase)).ToList()
            : members;

        if (wave1Members.Any(m => m.ScriptRunning))
        {
            _ultraWave1IdleSinceUtc = DateTime.MinValue;
            return;
        }

        if (_ultraWave1IdleSinceUtc == DateTime.MinValue)
        {
            _ultraWave1IdleSinceUtc = DateTime.UtcNow;
            return;
        }

        if ((DateTime.UtcNow - _ultraWave1IdleSinceUtc).TotalSeconds < 12)
            return;

        // Wave 1 finished cleanly -> transition into Wave 2 for the 5th+ account!
        string wave2PresetId = config.UltraWave2PresetId;
        string wave2OptionsStorage = config.UltraWave2OptionsStorage;
        string wave2Script = config.UltraWave2ScriptPath;
        List<string> wave2Names = config.UltraWave2SquadUsernames.Where(u => !string.IsNullOrWhiteSpace(u)).ToList();
        List<ArmyRoleAssignment> wave2Roles = config.UltraWave2Roles?.ToList() ?? [];

        config.UltraWave2Pending = false;
        config.UltraWave2PresetId = string.Empty;
        config.UltraWave2OptionsStorage = string.Empty;
        config.UltraWave2ScriptPath = string.Empty;
        config.UltraWave2SquadUsernames.Clear();
        config.UltraWave2Roles.Clear();
        _ultraWave1IdleSinceUtc = DateTime.MinValue;

        List<ArmyMemberTelemetry> wave2Members = members
            .Where(m => wave2Names.Contains(m.Username, StringComparer.OrdinalIgnoreCase))
            .Take(4)
            .ToList();

        if (wave2Members.Count == 0)
        {
            SaveConfig(config);
            return;
        }

        ArmyMemberTelemetry wave2Leader = wave2Members.FirstOrDefault(m =>
            !string.IsNullOrWhiteSpace(config.LeaderUsername)
            && string.Equals(m.Username, config.LeaderUsername, StringComparison.OrdinalIgnoreCase))
            ?? wave2Members[0];

        config.LeaderUsername = wave2Leader.Username;
        config.ActiveUltraSquadUsernames = wave2Members.Select(m => m.Username).ToList();
        config.ActiveUltraPresetId = wave2PresetId;
        SaveConfig(config);

        try
        {
            WriteUltraCfgForPreset(wave2PresetId, wave2OptionsStorage, wave2Roles);
        }
        catch { }

        // Park resting Wave-1 member(s) who are not in Wave 2
        foreach (ArmyMemberTelemetry resting in members.Where(m => !wave2Members.Any(w => w.Pid == m.Pid)))
        {
            SendTargetedCommand(resting.Pid, "ParkForUltra", new Dictionary<string, string>
            {
                ["parkMap"] = "battleon"
            });
        }

        ClearStaleUltraSyncFiles();

        if (wave2Members.Count >= 2)
        {
            string inviteTargets = string.Join(",", wave2Members.Where(m => m.Pid != wave2Leader.Pid).Select(m => m.Username));
            if (!string.IsNullOrWhiteSpace(inviteTargets))
                SendTargetedCommand(wave2Leader.Pid, "PartyInvite", new Dictionary<string, string> { ["targets"] = inviteTargets });
        }

        foreach (ArmyMemberTelemetry w2 in wave2Members)
        {
            ArmyRoleAssignment? role = wave2Roles.FirstOrDefault(r =>
                string.Equals(r.AccountUsername, w2.Username, StringComparison.OrdinalIgnoreCase));
            if (role != null)
            {
                SendTargetedCommand(w2.Pid, "ApplyRole", new Dictionary<string, string>
                {
                    ["role"] = role.RoleName,
                    ["className"] = role.ClassName,
                    ["weapon"] = role.WeaponName,
                    ["helm"] = role.HelmName,
                    ["cape"] = role.CapeName,
                    ["potion"] = role.PotionOrScroll,
                    ["skillMode"] = role.SkillMode
                });
            }
            SendTargetedCommand(w2.Pid, "RunScript", new Dictionary<string, string> { ["path"] = wave2Script });
        }

        AppendActivityLog($"[Ultra Wave 2] Wave 1 selesai! Otomatis lanjut Wave 2 ({Path.GetFileName(wave2Script)}) untuk carry akun ke-5: {string.Join(", ", wave2Members.Select(m => m.Username))}.");
    }

    private void EvaluateLeaderGroupAutomation(IScriptInterface bot, ArmySharedConfig config)
    {
        List<ArmyMemberTelemetry> members = ReadLiveMembers().Where(m => m.Playing).ToList();
        if (members.Count == 0)
            return;

        string curLeaderServer = ResolveCurrentServerName(bot);
        if (!string.IsNullOrWhiteSpace(curLeaderServer)
            && !string.Equals(config.LeaderServerName, curLeaderServer, StringComparison.OrdinalIgnoreCase))
        {
            config.LeaderServerName = curLeaderServer;
            SaveConfig(config);
        }

        // #4 Ready-Check Auto-Dispatch when all playing accounts are ready
        if (config.ReadyCheckActive && config.AutoStartWhenAllReady && !config.ReadyDispatched && members.All(m => m.IsReady))
        {
            config.ReadyDispatched = true;
            config.ReadyCheckActive = false;
            SaveConfig(config);

            if (!string.IsNullOrWhiteSpace(config.ReadyAutoStartScriptPath) && File.Exists(config.ReadyAutoStartScriptPath))
            {
                SendBroadcastCommand("RunScript", new Dictionary<string, string> { ["path"] = config.ReadyAutoStartScriptPath });
                _lazyLogger.Value.ScriptLog($"[Army ReadyCheck] Semua akun siap ({members.Count}/{members.Count})! Menjalankan script serentak...");
            }
            else
            {
                _lazyLogger.Value.ScriptLog($"[Army ReadyCheck] Semua akun siap ({members.Count}/{members.Count})!");
            }
        }

        // #6 Shared Goal completion advance
        if (config.SharedGoalEnabled && !config.GoalAllCompletedDispatched && members.All(m => m.GoalReached))
        {
            config.GoalAllCompletedDispatched = true;
            SaveConfig(config);
            _lazyLogger.Value.ScriptLog($"[Army SharedGoal] Seluruh anggota army ({members.Count}/{members.Count}) selesai '{config.GoalItemName}'!");

            if (!string.IsNullOrWhiteSpace(config.GoalNextScriptPath) && File.Exists(config.GoalNextScriptPath))
            {
                SendBroadcastCommand("RunScript", new Dictionary<string, string> { ["path"] = config.GoalNextScriptPath });
            }
        }

        // Staged sequential Story / Event Party Barrier
        EvaluateStagedChapterQueue(members, config);

        // Mandatory All-Account Ultra Class Roster Queue (+Snowball Carry Support)
        EvaluateMandatoryUltraClassQueue(members, config);

        // Optional Wave-2 Carry for 5th+ parked account after Wave-1 Ultra finishes
        EvaluateUltraWave2Transition(members, config);

        // Auto-advance Sticky Focus-First target & auto-finish Carry Support
        if (config.CarrySupportEnabled && !config.StagedQueueActive && !config.UltraClassQueueActive)
        {
            bool hasExplicit = config.CarryTargetUsernames.Count > 0;
            bool inGrace = _carryActivatedUtc != DateTime.MinValue && (DateTime.UtcNow - _carryActivatedUtc).TotalSeconds < 20;

            IEnumerable<ArmyMemberTelemetry> remaining = hasExplicit
                ? members.Where(m => config.CarryTargetUsernames.Contains(m.Username, StringComparer.OrdinalIgnoreCase)
                    && !HasCompletedCarryGoal(m, config)
                    && (m.ScriptRunning || inGrace))
                : members.Where(m => m.ScriptRunning);

            List<ArmyMemberTelemetry> orderedRemaining = OrderTargetsByQueue(remaining, config.CarryTargetUsernames);

            if (orderedRemaining.Count > 0)
            {
                _carryAllIdleSinceUtc = DateTime.MinValue;
                if (config.CarryFocusOneTargetAtATime)
                {
                    bool focusStillActive = !string.IsNullOrWhiteSpace(config.CarryActiveFocusUsername)
                        && orderedRemaining.Any(t => string.Equals(t.Username, config.CarryActiveFocusUsername, StringComparison.OrdinalIgnoreCase));
                    if (!focusStillActive)
                    {
                        config.CarryActiveFocusUsername = orderedRemaining[0].Username;
                        SaveConfig(config);
                        AppendActivityLog($"[Carry Queue] Fokus bantu {config.CarryActiveFocusUsername} dulu sampai selesai (sisa antrean: {orderedRemaining.Count} akun).");
                    }
                }
            }
            else
            {
                if (_carryAllIdleSinceUtc == DateTime.MinValue)
                {
                    _carryAllIdleSinceUtc = DateTime.UtcNow;
                }
                else if ((DateTime.UtcNow - _carryAllIdleSinceUtc).TotalSeconds >= 25)
                {
                    string taskLabel = config.CarryTaskName;
                    string nextScript = config.CarryNextScriptPath;
                    string nextUltraPresetId = config.CarryNextUltraPresetId;
                    List<ArmyRoleAssignment> nextUltraRoles = config.CarryNextUltraRoles?.ToList() ?? [];
                    List<string> nextTargets = config.CarryNextTargetUsernames
                        .Where(u => !string.IsNullOrWhiteSpace(u))
                        .ToList();
                    config.CarrySupportEnabled = false;
                    config.CarryTargetUsernames.Clear();
                    config.CarryActiveFocusUsername = string.Empty;
                    config.CarryTaskName = string.Empty;
                    config.CarryGoalItemName = string.Empty;
                    config.CarryGoalSlot = 0;
                    config.CarryGoalSlotValue = 0;
                    config.CarryNextScriptPath = string.Empty;
                    config.CarryNextTargetUsernames.Clear();
                    config.CarryPerUserGoalItems.Clear();
                    config.CarryNextUltraPresetId = string.Empty;
                    config.CarryNextUltraRoles.Clear();
                    SaveConfig(config);
                    AppendActivityLog($"Carry Support '{(string.IsNullOrWhiteSpace(taskLabel) ? "tim" : taskLabel)}' selesai otomatis.");
                    _carryAllIdleSinceUtc = DateTime.MinValue;

                    if (!string.IsNullOrWhiteSpace(nextScript) && File.Exists(nextScript))
                    {
                        bool isNextUltra = !string.IsNullOrWhiteSpace(nextUltraPresetId) || IsUltraScriptPath(nextScript);
                        if (isNextUltra && nextTargets.Count > 0)
                        {
                            List<ArmyMemberTelemetry> nextMembers = members
                                .Where(m => nextTargets.Contains(m.Username, StringComparer.OrdinalIgnoreCase))
                                .Take(4)
                                .ToList();

                            if (nextMembers.Count > 0)
                            {
                                List<string> squadNames = nextMembers.Select(m => m.Username).ToList();
                                ArmyMemberTelemetry ultraLeader = nextMembers.FirstOrDefault(m =>
                                    !string.IsNullOrWhiteSpace(config.LeaderUsername)
                                    && string.Equals(m.Username, config.LeaderUsername, StringComparison.OrdinalIgnoreCase))
                                    ?? nextMembers[0];

                                config.LeaderUsername = ultraLeader.Username;
                                config.ActiveUltraSquadUsernames = squadNames;
                                config.ActiveUltraPresetId = nextUltraPresetId;
                                config.UltraWave1DispatchedUtc = DateTime.UtcNow;
                                SaveConfig(config);

                                // Park any 5th+ helper account outside party & Ultra room before starting Ultra!
                                foreach (ArmyMemberTelemetry extra in members.Where(m => !nextMembers.Any(nm => nm.Pid == m.Pid)))
                                {
                                    SendTargetedCommand(extra.Pid, "ParkForUltra", new Dictionary<string, string>
                                    {
                                        ["parkMap"] = "battleon"
                                    });
                                }

                                ClearStaleUltraSyncFiles();

                                if (nextMembers.Count >= 2)
                                {
                                    string inviteTargets = string.Join(",", nextMembers.Where(m => m.Pid != ultraLeader.Pid).Select(m => m.Username));
                                    if (!string.IsNullOrWhiteSpace(inviteTargets))
                                        SendTargetedCommand(ultraLeader.Pid, "PartyInvite", new Dictionary<string, string> { ["targets"] = inviteTargets });
                                }

                                foreach (ArmyMemberTelemetry nm in nextMembers)
                                {
                                    ArmyRoleAssignment? role = nextUltraRoles.FirstOrDefault(r =>
                                        string.Equals(r.AccountUsername, nm.Username, StringComparison.OrdinalIgnoreCase));
                                    if (role != null)
                                    {
                                        SendTargetedCommand(nm.Pid, "ApplyRole", new Dictionary<string, string>
                                        {
                                            ["role"] = role.RoleName,
                                            ["className"] = role.ClassName,
                                            ["weapon"] = role.WeaponName,
                                            ["helm"] = role.HelmName,
                                            ["cape"] = role.CapeName,
                                            ["potion"] = role.PotionOrScroll,
                                            ["skillMode"] = role.SkillMode
                                        });
                                    }
                                    SendTargetedCommand(nm.Pid, "RunScript", new Dictionary<string, string> { ["path"] = nextScript });
                                }
                                AppendActivityLog($"Semua hero selesai difarming! Transisi Ultra {Path.GetFileName(nextScript)} untuk {nextMembers.Count} akun (akun tambahan diparkir).");
                            }
                        }
                        else if (nextTargets.Count > 0)
                        {
                            List<ArmyMemberTelemetry> nextMembers = members
                                .Where(m => nextTargets.Contains(m.Username, StringComparer.OrdinalIgnoreCase))
                                .ToList();
                            foreach (ArmyMemberTelemetry nm in nextMembers)
                                SendTargetedCommand(nm.Pid, "RunScript", new Dictionary<string, string> { ["path"] = nextScript });
                            AppendActivityLog($"Semua hero selesai difarming! Melanjutkan {Path.GetFileName(nextScript)} untuk {nextMembers.Count} akun...");
                        }
                        else
                        {
                            SendBroadcastCommand("RunScript", new Dictionary<string, string> { ["path"] = nextScript });
                            AppendActivityLog($"Semua hero selesai difarming! Otomatis melanjutkan ke {Path.GetFileName(nextScript)}...");
                        }
                    }
                }
            }
        }
        else if (!config.StagedQueueActive)
        {
            _carryAllIdleSinceUtc = DateTime.MinValue;
        }

        if (!config.GroupWatchdogEnabled)
            return;

        DateTime now = DateTime.UtcNow;

        // #8 Coordinated Wipe Reset (skip during Ultra Boss fights: Ultrasv2/v3 already handle in-room wipe respawn sync)
        bool anyUltraRunning = config.ActiveUltraSquadUsernames.Count > 0
            || members.Any(m => IsUltraScriptPath(m.LoadedScriptPath) || UltraFourManMaps.Contains(m.MapName));

        if (config.CoordinatedWipeResetEnabled
            && !anyUltraRunning
            && config.WipeDeathThreshold > 0
            && (now - _lastWipeResetUtc).TotalSeconds >= 30)
        {
            int wipedMembers = members.Count(m => m.RecentDeaths60s >= 1);
            if (wipedMembers >= config.WipeDeathThreshold)
            {
                _lastWipeResetUtc = now;
                ArmyMemberTelemetry? leader = members.FirstOrDefault(m =>
                    !string.IsNullOrWhiteSpace(config.LeaderUsername)
                    && string.Equals(m.Username, config.LeaderUsername, StringComparison.OrdinalIgnoreCase))
                    ?? members[0];

                Dictionary<string, string> resetParams = new()
                {
                    ["safeMap"] = "battleon",
                    ["resumeMap"] = string.IsNullOrWhiteSpace(config.GuardMap) ? leader.MapName : config.GuardMap,
                    ["resumeRoom"] = (config.GuardRoom > 0 ? config.GuardRoom : leader.RoomNumber).ToString(),
                    ["resumeCell"] = string.IsNullOrWhiteSpace(config.GuardCell) ? leader.Cell : config.GuardCell,
                    ["resumePad"] = string.IsNullOrWhiteSpace(config.GuardPad) ? leader.Pad : config.GuardPad
                };
                SendBroadcastCommand("CoordinatedReset", resetParams);
                _lazyLogger.Value.ScriptLog($"[Army Watchdog] Terdeteksi {wipedMembers} kematian! Menjalankan Coordinated Reset...");
            }
        }

        // #8 Per-tab Stall Recovery
        if (config.AutoRecoverStall)
        {
            int threshold = Math.Max(30, config.StallThresholdSeconds);
            foreach (ArmyMemberTelemetry m in members)
            {
                if (!m.ScriptRunning || m.ScriptPaused || m.StallSeconds < threshold)
                    continue;

                if (_relogCooldownByPid.TryGetValue(m.Pid, out DateTime lastAttempt)
                    && (now - lastAttempt).TotalSeconds < 60)
                    continue;

                _relogCooldownByPid[m.Pid] = now;
                SendTargetedCommand(m.Pid, "Relog", new Dictionary<string, string>
                {
                    ["reason"] = $"Army Group Watchdog: stuck {m.StallSeconds}s"
                });
            }
        }
    }

    private static bool IsStagedStepCompleteForMember(ArmyMemberTelemetry m, ArmyStagedChapterStep step)
    {
        return step.CheckSlot > 0
            && step.CheckValue > 0
            && m.TrackedSlotValues.TryGetValue(step.CheckSlot, out int v)
            && v >= step.CheckValue;
    }

    private void EvaluateStagedChapterQueue(List<ArmyMemberTelemetry> members, ArmySharedConfig config)
    {
        if (!config.StagedQueueActive || config.StagedChapters.Count == 0)
        {
            _stagedStepAllIdleSinceUtc = DateTime.MinValue;
            _stagedParticipantsWaitSinceUtc = DateTime.MinValue;
            return;
        }

        // Auto-rejoin any expected squad account that finished logging in or relogging
        if (config.StagedExpectedUsernames.Count > 0)
        {
            List<string> rejoined = [];
            foreach (ArmyMemberTelemetry m in members)
            {
                if (config.StagedExpectedUsernames.Contains(m.Username, StringComparer.OrdinalIgnoreCase)
                    && !config.StagedParticipantUsernames.Contains(m.Username, StringComparer.OrdinalIgnoreCase))
                {
                    config.StagedParticipantUsernames.Add(m.Username);
                    rejoined.Add(m.Username);
                }
            }

            if (rejoined.Count > 0)
            {
                SaveConfig(config);
                AppendActivityLog($"[Party Bertahap] {string.Join(", ", rejoined)} bergabung ke antrian party.");
            }
        }

        List<string> expectedParticipants = config.StagedParticipantUsernames
            .Where(u => !string.IsNullOrWhiteSpace(u))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (expectedParticipants.Count == 0 && config.StagedExpectedUsernames.Count > 0)
            return;

        List<ArmyMemberTelemetry> participants = expectedParticipants.Count > 0
            ? members.Where(m => expectedParticipants.Contains(m.Username, StringComparer.OrdinalIgnoreCase)).ToList()
            : members;

        if (expectedParticipants.Count > 0)
        {
            List<string> missingPlaying = expectedParticipants
                .Where(u => !members.Any(m => string.Equals(m.Username, u, StringComparison.OrdinalIgnoreCase)))
                .ToList();

            if (missingPlaying.Count > 0)
            {
                _stagedStepAllIdleSinceUtc = DateTime.MinValue;
                List<ArmyMemberTelemetry> allLive = ReadLiveMembers();
                bool anyStillPresentNotPlaying = missingPlaying.Any(u =>
                    allLive.Any(m => string.Equals(m.Username, u, StringComparison.OrdinalIgnoreCase)));

                if (anyStillPresentNotPlaying)
                {
                    _stagedParticipantsWaitSinceUtc = DateTime.MinValue;
                    return;
                }

                if (_stagedParticipantsWaitSinceUtc == DateTime.MinValue)
                {
                    _stagedParticipantsWaitSinceUtc = DateTime.UtcNow;
                    return;
                }

                if ((DateTime.UtcNow - _stagedParticipantsWaitSinceUtc).TotalSeconds < 90)
                    return;

                config.StagedParticipantUsernames = expectedParticipants
                    .Where(u => !missingPlaying.Contains(u, StringComparer.OrdinalIgnoreCase))
                    .ToList();
                SaveConfig(config);
                _stagedParticipantsWaitSinceUtc = DateTime.MinValue;
                AppendActivityLog($"[Party Bertahap] Melepas sementara {string.Join(", ", missingPlaying)} dari antrian karena offline >90 detik (otomatis gabung lagi saat online).");

                if (config.StagedParticipantUsernames.Count == 0 && config.StagedExpectedUsernames.Count > 0)
                    return;

                participants = config.StagedParticipantUsernames.Count > 0
                    ? members.Where(m => config.StagedParticipantUsernames.Contains(m.Username, StringComparer.OrdinalIgnoreCase)).ToList()
                    : members;
                if (participants.Count == 0)
                    return;
            }
            else
            {
                _stagedParticipantsWaitSinceUtc = DateTime.MinValue;
            }
        }

        if (config.StagedQueueDispatchedIndex != config.StagedQueueIndex)
        {
            int idx = Math.Max(0, config.StagedQueueIndex);
            while (idx < config.StagedChapters.Count)
            {
                ArmyStagedChapterStep candidate = config.StagedChapters[idx];
                bool fileExists = !string.IsNullOrWhiteSpace(candidate.ScriptPath) && File.Exists(candidate.ScriptPath);
                bool allDone = candidate.CheckSlot > 0 && candidate.CheckValue > 0
                    && participants.Count > 0
                    && participants.All(m => IsStagedStepCompleteForMember(m, candidate));
                if (fileExists && !allDone)
                    break;
                idx++;
            }

            if (idx >= config.StagedChapters.Count)
            {
                string qName = config.StagedQueueName;
                config.StagedQueueActive = false;
                config.StagedQueueDispatchedIndex = -1;
                config.StagedQueueIndex = 0;
                config.StagedChapters.Clear();
                config.StagedParticipantUsernames.Clear();
                config.StagedExpectedUsernames.Clear();
                config.CarrySupportEnabled = false;
                config.CarryTargetUsernames.Clear();
                config.CarryActiveFocusUsername = string.Empty;
                config.CarryTaskName = string.Empty;
                config.CarryGoalItemName = string.Empty;
                config.CarryGoalSlot = 0;
                config.CarryGoalSlotValue = 0;
                SaveConfig(config);
                AppendActivityLog($"[Party Bertahap] Seluruh chapter '{qName}' SELESAI untuk semua akun!");
                _stagedStepAllIdleSinceUtc = DateTime.MinValue;
                return;
            }

            ArmyStagedChapterStep step = config.StagedChapters[idx];
            List<ArmyMemberTelemetry> unfinished = step.CheckSlot > 0 && step.CheckValue > 0
                ? participants.Where(m => !IsStagedStepCompleteForMember(m, step)).ToList()
                : participants.ToList();

            config.StagedQueueIndex = idx;
            config.StagedQueueDispatchedIndex = idx;
            config.RoomGuardEnabled = false;
            config.CarrySupportEnabled = true;
            config.CarryTaskName = $"{config.StagedQueueName} ({idx + 1}/{config.StagedChapters.Count}: {step.Name})";
            config.CarryTargetUsernames = unfinished.Select(m => m.Username).ToList();
            config.CarryActiveFocusUsername = config.CarryTargetUsernames.FirstOrDefault() ?? string.Empty;
            config.CarryGoalItemName = string.Empty;
            config.CarryGoalSlot = step.CheckSlot;
            config.CarryGoalSlotValue = step.CheckValue;
            config.CarryNextScriptPath = string.Empty;
            if (step.CheckSlot > 0 && !config.ExtraTrackedSlots.Contains(step.CheckSlot))
                config.ExtraTrackedSlots.Add(step.CheckSlot);
            SaveConfig(config);

            foreach (ArmyMemberTelemetry runner in unfinished)
            {
                SendTargetedCommand(runner.Pid, "RunScript", new Dictionary<string, string>
                {
                    ["path"] = step.ScriptPath
                });
            }

            _stagedStepDispatchedUtc = DateTime.UtcNow;
            _stagedStepAllIdleSinceUtc = DateTime.MinValue;
            int helpersCount = participants.Count - unfinished.Count;
            AppendActivityLog($"[Party Bertahap {idx + 1}/{config.StagedChapters.Count}] '{step.Name}': {unfinished.Count} akun jalan, {helpersCount} akun bantu Carry (fokus {config.CarryActiveFocusUsername}).");
            return;
        }

        int curIdx = config.StagedQueueIndex;
        if (curIdx < 0 || curIdx >= config.StagedChapters.Count)
        {
            config.StagedQueueActive = false;
            config.StagedQueueDispatchedIndex = -1;
            config.StagedParticipantUsernames.Clear();
            config.StagedExpectedUsernames.Clear();
            SaveConfig(config);
            return;
        }

        ArmyStagedChapterStep curStep = config.StagedChapters[curIdx];
        bool allSlotsComplete = curStep.CheckSlot > 0 && curStep.CheckValue > 0
            && participants.Count > 0
            && participants.All(m => IsStagedStepCompleteForMember(m, curStep));

        if (allSlotsComplete)
        {
            AppendActivityLog($"[Party Bertahap {curIdx + 1}/{config.StagedChapters.Count}] '{curStep.Name}' tuntas! Lanjut chapter berikutnya...");
            config.StagedQueueIndex = curIdx + 1;
            SaveConfig(config);
            _stagedStepAllIdleSinceUtc = DateTime.MinValue;
            return;
        }

        if ((DateTime.UtcNow - _stagedStepDispatchedUtc).TotalSeconds >= 45)
        {
            bool anyRunnerActive = participants.Any(m =>
                config.CarryTargetUsernames.Contains(m.Username, StringComparer.OrdinalIgnoreCase) && m.ScriptRunning);

            if (anyRunnerActive)
            {
                _stagedStepAllIdleSinceUtc = DateTime.MinValue;
            }
            else
            {
                if (_stagedStepAllIdleSinceUtc == DateTime.MinValue)
                {
                    _stagedStepAllIdleSinceUtc = DateTime.UtcNow;
                }
                else if ((DateTime.UtcNow - _stagedStepAllIdleSinceUtc).TotalSeconds >= 12)
                {
                    AppendActivityLog($"[Party Bertahap {curIdx + 1}/{config.StagedChapters.Count}] '{curStep.Name}' selesai di semua runner → lanjut chapter berikutnya...");
                    config.StagedQueueIndex = curIdx + 1;
                    SaveConfig(config);
                    _stagedStepAllIdleSinceUtc = DateTime.MinValue;
                }
            }
        }
    }

    private ArmyMemberTelemetry BuildTelemetrySnapshot(
        IScriptInterface bot,
        ArmySharedConfig config,
        bool playing,
        bool relogging)
    {
        string username = string.Empty;
        string server = string.Empty;
        string mapName = string.Empty;
        string fullMap = string.Empty;
        int roomNum = 0;
        string cell = string.Empty;
        string pad = string.Empty;
        string className = string.Empty;
        int classRank = 0;
        bool alive = false;
        bool combat = false;
        bool isMember = false;
        int level = 0;
        int hp = 0;
        int maxHp = 0;
        int mp = 0;
        int maxMp = 0;
        bool scriptRunning = false;
        bool scriptPaused = false;
        string loadedPath = string.Empty;
        string loadedName = string.Empty;
        bool mapLoading = false;
        string targetName = string.Empty;
        int targetHp = 0;

        try
        {
            username = bot.Player.Username ?? string.Empty;
            server = ResolveCurrentServerName(bot);
            scriptRunning = bot.Manager.ScriptRunning;
            scriptPaused = bot.Manager.ScriptPaused;
            loadedPath = bot.Manager.LoadedScript ?? string.Empty;
            loadedName = string.IsNullOrWhiteSpace(loadedPath) ? string.Empty : Path.GetFileName(loadedPath);

            if (playing)
            {
                alive = bot.Player.Alive;
                combat = bot.Player.InCombat;
                isMember = bot.Player.IsMember;
                level = bot.Player.Level;
                hp = bot.Player.Health;
                maxHp = bot.Player.MaxHealth;
                mp = bot.Player.Mana;
                maxMp = bot.Player.MaxMana;
                cell = bot.Player.Cell ?? string.Empty;
                pad = bot.Player.Pad ?? string.Empty;
                className = bot.Player.CurrentClass?.Name ?? string.Empty;
                classRank = bot.Player.CurrentClassRank;
                mapName = bot.Map.Name ?? string.Empty;
                fullMap = bot.Map.FullName ?? mapName;
                roomNum = bot.Map.RoomNumber;
                mapLoading = bot.Map.Loading;

                if (combat)
                {
                    var tgt = bot.Player.Target;
                    if (tgt != null && !string.IsNullOrWhiteSpace(tgt.Name))
                    {
                        targetName = tgt.Name;
                        targetHp = tgt.HP;
                    }
                }
            }
        }
        catch { }

        int stallSec = playing ? Math.Max(0, (int)(DateTime.UtcNow - _lastActivityUtc).TotalSeconds) : 0;
        bool cmdBusy = _activeCommandBusy && !string.IsNullOrWhiteSpace(_activeCommandActivity);
        bool supportingAny = _supportModeActive || _carryModeActive;
        string status = ComputeStatus(playing, relogging, cmdBusy, alive, supportingAny, scriptRunning, scriptPaused, combat, stallSec, config.StallThresholdSeconds);

        bool isReady = false;
        string readyNote = string.Empty;
        if (config.ReadyCheckActive)
        {
            bool mapOk = string.IsNullOrWhiteSpace(config.ReadyMap)
                || (string.Equals(mapName, config.ReadyMap, StringComparison.OrdinalIgnoreCase)
                    && (config.ReadyRoom <= 0 || roomNum == config.ReadyRoom));
            bool cellOk = string.IsNullOrWhiteSpace(config.ReadyCell)
                || string.Equals(cell, config.ReadyCell, StringComparison.OrdinalIgnoreCase);
            bool hpOk = maxHp <= 0 || hp >= (int)(maxHp * 0.7);
            isReady = playing && alive && mapOk && cellOk && hpOk;
            readyNote = isReady ? "Ready" : (!playing ? "Offline" : (!alive ? "Dead" : (!mapOk ? "Moving map" : (!cellOk ? "Moving cell" : "Healing"))));
        }

        int goalHave = 0;
        int goalTarget = Math.Max(1, config.GoalTargetQty);
        bool goalReached = false;
        if (config.SharedGoalEnabled && !string.IsNullOrWhiteSpace(config.GoalItemName) && playing)
        {
            goalHave = GetTotalItemQuantity(bot, config.GoalItemName);
            goalReached = goalHave >= goalTarget;
        }

        long ramMb = 0;
        try { ramMb = Process.GetCurrentProcess().WorkingSet64 / (1024 * 1024); } catch { }
        bool headlessMode = false;
        try { headlessMode = bot.Options.HeadlessMode; } catch { }

        bool isBusy;
        string currentActivity;
        if (cmdBusy)
        {
            isBusy = true;
            currentActivity = _activeCommandActivity;
        }
        else if (relogging)
        {
            isBusy = true;
            currentActivity = "Relogin / pindah server...";
        }
        else if (!playing)
        {
            isBusy = false;
            currentActivity = "Offline / belum login";
        }
        else if (mapLoading)
        {
            isBusy = true;
            currentActivity = $"Loading map /{(string.IsNullOrWhiteSpace(mapName) ? "..." : mapName)}...";
        }
        else if (!alive)
        {
            isBusy = false;
            currentActivity = "Mati — menunggu respawn";
        }
        else if (_carryModeActive)
        {
            isBusy = true;
            currentActivity = combat && !string.IsNullOrWhiteSpace(targetName)
                ? $"Carry {_carryTargetUsername}: menyerang {targetName} (HP {targetHp:N0})"
                : $"Carry {_carryTargetUsername} di /{fullMap} [{cell}]";
        }
        else if (_supportModeActive)
        {
            isBusy = true;
            currentActivity = $"Support Mode di /{fullMap} (membantu tim)";
        }
        else if (config.ReadyCheckActive && !isReady)
        {
            isBusy = true;
            currentActivity = $"Ready-Check: {readyNote} → /{config.ReadyMap}-{config.ReadyRoom}";
        }
        else if (combat)
        {
            isBusy = true;
            currentActivity = !string.IsNullOrWhiteSpace(targetName)
                ? $"Menyerang {targetName} (HP {targetHp:N0})"
                : $"Dalam combat di /{fullMap}";
        }
        else if (scriptRunning && !scriptPaused)
        {
            isBusy = true;
            currentActivity = string.IsNullOrWhiteSpace(loadedName)
                ? $"Menjalankan script di /{fullMap}"
                : $"Menjalankan {loadedName} di /{fullMap}";
        }
        else if (scriptRunning && scriptPaused)
        {
            isBusy = false;
            currentActivity = string.IsNullOrWhiteSpace(loadedName) ? "Script di-pause" : $"Script di-pause ({loadedName})";
        }
        else
        {
            isBusy = false;
            currentActivity = $"Idle di /{fullMap} [{cell}] — siap";
        }

        return new ArmyMemberTelemetry
        {
            Pid = Environment.ProcessId,
            LastHeartbeatUtc = DateTime.UtcNow,
            Username = string.IsNullOrWhiteSpace(username) ? $"PID-{Environment.ProcessId}" : username,
            Playing = playing,
            Alive = alive,
            InCombat = combat,
            IsMember = isMember,
            Level = level,
            Hp = hp,
            MaxHp = maxHp,
            Mp = mp,
            MaxMp = maxMp,
            ServerName = server,
            MapName = mapName,
            FullMapName = fullMap,
            RoomNumber = roomNum,
            Cell = cell,
            Pad = pad,
            ClassName = className,
            ClassRank = classRank,
            ScriptRunning = scriptRunning,
            ScriptPaused = scriptPaused,
            LoadedScriptPath = loadedPath,
            LoadedScriptName = loadedName,
            Status = status,
            StallSeconds = stallSec,
            RecentDeaths60s = _recentDeathsUtc.Count,
            WorkingSetMb = ramMb,
            RoomGuardActive = config.RoomGuardEnabled,
            RoomGuardTargetMap = config.GuardMap,
            RoomGuardTargetRoom = config.GuardRoom,
            ReadyCheckActive = config.ReadyCheckActive,
            IsReady = isReady,
            ReadyNote = readyNote,
            Consumables = new Dictionary<string, int>(_cachedConsumables, StringComparer.OrdinalIgnoreCase),
            GoalItemName = config.GoalItemName,
            GoalHave = goalHave,
            GoalTarget = goalTarget,
            GoalReached = goalReached,
            SupportModeActive = _supportModeActive || _carryModeActive,
            CarryTargetUsername = _carryModeActive ? _carryTargetUsername : string.Empty,
            TrackedSlotValues = new Dictionary<int, int>(_cachedSlotValues),
            OwnedKeyItems = [.. _cachedOwnedItems],
            IsBusy = isBusy,
            CurrentActivity = currentActivity,
            ActivityUpdatedUtc = cmdBusy ? _activeCommandUpdatedUtc : DateTime.UtcNow,
            HeadlessMode = headlessMode
        };
    }

    private static string ComputeStatus(
        bool playing,
        bool relogging,
        bool cmdBusy,
        bool alive,
        bool supportMode,
        bool scriptRunning,
        bool scriptPaused,
        bool combat,
        int stallSeconds,
        int stallThreshold)
    {
        if (relogging)
            return "Relogging";
        if (!playing)
            return "Offline";
        if (!alive)
            return "Dead";
        if (cmdBusy)
            return "Syncing";
        if (supportMode)
            return "Supporting";
        if (scriptPaused)
            return "Paused";
        if (scriptRunning && stallSeconds >= Math.Max(30, stallThreshold))
            return "Stuck";
        if (scriptRunning || combat)
            return "Farming";
        return "Idle";
    }

    private static int GetTotalItemQuantity(IScriptInterface bot, string itemName)
    {
        int qty = 0;
        try
        {
            qty += bot.Inventory.GetQuantity(itemName);
            if (bot.Bank.Loaded)
                qty += bot.Bank.GetQuantity(itemName);
        }
        catch { }
        return qty;
    }

    private static ArmyMemberTelemetry? ResolveEffectiveLeader(List<ArmyMemberTelemetry> allLive, ArmySharedConfig config)
    {
        if (allLive.Count == 0)
            return null;

        if (!string.IsNullOrWhiteSpace(config.LeaderUsername))
        {
            ArmyMemberTelemetry? configured = allLive
                .Where(m => string.Equals(m.Username, config.LeaderUsername, StringComparison.OrdinalIgnoreCase)
                            && (m.Playing || (DateTime.UtcNow - m.LastHeartbeatUtc).TotalSeconds < 65))
                .OrderByDescending(m => m.Playing)
                .ThenByDescending(m => m.LastHeartbeatUtc)
                .ThenBy(m => m.Pid)
                .FirstOrDefault();
            if (configured != null)
                return configured;
        }

        return allLive
            .Where(m => m.Playing)
            .OrderBy(m => m.Pid)
            .FirstOrDefault();
    }

    private bool IsLeaderTab(IScriptInterface bot, ArmySharedConfig config)
    {
        try
        {
            string self = (bot.Player.Username ?? string.Empty).Trim();
            List<ArmyMemberTelemetry> allLive = ReadLiveMembers();
            if (allLive.Count == 0)
            {
                return !string.IsNullOrWhiteSpace(config.LeaderUsername)
                    && string.Equals(self, config.LeaderUsername, StringComparison.OrdinalIgnoreCase);
            }

            ArmyMemberTelemetry? effective = ResolveEffectiveLeader(allLive, config);
            return effective != null && effective.Pid == Environment.ProcessId;
        }
        catch
        {
            return false;
        }
    }

    private void ProcessPendingCommands(IScriptInterface bot, CancellationToken token)
    {
        // Fast O(1) sequence check in Rust Shared Memory: skip JSON deserialization completely when no new command arrived!
        if (KannaKiwekRustBridge.TryGetCommandSeq(0, out long liveBSeq))
        {
            if (liveBSeq > _lastBroadcastSeq && KannaKiwekRustBridge.TryReadCommandQueue(0, out ArmyCommandQueue shmBQueue))
            {
                foreach (ArmyCommandEnvelope cmd in shmBQueue.Commands.Where(c => c.Seq > _lastBroadcastSeq).OrderBy(c => c.Seq))
                {
                    _lastBroadcastSeq = cmd.Seq;
                    if ((DateTime.UtcNow - cmd.CreatedUtc) <= CommandExpiry)
                        DispatchCommand(bot, cmd, token);
                }
                if (shmBQueue.LastSeq > _lastBroadcastSeq)
                    _lastBroadcastSeq = shmBQueue.LastSeq;
            }
        }
        else
        {
            ArmyCommandQueue broadcastQueue = ReadCommandQueue(BroadcastCmdPath);
            foreach (ArmyCommandEnvelope cmd in broadcastQueue.Commands.Where(c => c.Seq > _lastBroadcastSeq).OrderBy(c => c.Seq))
            {
                _lastBroadcastSeq = cmd.Seq;
                if ((DateTime.UtcNow - cmd.CreatedUtc) <= CommandExpiry)
                    DispatchCommand(bot, cmd, token);
            }
            if (broadcastQueue.LastSeq > _lastBroadcastSeq)
                _lastBroadcastSeq = broadcastQueue.LastSeq;
        }

        if (KannaKiwekRustBridge.TryGetCommandSeq(Environment.ProcessId, out long liveTSeq))
        {
            if (liveTSeq > _lastTargetSeq && KannaKiwekRustBridge.TryReadCommandQueue(Environment.ProcessId, out ArmyCommandQueue shmTQueue))
            {
                foreach (ArmyCommandEnvelope cmd in shmTQueue.Commands.Where(c => c.Seq > _lastTargetSeq).OrderBy(c => c.Seq))
                {
                    _lastTargetSeq = cmd.Seq;
                    if ((DateTime.UtcNow - cmd.CreatedUtc) <= CommandExpiry)
                        DispatchCommand(bot, cmd, token);
                }
                if (shmTQueue.LastSeq > _lastTargetSeq)
                    _lastTargetSeq = shmTQueue.LastSeq;
            }
        }
        else
        {
            ArmyCommandQueue targetQueue = ReadCommandQueue(TargetCmdPath(Environment.ProcessId));
            foreach (ArmyCommandEnvelope cmd in targetQueue.Commands.Where(c => c.Seq > _lastTargetSeq).OrderBy(c => c.Seq))
            {
                _lastTargetSeq = cmd.Seq;
                if ((DateTime.UtcNow - cmd.CreatedUtc) <= CommandExpiry)
                    DispatchCommand(bot, cmd, token);
            }
            if (targetQueue.LastSeq > _lastTargetSeq)
                _lastTargetSeq = targetQueue.LastSeq;
        }
    }

    private void DispatchCommand(IScriptInterface bot, ArmyCommandEnvelope cmd, CancellationToken token)
    {
        if (string.Equals(cmd.Action, "OpenArmyHub", StringComparison.OrdinalIgnoreCase))
        {
            OpenArmyHubRequested?.Invoke();
            return;
        }

        _ = Task.Run(async () =>
        {
            bool acquired = false;
            try
            {
                await _commandGate.WaitAsync(token);
                acquired = true;
                await ExecuteCommandAsync(bot, cmd, token);
            }
            catch (OperationCanceledException)
            {
                // Ignore shutdown cancellation while waiting on command gate.
            }
            catch (Exception ex)
            {
                string u = string.Empty;
                try { u = bot.Player.Username ?? string.Empty; } catch { }
                string uLabel = string.IsNullOrWhiteSpace(u) ? $"PID-{Environment.ProcessId}" : u;
                AppendActivityLog($"[{uLabel}] ERROR {cmd.Action}: {ex.Message}");
                _lazyLogger.Value.ScriptLog($"[ArmyCmd] {cmd.Action} failed: {ex.Message}");
            }
            finally
            {
                if (acquired)
                {
                    try { _commandGate.Release(); } catch { }
                }
            }
        }, token);
    }

    private static async Task<bool> WaitUntilAliveInGameAsync(IScriptInterface bot, CancellationToken token, int maxWaitMs = 12000)
    {
        if (!IsPlayerInGame(bot))
            return false;

        int waited = 0;
        while (!token.IsCancellationRequested && IsPlayerInGame(bot) && !bot.Player.Alive && waited < maxWaitMs)
        {
            await Task.Delay(400, token);
            waited += 400;
        }
        return IsPlayerInGame(bot) && bot.Player.Alive;
    }

    private async Task ExecuteCommandAsync(IScriptInterface bot, ArmyCommandEnvelope cmd, CancellationToken token)
    {
        string action = cmd.Action;
        Dictionary<string, string> p = cmd.Params;
        string user = string.IsNullOrWhiteSpace(bot.Player.Username) ? $"PID-{Environment.ProcessId}" : bot.Player.Username;

        try
        {
            switch (action)
            {
                case "SyncServer":
                {
                    string targetServer = p.GetValueOrDefault("server", string.Empty).Trim();
                    if (!string.IsNullOrWhiteSpace(targetServer))
                        await ExecuteSyncServerAsync(bot, LoadConfig(), targetServer, isAuto: false);
                    break;
                }
                case "JoinRoom":
                {
                    string map = p.GetValueOrDefault("map", string.Empty);
                    int.TryParse(p.GetValueOrDefault("room", "0"), out int room);
                    string cell = p.GetValueOrDefault("cell", "Enter");
                    string pad = p.GetValueOrDefault("pad", "Spawn");
                    string targetUser = p.GetValueOrDefault("username", string.Empty);
                    if (!string.IsNullOrWhiteSpace(map) && await WaitUntilAliveInGameAsync(bot, token))
                    {
                        string dest = string.Equals(map, "house", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(targetUser)
                            ? $"house ({targetUser})"
                            : (room > 0 ? $"{map}-{room}" : map);
                        SetCommandActivity($"Menuju /{dest} [{cell}]...");
                        AppendActivityLog($"[{user}] Menuju /{dest} [{cell}]...");
                        SafeJoinMap(bot, map, room, cell, pad, targetUser);
                    }
                    break;
                }
                case "GotoPlayer":
                {
                    string leader = p.GetValueOrDefault("username", string.Empty);
                    if (!string.IsNullOrWhiteSpace(leader)
                        && !string.Equals(bot.Player.Username, leader, StringComparison.OrdinalIgnoreCase)
                        && await WaitUntilAliveInGameAsync(bot, token))
                    {
                        SetCommandActivity($"Goto ke {leader}...");
                        AppendActivityLog($"[{user}] Goto ke {leader}...");
                        bot.Player.Goto(leader);
                    }
                    break;
                }
                case "ParkForUltra":
                {
                    if (!IsPlayerInGame(bot))
                        break;
                    CancelActivePlaylist();
                    SetCommandActivity("Parkir di luar party & room Ultra...");
                    if (bot.Manager.ScriptRunning)
                    {
                        try { await bot.Manager.StopScript(); } catch { }
                        await Task.Delay(300, token);
                    }
                    if (GetCurrentPartyId(bot) > 0)
                    {
                        try { bot.Send.Packet("%xt%zm%gp%1%pl%"); } catch { }
                        _lastPartyPacketUtc = DateTime.UtcNow;
                        lock (_partyStateLock) { _packetPartyMembers.Clear(); }
                        await Task.Delay(600, token);
                    }
                    // Wait briefly if currently dead/respawning before joining park map
                    for (int w = 0; w < 22 && !bot.Player.Alive && !token.IsCancellationRequested; w++)
                        await Task.Delay(500, token);
                    string parkMap = p.GetValueOrDefault("parkMap", "battleon");
                    if (UltraFourManMaps.Contains(bot.Map.Name ?? string.Empty)
                        || (!string.IsNullOrWhiteSpace(parkMap) && !PrepSafeMaps.Contains(bot.Map.Name ?? string.Empty)))
                    {
                        SafeJoinMap(bot, string.IsNullOrWhiteSpace(parkMap) ? "battleon" : parkMap, 0, "Enter", "Spawn");
                    }
                    AppendActivityLog($"[{user}] Diparkir di luar party & room Ultra (kapasitas Ultra maks 4 akun).");
                    break;
                }
                case "PartyInvite":
                {
                    if (!IsPlayerInGame(bot))
                        break;
                    string targets = p.GetValueOrDefault("targets", string.Empty);
                    string selfUser = (bot.Player.Username ?? string.Empty).Trim();
                    ArmySharedConfig partyCfg = LoadConfig();

                    // If this Leader is currently a non-owner inside an old party, leave it first before inviting
                    int curPid = GetCurrentPartyId(bot);
                    string curOwner = GetCurrentPartyOwner(bot);
                    if (curPid > 0 && !string.IsNullOrWhiteSpace(curOwner)
                        && !string.Equals(curOwner, selfUser, StringComparison.OrdinalIgnoreCase))
                    {
                        try { bot.Send.Packet("%xt%zm%gp%1%pl%"); } catch { }
                        _lastPartyPacketUtc = DateTime.UtcNow;
                        lock (_partyStateLock) { _packetPartyMembers.Clear(); }
                        await Task.Delay(2000, token);
                    }
                    else if (curPid > 0 && partyCfg.ActiveUltraSquadUsernames.Count > 0)
                    {
                        // Kick any non-Ultra extra member still inside this leader's party before inviting the 4-man Ultra squad
                        HashSet<string> curMembers = GetCurrentPartyMembers(bot);
                        foreach (string existingMember in curMembers)
                        {
                            if (token.IsCancellationRequested)
                                break;
                            if (string.Equals(existingMember, selfUser, StringComparison.OrdinalIgnoreCase)
                                || partyCfg.ActiveUltraSquadUsernames.Contains(existingMember, StringComparer.OrdinalIgnoreCase))
                                continue;

                            double elapsedMs = (DateTime.UtcNow - _lastPartyPacketUtc).TotalMilliseconds;
                            if (elapsedMs < 2200)
                                await Task.Delay((int)Math.Ceiling(2200 - elapsedMs), token);

                            try { bot.Send.Packet($"%xt%zm%gp%1%pk%{existingMember}%"); } catch { }
                            _lastPartyPacketUtc = DateTime.UtcNow;
                            lock (_partyStateLock) { _packetPartyMembers.Remove(existingMember); }
                        }
                    }

                    List<string> invitedNames = [];
                    foreach (string name in targets.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    {
                        if (token.IsCancellationRequested)
                            break;
                        if (string.Equals(name, selfUser, StringComparison.OrdinalIgnoreCase))
                            continue;

                        HashSet<string> inMyParty = GetCurrentPartyMembers(bot);
                        if (inMyParty.Contains(name))
                            continue;

                        // Respect AQW ~2.0s server action cooldown between /pi packets to prevent "Please slow down"
                        double elapsedMs = (DateTime.UtcNow - _lastPartyPacketUtc).TotalMilliseconds;
                        if (elapsedMs < 2200)
                            await Task.Delay((int)Math.Ceiling(2200 - elapsedMs), token);

                        SetCommandActivity($"Mengundang {name} ke Party...");
                        bot.Send.Packet($"%xt%zm%gp%1%pi%{name}%");
                        DateTime sentNow = DateTime.UtcNow;
                        _lastPartyPacketUtc = sentNow;
                        lock (_partyStateLock)
                            _peerInviteHistory[name] = (sentNow, 1);
                        invitedNames.Add(name);
                    }

                    if (invitedNames.Count > 0)
                        AppendActivityLog($"[{user}] Mengirim Party Invite ke {string.Join(", ", invitedNames)}.");
                    break;
                }
                case "ApplyRole":
                {
                    if (!await WaitUntilAliveInGameAsync(bot, token))
                        break;
                    string roleName = p.GetValueOrDefault("role", string.Empty);
                    string className = p.GetValueOrDefault("className", string.Empty);
                    SetCommandActivity($"Equip Role {roleName} ({className})...");
                    AppendActivityLog($"[{user}] Equip Role {roleName} ({className})...");
                    ApplyRoleEquipment(bot, p);
                    break;
                }
                case "RunScript":
                {
                    CancelActivePlaylist();
                    string path = p.GetValueOrDefault("path", string.Empty);
                    if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
                    {
                        string scriptFile = Path.GetFileName(path);
                        SetCommandActivity($"Memulai script {scriptFile}...");
                        AppendActivityLog($"[{user}] Memulai {scriptFile}...");
                        if (bot.Manager.ScriptRunning)
                        {
                            await bot.Manager.StopScript();
                            await Task.Delay(350, token);
                        }
                        bot.Manager.SetLoadedScript(path);
                        await bot.Manager.StartScript();
                    }
                    break;
                }
                case "RunScriptPlaylist":
                {
                    CancelActivePlaylist();
                    string rawPaths = p.GetValueOrDefault("paths", string.Empty);
                    List<string> scripts = rawPaths
                        .Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                        .Where(File.Exists)
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .ToList();

                    if (scripts.Count == 0)
                        break;

                    CancellationTokenSource playlistCts = CancellationTokenSource.CreateLinkedTokenSource(token);
                    CancellationTokenSource? prevCts = Interlocked.Exchange(ref _playlistCts, playlistCts);
                    try { prevCts?.Cancel(); prevCts?.Dispose(); } catch { }

                    CancellationToken plToken = playlistCts.Token;
                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            AppendActivityLog($"[{user}] Menjalankan playlist ({scripts.Count} script)...");
                            for (int i = 0; i < scripts.Count && !plToken.IsCancellationRequested; i++)
                            {
                                string scriptPath = scripts[i];
                                string scriptFile = Path.GetFileName(scriptPath);
                                SetCommandActivity($"Playlist {i + 1}/{scripts.Count}: {scriptFile}");
                                AppendActivityLog($"[{user}] Playlist {i + 1}/{scripts.Count}: {scriptFile}");

                                if (bot.Manager.ScriptRunning)
                                {
                                    await bot.Manager.StopScript();
                                    await Task.Delay(350, plToken);
                                }

                                bot.Manager.SetLoadedScript(scriptPath);
                                await bot.Manager.StartScript();

                                // Wait until script actually starts or finishes quickly
                                int startWait = 0;
                                while (!plToken.IsCancellationRequested && !bot.Manager.ScriptRunning && startWait < 12)
                                {
                                    await Task.Delay(250, plToken);
                                    startWait++;
                                }

                                while (!plToken.IsCancellationRequested && bot.Manager.ScriptRunning)
                                {
                                    await Task.Delay(750, plToken);
                                }

                                if (i + 1 < scripts.Count && !plToken.IsCancellationRequested)
                                    await Task.Delay(500, plToken);
                            }

                            if (!plToken.IsCancellationRequested)
                                AppendActivityLog($"[{user}] Playlist selesai ({scripts.Count}/{scripts.Count} script).");
                        }
                        catch (OperationCanceledException) { }
                        catch (Exception ex)
                        {
                            AppendActivityLog($"[{user}] Playlist error: {ex.Message}");
                        }
                    }, plToken);
                    break;
                }
                case "StopScript":
                {
                    CancelActivePlaylist();
                    SetCommandActivity("Menghentikan script...");
                    _carryModeActive = false;
                    _carryTargetUsername = string.Empty;
                    _supportModeActive = false;
                    if (bot.Manager.ScriptRunning)
                        await bot.Manager.StopScript();
                    try { bot.Auto.Stop(); } catch { }
                    AppendActivityLog($"[{user}] Script dihentikan.");
                    break;
                }
                case "PauseScript":
                {
                    if (bot.Manager.ScriptRunning)
                        await bot.Manager.SetPausedAsync(true);
                    break;
                }
                case "ResumeScript":
                {
                    if (bot.Manager.ScriptRunning)
                        await bot.Manager.SetPausedAsync(false);
                    break;
                }
                case "RestAll":
                {
                    if (await WaitUntilAliveInGameAsync(bot, token))
                    {
                        SetCommandActivity("Beristirahat / healing...");
                        bot.Player.Rest(true);
                    }
                    break;
                }
                case "Relog":
                {
                    SetCommandActivity("Relogin tab...");
                    AppendActivityLog($"[{user}] Relogin...");
                    if (bot.Manager.ScriptRunning)
                        await bot.Manager.StopScript();
                    bot.Servers.Relogin();
                    break;
                }
                case "CoordinatedReset":
                {
                    if (!await WaitUntilAliveInGameAsync(bot, token))
                        break;

                    SetCommandActivity("Coordinated Reset: healing di /battleon...");
                    AppendActivityLog($"[{user}] Coordinated Reset: healing di /battleon...");
                    bool hadPausedScript = false;
                    if (bot.Manager.ScriptRunning && !bot.Manager.ScriptPaused)
                    {
                        await bot.Manager.SetPausedAsync(true);
                        hadPausedScript = true;
                    }

                    string safeMap = p.GetValueOrDefault("safeMap", "battleon");
                    string resumeMap = p.GetValueOrDefault("resumeMap", string.Empty);
                    int.TryParse(p.GetValueOrDefault("resumeRoom", "0"), out int resumeRoom);
                    string resumeCell = p.GetValueOrDefault("resumeCell", "Enter");
                    string resumePad = p.GetValueOrDefault("resumePad", "Spawn");

                    SafeJoinMap(bot, safeMap, 0, "Enter", "Spawn");
                    bot.Player.Rest(true);
                    await Task.Delay(3000, token);

                    if (!string.IsNullOrWhiteSpace(resumeMap))
                    {
                        string dest = resumeRoom > 0 ? $"{resumeMap}-{resumeRoom}" : resumeMap;
                        SetCommandActivity($"Coordinated Reset: kembali ke /{dest}...");
                        SafeJoinMap(bot, resumeMap, resumeRoom, resumeCell, resumePad);
                    }

                    if (hadPausedScript && bot.Manager.ScriptRunning)
                        await bot.Manager.SetPausedAsync(false);
                    break;
                }
                case "RestockEnrage":
                {
                    if (!await WaitUntilAliveInGameAsync(bot, token))
                        break;
                    SetCommandActivity("Menuju /spellcraft untuk restock...");
                    AppendActivityLog($"[{user}] Menuju /spellcraft (restock Scroll/Potion)...");
                    SafeJoinMap(bot, "spellcraft", 0, "Enter", "Spawn");
                    _lazyLogger.Value.ScriptLog("[Army Pre-Flight] Masuk /spellcraft untuk restock Scroll of Enrage / Potion.");
                    break;
                }
                case "SmartEnhanceNow":
                {
                    if (!await WaitUntilAliveInGameAsync(bot, token))
                        break;
                    SetCommandActivity("Menyesuaikan Class & Smart Enhance...");
                    PreparePreQuestLoadoutAndRoom(p.GetValueOrDefault("scriptPath", string.Empty));
                    break;
                }
                case "GatherToLeader":
                {
                    if (!await WaitUntilAliveInGameAsync(bot, token))
                        break;
                    string map = p.GetValueOrDefault("map", string.Empty);
                    int.TryParse(p.GetValueOrDefault("room", "0"), out int room);
                    string cell = p.GetValueOrDefault("cell", "Enter");
                    string pad = p.GetValueOrDefault("pad", "Spawn");
                    string leaderName = p.GetValueOrDefault("leader", string.Empty);
                    if (!string.IsNullOrWhiteSpace(map) && !string.Equals(user, leaderName, StringComparison.OrdinalIgnoreCase))
                    {
                        SetCommandActivity($"Kumpul ke Leader {leaderName} di /{map}-{room}...");
                        AppendActivityLog($"[{user}] Kumpul ke Leader {leaderName} di /{map}{(room > 0 ? $"-{room}" : "")} [{cell}]...");
                        SafeJoinMap(bot, map, room, cell, pad, leaderName);
                    }
                    break;
                }
                case "ParkPartySafeRoom":
                {
                    if (!await WaitUntilAliveInGameAsync(bot, token))
                        break;
                    int.TryParse(p.GetValueOrDefault("room", "0"), out int safeRoom);
                    if (bot.Manager.ScriptRunning)
                        await bot.Manager.StopScript();
                    try { bot.Auto.Stop(); } catch { }
                    string dest = safeRoom > 0 ? $"yulgar-{safeRoom}" : "yulgar";
                    SetCommandActivity($"Parkir Party di /{dest}...");
                    AppendActivityLog($"[{user}] Parkir & istirahat di /{dest}.");
                    SafeJoinMap(bot, "yulgar", safeRoom, "Enter", "Spawn");
                    try { bot.Player.Rest(true); } catch { }
                    break;
                }
                case "SetHeadlessMode":
                {
                    string mode = p.GetValueOrDefault("mode", "toggle").Trim();
                    bool newVal = string.Equals(mode, "true", StringComparison.OrdinalIgnoreCase)
                        ? true
                        : string.Equals(mode, "false", StringComparison.OrdinalIgnoreCase)
                            ? false
                            : !bot.Options.HeadlessMode;
                    try { bot.Options.HeadlessMode = newVal; } catch { }
                    AppendActivityLog($"[{user}] Headless Mode {(newVal ? "ON (hemat CPU/GPU)" : "OFF (layar aktif)")}.");
                    break;
                }
                case "TrimMemoryNow":
                {
                    try
                    {
                        IMemoryGuardService? memGuard = CommunityToolkit.Mvvm.DependencyInjection.Ioc.Default.GetService<IMemoryGuardService>();
                        bool inUltra = UltraFourManMaps.Contains(bot.Map.Name ?? string.Empty) && bot.Player.InCombat;
                        if (memGuard != null)
                            memGuard.TrimNow(aggressive: !inUltra);
                        else
                            Skua.Core.Utils.MemoryUtils.TrimWorkingSet(!inUltra);
                        long afterMb = Process.GetCurrentProcess().WorkingSet64 / (1024 * 1024);
                        AppendActivityLog($"[{user}] RAM di-trim → {afterMb} MB.");
                    }
                    catch { }
                    break;
                }
            }
        }
        finally
        {
            ClearCommandActivity();
        }
    }

    private static void SafeJoinMap(IScriptInterface bot, string mapName, int roomNumber, string cell, string pad, string? targetUsername = null)
    {
        mapName = (mapName ?? string.Empty).Trim();
        cell = string.IsNullOrWhiteSpace(cell) ? "Enter" : cell.Trim();
        pad = string.IsNullOrWhiteSpace(pad) ? "Spawn" : pad.Trim();

        if (string.IsNullOrWhiteSpace(mapName) || !bot.Player.Playing)
            return;

        try { if (bot.Auto.IsRunning) bot.Auto.Stop(); } catch { }

        if (string.Equals(mapName, "house", StringComparison.OrdinalIgnoreCase))
        {
            if (!string.IsNullOrWhiteSpace(targetUsername))
            {
                string owner = targetUsername.Trim();
                try { bot.Send.Packet($"%xt%zm%house%1%{owner}%"); } catch { }
                for (int i = 0; i < 20; i++)
                {
                    Thread.Sleep(250);
                    if (bot.Map.Loaded && string.Equals(bot.Map.Name, "house", StringComparison.OrdinalIgnoreCase))
                        break;
                }
                if (!string.Equals(bot.Map.Name, "house", StringComparison.OrdinalIgnoreCase))
                {
                    try { bot.Player.Goto(owner); Thread.Sleep(1200); } catch { }
                }
                if (string.Equals(bot.Map.Name, "house", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(bot.Player.Cell, cell, StringComparison.OrdinalIgnoreCase))
                {
                    try { bot.Map.Jump(cell, pad, false); } catch { }
                }
            }
            return;
        }

        bool sameMap = string.Equals(bot.Map.Name, mapName, StringComparison.OrdinalIgnoreCase);
        bool sameRoom = roomNumber <= 0 || bot.Map.RoomNumber == roomNumber;
        if (sameMap && sameRoom)
        {
            if (!string.Equals(bot.Player.Cell, cell, StringComparison.OrdinalIgnoreCase))
            {
                try { bot.Map.Jump(cell, pad, false); } catch { }
            }
            return;
        }

        if (bot.Player.InCombat)
        {
            try
            {
                bot.Map.Jump(bot.Player.Cell, bot.Player.Pad, false);
                Thread.Sleep(400);
            }
            catch { }
        }

        string dest = roomNumber > 0 ? $"{mapName}-{roomNumber}" : mapName;
        try { bot.Map.JoinPacket(dest, "Enter", "Spawn"); } catch { }

        for (int i = 0; i < 20; i++)
        {
            Thread.Sleep(250);
            if (bot.Map.Loaded
                && string.Equals(bot.Map.Name, mapName, StringComparison.OrdinalIgnoreCase)
                && (roomNumber <= 0 || bot.Map.RoomNumber == roomNumber))
            {
                break;
            }
        }

        if (!string.Equals(bot.Map.Name, mapName, StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrWhiteSpace(targetUsername))
        {
            try
            {
                bot.Player.Goto(targetUsername.Trim());
                Thread.Sleep(1500);
            }
            catch { }
        }

        if (string.Equals(bot.Map.Name, mapName, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(bot.Player.Cell, cell, StringComparison.OrdinalIgnoreCase))
        {
            try { bot.Map.Jump(cell, pad, false); } catch { }
        }
    }

    private void ApplyRoleEquipment(IScriptInterface bot, Dictionary<string, string> p)
    {
        string roleName = p.GetValueOrDefault("role", string.Empty);
        string className = p.GetValueOrDefault("className", string.Empty).Trim();
        if (string.Equals(className, "Lord Of Order", StringComparison.OrdinalIgnoreCase))
            className = "Lord of Order";
        string weapon = p.GetValueOrDefault("weapon", string.Empty);
        string helm = p.GetValueOrDefault("helm", string.Empty);
        string cape = p.GetValueOrDefault("cape", string.Empty);
        string potion = p.GetValueOrDefault("potion", string.Empty);
        string skillMode = p.GetValueOrDefault("skillMode", "Base");

        string[] explicitItems = new[] { className, weapon, helm, cape, potion }
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        try
        {
            if (!bot.Bank.Loaded)
                bot.Bank.Load(true);
            int bankWait = 0;
            while (bot.Bank.Items.Count == 0 && bankWait < 10)
            {
                Thread.Sleep(250);
                bankWait++;
            }
        }
        catch { }

        if (string.IsNullOrWhiteSpace(weapon))
        {
            foreach (string boostWpn in F2pBoostWeapons)
            {
                try
                {
                    if (bot.Inventory.Contains(boostWpn, 1) || (bot.Bank.Loaded && bot.Bank.Contains(boostWpn, 1)))
                    {
                        weapon = boostWpn;
                        break;
                    }
                }
                catch { }
            }
        }

        string[] items = explicitItems
            .Concat(string.IsNullOrWhiteSpace(weapon) ? [] : new[] { weapon })
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        foreach (string item in items)
        {
            try
            {
                if (!bot.Inventory.Contains(item, 1) && bot.Bank.Loaded && bot.Bank.Contains(item, 1))
                    bot.Bank.EnsureToInventory(item, false);
            }
            catch { }
        }

        foreach (string equipName in new[] { className, weapon, helm, cape })
        {
            if (string.IsNullOrWhiteSpace(equipName))
                continue;
            try
            {
                if (bot.Inventory.Contains(equipName, 1))
                    bot.Inventory.EquipItem(equipName);
            }
            catch { }
        }

        if (!string.IsNullOrWhiteSpace(potion))
        {
            try
            {
                if (bot.Inventory.Contains(potion, 1))
                    bot.Inventory.EquipUsableItem(potion);
            }
            catch { }
        }

        if (!string.IsNullOrWhiteSpace(className))
        {
            try
            {
                string resolvedMode = string.IsNullOrWhiteSpace(skillMode) || string.Equals(skillMode, "Base", StringComparison.OrdinalIgnoreCase)
                    ? ResolveOptimalSkillMode(className, "Solo")
                    : skillMode;
                bot.Skills.LoadAdvanced(className, resolvedMode, autoEquip: true);
            }
            catch { }
        }

        _lazyLogger.Value.ScriptLog($"[Army Comp] Applied Role '{roleName}': Class={className}, Consumable={potion}");
    }

    private void EvaluatePartyKeepAliveAndIdleFollow(IScriptInterface bot, ArmySharedConfig config)
    {
        try
        {
            DateTime now = DateTime.UtcNow;
            List<ArmyMemberTelemetry> allLive = ReadLiveMembers();
            List<ArmyMemberTelemetry> peers = allLive.Where(m => m.Playing).ToList();
            if (peers.Count < 2)
                return;

            // Keep private room flags synchronized in-memory
            if (config.PrivatePartyRoomEnabled)
            {
                int roomNr = config.PrivatePartyRoomNumber >= 1000 ? config.PrivatePartyRoomNumber : 45821;
                try
                {
                    bot.Options.PrivateRooms = true;
                    bot.Options.PrivateNumber = roomNr;
                }
                catch { }
            }

            string self = (bot.Player.Username ?? string.Empty).Trim();
            bool hasUltraSquadRestriction = config.ActiveUltraSquadUsernames.Count > 0;
            bool selfInUltraSquad = !hasUltraSquadRestriction
                || config.ActiveUltraSquadUsernames.Contains(self, StringComparer.OrdinalIgnoreCase);

            // 1. Leader smart Party Keep-Alive: ONLY invites missing peers (never already-in-party members)
            //    and sends at most 1 invite every 6s to guarantee zero "Please slow down" rate-limit spam!
            if (IsLeaderTab(bot, config))
            {
                if (!config.PartyKeepAliveEnabled)
                    return;

                if ((now - _lastPartyKeepAliveUtc).TotalSeconds < 6 || (now - _lastPartyPacketUtc).TotalSeconds < 3.0)
                    return;
                _lastPartyKeepAliveUtc = now;

                int myPartyId = GetCurrentPartyId(bot);
                string myPartyOwner = GetCurrentPartyOwner(bot);
                HashSet<string> inMyParty = GetCurrentPartyMembers(bot);

                // Clear invite backoff for anyone who is confirmed inside our party
                lock (_partyStateLock)
                {
                    foreach (string m in inMyParty)
                        _peerInviteHistory.Remove(m);
                }

                // If newly chosen Leader is still a non-owner member in an old leader's party, leave first —
                // UNLESS that party belongs to the configured Leader who is still present in allLive.
                if (myPartyId > 0 && !string.IsNullOrWhiteSpace(myPartyOwner)
                    && !string.Equals(myPartyOwner, self, StringComparison.OrdinalIgnoreCase))
                {
                    bool ownerIsConfiguredLeaderStillLive = !string.IsNullOrWhiteSpace(config.LeaderUsername)
                        && string.Equals(myPartyOwner, config.LeaderUsername, StringComparison.OrdinalIgnoreCase)
                        && allLive.Any(m => string.Equals(m.Username, config.LeaderUsername, StringComparison.OrdinalIgnoreCase));
                    if (!ownerIsConfiguredLeaderStillLive)
                    {
                        try { bot.Send.Packet("%xt%zm%gp%1%pl%"); } catch { }
                        _lastPartyPacketUtc = now;
                        lock (_partyStateLock) { _packetPartyMembers.Clear(); }
                        return;
                    }
                }

                // When an Ultra 4-man squad is active, remove any 5th+ non-squad member from our party
                if (hasUltraSquadRestriction && myPartyId > 0)
                {
                    string? nonSquadMember = inMyParty.FirstOrDefault(m =>
                        !string.Equals(m, self, StringComparison.OrdinalIgnoreCase)
                        && !config.ActiveUltraSquadUsernames.Contains(m, StringComparer.OrdinalIgnoreCase));
                    if (!string.IsNullOrWhiteSpace(nonSquadMember))
                    {
                        try { bot.Send.Packet($"%xt%zm%gp%1%pk%{nonSquadMember}%"); } catch { }
                        _lastPartyPacketUtc = now;
                        lock (_partyStateLock) { _packetPartyMembers.Remove(nonSquadMember); }
                        return;
                    }
                }

                string myServer = ResolveCurrentServerName(bot);
                ArmyMemberTelemetry? nextToInvite = null;
                int nextAttempts = 0;

                foreach (ArmyMemberTelemetry peer in peers)
                {
                    if (string.IsNullOrWhiteSpace(peer.Username)
                        || string.Equals(peer.Username, self, StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (hasUltraSquadRestriction
                        && !config.ActiveUltraSquadUsernames.Contains(peer.Username, StringComparer.OrdinalIgnoreCase))
                        continue;
                    if (!string.IsNullOrWhiteSpace(myServer) && !string.IsNullOrWhiteSpace(peer.ServerName)
                        && !string.Equals(myServer, peer.ServerName, StringComparison.OrdinalIgnoreCase))
                        continue;

                    // Skip if already in our party!
                    if (inMyParty.Contains(peer.Username))
                        continue;

                    bool onCooldown = false;
                    int attempts = 0;
                    lock (_partyStateLock)
                    {
                        if (_peerInviteHistory.TryGetValue(peer.Username, out var hist))
                        {
                            attempts = hist.Attempts;
                            double waitSec = attempts >= 2 ? 60.0 : 25.0;
                            if ((now - hist.LastInviteUtc).TotalSeconds < waitSec)
                                onCooldown = true;
                        }
                    }
                    if (onCooldown)
                        continue;

                    nextToInvite = peer;
                    nextAttempts = attempts + 1;
                    break;
                }

                if (nextToInvite != null)
                {
                    try
                    {
                        bot.Send.Packet($"%xt%zm%gp%1%pi%{nextToInvite.Username}%");
                        _lastPartyPacketUtc = now;
                        lock (_partyStateLock)
                            _peerInviteHistory[nextToInvite.Username] = (now, nextAttempts);
                    }
                    catch { }
                }
                return;
            }

            // 1b. Non-Leader: if parked outside active 4-man Ultra squad, leave Ultra party & never chase into Ultra room
            if (!selfInUltraSquad)
            {
                if ((now - _lastWrongPartyLeaveUtc).TotalSeconds >= 15 && GetCurrentPartyId(bot) > 0)
                {
                    _lastWrongPartyLeaveUtc = now;
                    lock (_partyStateLock) { _packetPartyMembers.Clear(); }
                    try { bot.Send.Packet("%xt%zm%gp%1%pl%"); } catch { }
                    AppendActivityLog($"[{self}] Keluar dari party karena sedang parkir di luar squad Ultra 4-pemain.");
                }
                return;
            }

            // 1c. Non-Leader: if stuck inside an old/wrong party that doesn't include current Leader,
            //     confirm across 2 consecutive checks (>=10s apart) with a readable partyOwner before leaving.
            ArmyMemberTelemetry? leader = ResolveEffectiveLeader(allLive, config);

            if (config.PartyKeepAliveEnabled && leader != null && !string.IsNullOrWhiteSpace(leader.Username))
            {
                int myPartyId = GetCurrentPartyId(bot);
                if (myPartyId <= 0)
                {
                    _wrongPartyConfirmCount = 0;
                }
                else
                {
                    string myPartyOwner = GetCurrentPartyOwner(bot);
                    HashSet<string> inMyParty = GetCurrentPartyMembers(bot);
                    bool leaderInMyParty = string.Equals(myPartyOwner, leader.Username, StringComparison.OrdinalIgnoreCase)
                        || inMyParty.Contains(leader.Username);

                    if (leaderInMyParty || string.IsNullOrWhiteSpace(myPartyOwner))
                    {
                        _wrongPartyConfirmCount = 0;
                    }
                    else if ((now - _lastWrongPartyCheckUtc).TotalSeconds >= 10)
                    {
                        _lastWrongPartyCheckUtc = now;
                        _wrongPartyConfirmCount++;
                        if (_wrongPartyConfirmCount >= 2 && (now - _lastWrongPartyLeaveUtc).TotalSeconds >= 20)
                        {
                            _wrongPartyConfirmCount = 0;
                            _lastWrongPartyLeaveUtc = now;
                            lock (_partyStateLock) { _packetPartyMembers.Clear(); }
                            try { bot.Send.Packet("%xt%zm%gp%1%pl%"); } catch { }
                            AppendActivityLog($"[{self}] Keluar otomatis dari party lama ({myPartyOwner}) agar bisa masuk party Leader {leader.Username}.");
                        }
                    }
                }
            }

            // 2. Idle non-leader members follow Leader's map/room/cell and assist combat
            //    NEVER follow Leader into 4-player Ultra Boss maps or while Leader is running an Ultra script!
            if (!config.FollowLeaderWhenIdle || _carryModeActive || _supportModeActive || _activeCommandBusy)
                return;

            bool running = false;
            try { running = bot.Manager.ScriptRunning; } catch { }
            if (running || bot.Map.Loading)
                return;

            if (leader == null || leader.Pid == Environment.ProcessId || string.IsNullOrWhiteSpace(leader.MapName))
                return;

            if (PrepSafeMaps.Contains(leader.MapName)
                || UltraFourManMaps.Contains(leader.MapName)
                || IsUltraScriptPath(leader.LoadedScriptPath))
                return;

            string selfServer = ResolveCurrentServerName(bot);
            if (!string.IsNullOrWhiteSpace(selfServer) && !string.IsNullOrWhiteSpace(leader.ServerName)
                && !string.Equals(selfServer, leader.ServerName, StringComparison.OrdinalIgnoreCase))
                return;

            bool sameMap = string.Equals(bot.Map.Name, leader.MapName, StringComparison.OrdinalIgnoreCase)
                && (leader.RoomNumber <= 0 || bot.Map.RoomNumber == leader.RoomNumber);
            string tCell = string.IsNullOrWhiteSpace(leader.Cell) ? "Enter" : leader.Cell;
            string tPad = string.IsNullOrWhiteSpace(leader.Pad) ? "Spawn" : leader.Pad;

            if (!sameMap)
            {
                if ((now - _lastIdleFollowMoveUtc).TotalSeconds < 6 || Interlocked.CompareExchange(ref _idleFollowMoveInFlight, 1, 0) != 0)
                    return;
                _lastIdleFollowMoveUtc = now;
                _ = Task.Run(() =>
                {
                    try { SafeJoinMap(bot, leader.MapName, leader.RoomNumber, tCell, tPad, leader.Username); }
                    catch { }
                    finally { Interlocked.Exchange(ref _idleFollowMoveInFlight, 0); }
                });
            }
            else if (!string.Equals(bot.Player.Cell, tCell, StringComparison.OrdinalIgnoreCase))
            {
                if ((now - _lastIdleFollowMoveUtc).TotalSeconds >= 2)
                {
                    _lastIdleFollowMoveUtc = now;
                    try { bot.Map.Jump(tCell, tPad, false); } catch { }
                }
            }
            else if (leader.InCombat && !bot.Auto.IsRunning)
            {
                try { bot.Auto.StartAutoAttack(); } catch { }
            }
        }
        catch { }
    }

    public void PreparePreQuestLoadoutAndRoom(string? scriptPath = null)
    {
        if (Interlocked.CompareExchange(ref _preQuestPrepInFlight, 1, 0) != 0)
            return;

        try
        {
            IScriptInterface bot = _lazyBot.Value;
            if (!IsPlayerInGame(bot))
                return;
            for (int w = 0; w < 28 && IsPlayerInGame(bot) && !bot.Player.Alive; w++)
                Thread.Sleep(400);
            if (!bot.Player.Playing || !bot.Flash.IsWorldLoaded)
                return;

            ArmySharedConfig config = LoadConfig();
            string user = (bot.Player.Username ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(user))
                return;

            // 1. Apply Private Party Room settings immediately in-memory
            int partyRoom = config.PrivatePartyRoomNumber >= 1000 ? config.PrivatePartyRoomNumber : 45821;
            try
            {
                bot.Options.PrivateRooms = config.PrivatePartyRoomEnabled;
                bot.Options.PrivateNumber = config.PrivatePartyRoomEnabled ? partyRoom : 0;
                if (config.PartyAntiLagEnabled)
                {
                    bot.Options.LagKiller = true;
                    bot.Options.DisableFX = true;
                    bot.Options.OptimizePlayers = true;
                    bot.Options.SkipCutscenes = true;
                }
            }
            catch { }

            if (!config.AutoClassEnhanceBeforeQuest)
            {
                UpdateCboStorageFile(user, config, partyRoom, null, null, null, null);
                return;
            }

            bool isMember = false;
            int playerLevel = 1;
            try
            {
                isMember = bot.Player.IsMember;
                playerLevel = Math.Max(1, bot.Player.Level);
            }
            catch { }

            bool isUltraScript = IsUltraScriptPath(scriptPath);
            if (isUltraScript)
            {
                // Preserve exact Ultra role class equipped by ApplyRole / Ultra .cfg — never overwrite with generic Solo class!
                try
                {
                    if (!bot.Bank.Loaded)
                        bot.Bank.Load(true);
                    int bankWait = 0;
                    while (bot.Bank.Items.Count == 0 && bankWait < 10)
                    {
                        Thread.Sleep(250);
                        bankWait++;
                    }
                }
                catch { }

                string? currentRoleClass = bot.Player.CurrentClass?.Name;
                if (!string.IsNullOrWhiteSpace(currentRoleClass))
                {
                    try
                    {
                        EnsureSlotEquipped(bot, ItemCategory.Helm);
                        EnsureSlotEquipped(bot, ItemCategory.Cape);
                        SmartEnhanceClassItem(bot, currentRoleClass, playerLevel, isMember);
                        string ultraMode = ResolveOptimalSkillMode(currentRoleClass, "Solo");
                        bot.Skills.LoadAdvanced(currentRoleClass, ultraMode, autoEquip: true);
                    }
                    catch { }
                }
                return;
            }

            bool isBossScript = !string.IsNullOrWhiteSpace(scriptPath)
                && (scriptPath.Contains("Ultra", StringComparison.OrdinalIgnoreCase)
                    || scriptPath.Contains("Boss", StringComparison.OrdinalIgnoreCase));

            // Fast-path between chapters: reuse verified class & enhancement state for 20 minutes on same account/level/room
            string prepSig = $"{user}|{playerLevel}|{partyRoom}|{config.PrivatePartyRoomEnabled}|{config.PartySynergyClassesEnabled}";
            if (!string.IsNullOrWhiteSpace(_cachedPreQuestFarmClass)
                && string.Equals(prepSig, _lastPreQuestSignature, StringComparison.OrdinalIgnoreCase)
                && (DateTime.UtcNow - _lastPreQuestCompletedUtc).TotalMinutes < 20)
            {
                string? quickClass = isBossScript
                    ? (_cachedPreQuestSoloClass ?? _cachedPreQuestFarmClass)
                    : (_cachedPreQuestFarmClass ?? _cachedPreQuestSoloClass);
                if (!string.IsNullOrWhiteSpace(quickClass))
                {
                    try
                    {
                        if (!string.Equals(bot.Player.CurrentClass?.Name, quickClass, StringComparison.OrdinalIgnoreCase)
                            && bot.Inventory.Contains(quickClass, 1))
                        {
                            bot.Inventory.EquipItem(quickClass);
                            Thread.Sleep(250);
                        }
                        string quickMode = ResolveOptimalSkillMode(quickClass, isBossScript ? "Solo" : "Farm");
                        bot.Skills.LoadAdvanced(quickClass, quickMode, autoEquip: true);
                    }
                    catch { }
                }
                return;
            }

            // 2. Load bank once and wait briefly for Flash Bank.Items to populate so owned classes & boost weapons are visible
            try
            {
                if (!bot.Bank.Loaded)
                    bot.Bank.Load(true);
                int bankWait = 0;
                while (bot.Bank.Items.Count == 0 && bankWait < 10)
                {
                    Thread.Sleep(250);
                    bankWait++;
                }
            }
            catch { }

            List<InventoryItem> ownedClasses = [];
            try
            {
                foreach (InventoryItem item in bot.Inventory.Items)
                {
                    if (item.Category == ItemCategory.Class && (!item.Upgrade || isMember))
                        ownedClasses.Add(item);
                }
                if (bot.Bank.Loaded)
                {
                    foreach (InventoryItem item in bot.Bank.Items)
                    {
                        if (item.Category == ItemCategory.Class && (!item.Upgrade || isMember)
                            && !ownedClasses.Any(c => string.Equals(c.Name, item.Name, StringComparison.OrdinalIgnoreCase)))
                        {
                            ownedClasses.Add(item);
                        }
                    }
                }
            }
            catch { }

            // Determine party slot index among live peers for Party Synergy class distribution
            List<ArmyMemberTelemetry> livePeers = ReadLiveMembers().Where(m => m.Playing).ToList();
            int partySize = Math.Max(1, livePeers.Count);
            int mySlot = livePeers.FindIndex(m => string.Equals(m.Username, user, StringComparison.OrdinalIgnoreCase));
            if (mySlot < 0) mySlot = 0;

            string? farmClass = PickBestOwnedClass(ownedClasses, FarmClassPriority);
            string? soloClass = PickPartySynergySoloClass(ownedClasses, config.PartySynergyClassesEnabled, partySize, mySlot)
                                ?? PickBestOwnedClass(ownedClasses, SoloClassPriority)
                                ?? farmClass;
            farmClass ??= soloClass;
            string? dodgeClass = PickBestOwnedClass(ownedClasses, DodgeClassPriority) ?? soloClass;

            // Pull selected classes & best boost weapon from Bank into Inventory
            string? bestBoostWeapon = FindBestOwnedBoostWeapon(bot);
            foreach (string? needed in new[] { farmClass, soloClass, dodgeClass, bestBoostWeapon })
            {
                if (string.IsNullOrWhiteSpace(needed))
                    continue;
                try
                {
                    if (!bot.Inventory.Contains(needed, 1) && bot.Bank.Loaded && bot.Bank.Contains(needed, 1))
                    {
                        bot.Bank.EnsureToInventory(needed, false);
                        Thread.Sleep(200);
                    }
                }
                catch { }
            }

            // 3. Persist CBO_Storage(<username>).txt BEFORE CoreBots.ReadCBO() runs
            UpdateCboStorageFile(user, config, partyRoom, soloClass, farmClass, soloClass, dodgeClass);

            // 4. Exit combat safely before equipping & enhancing
            if (bot.Player.InCombat)
            {
                try
                {
                    bot.Map.Jump(bot.Player.Cell, bot.Player.Pad, false);
                    Thread.Sleep(500);
                }
                catch { }
            }

            // Equip best boost weapon if not already wearing a max-level Forge weapon or boost weapon
            if (!string.IsNullOrWhiteSpace(bestBoostWeapon))
            {
                try
                {
                    InventoryItem? curWpn = bot.Inventory.Items.FirstOrDefault(i => i.Equipped && WeaponCategories.Contains(i.Category));
                    bool curIsBoost = curWpn != null && F2pBoostWeapons.Contains(curWpn.Name, StringComparer.OrdinalIgnoreCase);
                    bool curIsMaxForge = curWpn != null && curWpn.EnhancementLevel >= playerLevel && (curWpn.ProcID >= 7 || curWpn.EnhancementPatternID >= 10);
                    if (!curIsBoost && !curIsMaxForge && bot.Inventory.Contains(bestBoostWeapon, 1))
                    {
                        bot.Inventory.EquipItem(bestBoostWeapon);
                        Thread.Sleep(250);
                    }
                }
                catch { }
            }

            // Ensure Helm and Cape slots are equipped if the player owns any in inventory
            EnsureSlotEquipped(bot, ItemCategory.Helm);
            EnsureSlotEquipped(bot, ItemCategory.Cape);

            // 5. Smart-Enhance both FarmClass and SoloClass + equipped Weapon/Helm/Cape to playerLevel
            string? activeClass = isBossScript ? (soloClass ?? farmClass) : (farmClass ?? soloClass);

            int enhancedCount = 0;
            if (!string.IsNullOrWhiteSpace(farmClass))
                enhancedCount += SmartEnhanceClassItem(bot, farmClass, playerLevel, isMember);
            if (!string.IsNullOrWhiteSpace(soloClass) && !string.Equals(soloClass, farmClass, StringComparison.OrdinalIgnoreCase))
                enhancedCount += SmartEnhanceClassItem(bot, soloClass, playerLevel, isMember);

            if (!string.IsNullOrWhiteSpace(activeClass))
            {
                bool activeIsWizard = WizardArchetypeClasses.Contains(activeClass);
                enhancedCount += SmartEnhanceEquippedGear(bot, activeIsWizard, playerLevel, isMember);

                try
                {
                    if (!string.Equals(bot.Player.CurrentClass?.Name, activeClass, StringComparison.OrdinalIgnoreCase)
                        && bot.Inventory.Contains(activeClass, 1))
                    {
                        bot.Inventory.EquipItem(activeClass);
                        Thread.Sleep(350);
                    }
                    string activeMode = ResolveOptimalSkillMode(activeClass, isBossScript ? "Solo" : "Farm");
                    bot.Skills.LoadAdvanced(activeClass, activeMode, autoEquip: true);
                }
                catch { }
            }

            _lastPreQuestSignature = prepSig;
            _lastPreQuestCompletedUtc = DateTime.UtcNow;
            _cachedPreQuestFarmClass = farmClass;
            _cachedPreQuestSoloClass = soloClass;

            string roomTag = config.PrivatePartyRoomEnabled ? $"Private #{partyRoom}" : "Public";
            string enhSummary = enhancedCount > 0 ? $" (+{enhancedCount} item di-enhance Lv{playerLevel})" : $" (Enhance Lv{playerLevel} OK)";
            string logMsg = $"[{user}] Pre-Quest Siap: Farm={farmClass ?? "-"}, Solo={soloClass ?? "-"}, Room={roomTag}{enhSummary}";
            AppendActivityLog(logMsg);
            _lazyLogger.Value.ScriptLog($"[Pre-Quest Auto] {logMsg}");
        }
        catch (Exception ex)
        {
            _lazyLogger.Value.ScriptLog($"[Pre-Quest Auto] Error: {ex.Message}");
        }
        finally
        {
            Interlocked.Exchange(ref _preQuestPrepInFlight, 0);
        }
    }

    private static string? PickBestOwnedClass(List<InventoryItem> ownedClasses, string[] priorityList)
    {
        if (ownedClasses.Count == 0)
            return null;

        // First pass: Rank 10 (CP >= 302500), Second pass: Rank 5+ (CP >= 3600), Third pass: any rank
        foreach (int minCp in new[] { 302500, 3600, 0 })
        {
            foreach (string candidate in priorityList)
            {
                InventoryItem? match = ownedClasses.FirstOrDefault(c =>
                    string.Equals(c.Name, candidate, StringComparison.OrdinalIgnoreCase) && c.Quantity >= minCp);
                if (match != null)
                    return match.Name;
            }
        }

        return ownedClasses
            .OrderByDescending(c => c.Quantity)
            .FirstOrDefault()?.Name;
    }

    private static string? PickPartySynergySoloClass(List<InventoryItem> ownedClasses, bool synergyEnabled, int partySize, int slotIndex)
    {
        if (!synergyEnabled || partySize < 3)
            return null;

        if (slotIndex == 1)
        {
            return PickBestOwnedClass(ownedClasses, ["Lord of Order", "Lord Of Order", "StoneCrusher", "ArchPaladin"]);
        }

        if (slotIndex == 2 && partySize >= 4)
        {
            return PickBestOwnedClass(ownedClasses, ["ArchPaladin", "StoneCrusher", "Verus DoomKnight", "Lord of Order", "Lord Of Order"]);
        }

        return null;
    }

    private static string? FindBestOwnedBoostWeapon(IScriptInterface bot)
    {
        foreach (string wpn in F2pBoostWeapons)
        {
            try
            {
                if (bot.Inventory.Contains(wpn, 1) || (bot.Bank.Loaded && bot.Bank.Contains(wpn, 1)))
                    return wpn;
            }
            catch { }
        }
        return null;
    }

    private static void EnsureSlotEquipped(IScriptInterface bot, ItemCategory category)
    {
        try
        {
            if (bot.Inventory.Items.Any(i => i.Equipped && i.Category == category))
                return;
            InventoryItem? fallback = bot.Inventory.Items.FirstOrDefault(i => i.Category == category && (!i.Upgrade || bot.Player.IsMember));
            if (fallback != null)
            {
                bot.Inventory.EquipItem(fallback.Name);
                Thread.Sleep(200);
            }
        }
        catch { }
    }

    private int SmartEnhanceClassItem(IScriptInterface bot, string className, int playerLevel, bool isMember)
    {
        try
        {
            InventoryItem? cls = bot.Inventory.Items.FirstOrDefault(i =>
                i.Category == ItemCategory.Class && string.Equals(i.Name, className, StringComparison.OrdinalIgnoreCase));
            if (cls == null)
                return 0;

            bool isWizard = WizardArchetypeClasses.Contains(cls.Name);
            int targetPattern = isWizard ? 6 : 9; // 6 = Wizard, 9 = Lucky
            if (cls.EnhancementLevel >= playerLevel && cls.EnhancementPatternID == targetPattern)
                return 0;

            int shopId = isWizard
                ? (playerLevel >= 50 ? 765 : 144)
                : (playerLevel >= 50 ? 763 : 147);

            return ApplyEnhancementFromShop(bot, cls, shopId, "armor", playerLevel, isMember) ? 1 : 0;
        }
        catch
        {
            return 0;
        }
    }

    private int SmartEnhanceEquippedGear(IScriptInterface bot, bool isWizard, int playerLevel, bool isMember)
    {
        int count = 0;
        int targetPattern = isWizard ? 6 : 9;
        int baseShopId = isWizard
            ? (playerLevel >= 50 ? 765 : 144)
            : (playerLevel >= 50 ? 763 : 147);

        // 1. Equipped Weapon
        try
        {
            InventoryItem? wpn = bot.Inventory.Items.FirstOrDefault(i => i.Equipped && WeaponCategories.Contains(i.Category));
            if (wpn != null)
            {
                bool hasMaxForge = wpn.EnhancementLevel >= playerLevel && (wpn.ProcID >= 7 || wpn.EnhancementPatternID >= 10);
                bool hasMaxAwe = wpn.EnhancementLevel >= playerLevel && wpn.ProcID >= 2 && wpn.ProcID <= 6 && wpn.EnhancementPatternID == targetPattern;
                bool hasMaxBase = wpn.EnhancementLevel >= playerLevel && wpn.EnhancementPatternID == targetPattern;

                if (!hasMaxForge && !hasMaxAwe)
                {
                    bool aweApplied = false;
                    if (playerLevel >= 50 && IsBladeOfAweUnlocked(bot))
                    {
                        int aweShopId = isWizard ? 636 : 639;
                        aweApplied = ApplyEnhancementFromShop(bot, wpn, aweShopId, "spiralcarve", playerLevel, isMember);
                    }

                    if (aweApplied)
                        count++;
                    else if (!hasMaxBase && ApplyEnhancementFromShop(bot, wpn, baseShopId, "weapon", playerLevel, isMember))
                        count++;
                }
            }
        }
        catch { }

        // 2. Equipped Helm & Cape (preserve any max-level Forge Helm/Cape special!)
        foreach (var (cat, keyword) in new[] { (ItemCategory.Helm, "helm"), (ItemCategory.Cape, "cape") })
        {
            try
            {
                InventoryItem? gear = bot.Inventory.Items.FirstOrDefault(i => i.Equipped && i.Category == cat);
                if (gear == null)
                    continue;

                bool hasMaxForge = gear.EnhancementLevel >= playerLevel && gear.EnhancementPatternID >= 10;
                bool hasMaxBase = gear.EnhancementLevel >= playerLevel && gear.EnhancementPatternID == targetPattern;
                if (!hasMaxForge && !hasMaxBase)
                {
                    if (ApplyEnhancementFromShop(bot, gear, baseShopId, keyword, playerLevel, isMember))
                        count++;
                }
            }
            catch { }
        }

        return count;
    }

    private static bool IsBladeOfAweUnlocked(IScriptInterface bot)
    {
        try
        {
            // Quest 2937 ("Find the Runes!" / Blade of Awe) uses slot 55 / value >= 6 or badge check
            int val = bot.Flash.CallGameFunction<int>("world.getQuestValue", 55);
            return val >= 6;
        }
        catch
        {
            return false;
        }
    }

    private static bool ApplyEnhancementFromShop(
        IScriptInterface bot,
        InventoryItem item,
        int shopId,
        string nameKeyword,
        int playerLevel,
        bool isMember)
    {
        try
        {
            if (bot.Shops.ID != shopId || bot.Shops.Items.Count == 0)
            {
                bot.Shops.Load(shopId);
                for (int w = 0; w < 15; w++)
                {
                    Thread.Sleep(150);
                    if (bot.Shops.ID == shopId && bot.Shops.Items.Count > 0)
                        break;
                }
            }

            List<ShopItem> candidates = bot.Shops.Items
                .Where(e => (!e.Upgrade || isMember) && e.Level <= playerLevel)
                .Where(e => e.Name.Replace(" ", "").Replace("'", "").Contains(nameKeyword, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(e => e.Level)
                .ThenByDescending(e => e.Upgrade ? 1 : 0)
                .ToList();

            ShopItem? best = candidates.FirstOrDefault();
            if (best == null)
                return false;

            int roomId = bot.Map?.RoomID ?? 1;
            bot.Send.Packet($"%xt%zm%enhanceItemShop%{roomId}%{item.ID}%{best.ID}%{shopId}%");
            Thread.Sleep(450);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static void UpdateCboStorageFile(
        string username,
        ArmySharedConfig config,
        int partyRoom,
        string? soloClass,
        string? farmClass,
        string? bossClass,
        string? dodgeClass)
    {
        try
        {
            Directory.CreateDirectory(ClientFileSources.SkuaOptionsDIR);
            string path = Path.Combine(ClientFileSources.SkuaOptionsDIR, $"CBO_Storage({username.ToLowerInvariant()}).txt");

            List<string> lines = File.Exists(path)
                ? File.ReadAllLines(path).ToList()
                : BuildDefaultCboLines();

            string? GetKey(string key)
            {
                string prefix = key + ":";
                int idx = lines.FindIndex(l => l.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
                return idx >= 0 ? lines[idx][prefix.Length..].Trim() : null;
            }

            void SetKey(string key, string value)
            {
                string prefix = key + ":";
                int idx = lines.FindIndex(l => l.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
                string formatted = $"{key}: {value}";
                if (idx >= 0)
                    lines[idx] = formatted;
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

            SetKey("PrivateRooms", config.PrivatePartyRoomEnabled ? "True" : "False");
            SetKey("PrivateRoomNr", config.PrivatePartyRoomEnabled ? partyRoom.ToString() : "0");
            SetKey("DisableAutoEnhance", "False");
            SetKey("AntiLag", config.PartyAntiLagEnabled ? "True" : "False");
            SetKey("doGoldBoost", config.PartyAutoBoostsEnabled ? "True" : "False");
            SetKey("doClassBoost", config.PartyAutoBoostsEnabled ? "True" : "False");
            SetKey("doRepBoost", config.PartyAutoBoostsEnabled ? "True" : "False");
            SetKey("doExpBoost", config.PartyAutoBoostsEnabled ? "True" : "False");

            if (!string.IsNullOrWhiteSpace(soloClass))
            {
                SetKey("SoloClassSelect", soloClass);
                SetKey("SoloModeSelect", ResolveOptimalSkillMode(soloClass, "Solo", prevSoloClass, prevSoloMode));
            }
            if (!string.IsNullOrWhiteSpace(farmClass))
            {
                SetKey("FarmClassSelect", farmClass);
                SetKey("FarmModeSelect", ResolveOptimalSkillMode(farmClass, "Farm", prevFarmClass, prevFarmMode));
            }
            if (!string.IsNullOrWhiteSpace(bossClass))
            {
                SetKey("BossClassSelect", bossClass);
                SetKey("BossModeSelect", ResolveOptimalSkillMode(bossClass, "Boss", prevBossClass, prevBossMode));
            }
            if (!string.IsNullOrWhiteSpace(dodgeClass))
            {
                SetKey("DodgeClassSelect", dodgeClass);
                SetKey("DodgeModeSelect", ResolveOptimalSkillMode(dodgeClass, "Dodge", prevDodgeClass, prevDodgeMode));
            }

            string tmp = $"{path}.{Environment.ProcessId}.tmp";
            File.WriteAllLines(tmp, lines);
            File.Move(tmp, path, overwrite: true);
        }
        catch { }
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

    private static List<string> BuildDefaultCboLines() =>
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
        "PrivateRoomNr: 45821",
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

    private void EnsurePartyAutoAcceptHooked()
    {
        if (_partyListenerHooked)
            return;

        _partyListenerHooked = true;
        try
        {
            StrongReferenceMessenger.Default.Register<ArmyCoordinatorService, ExtensionPacketMessage, int>(
                this,
                (int)MessageChannels.GameEvents,
                static (recipient, message) => recipient.OnExtensionPacketForParty(message.Packet));
        }
        catch { }
    }

    private static int GetCurrentPartyId(IScriptInterface bot)
    {
        try { return bot.Flash.GetGameObject<int>("world.partyID", 0); }
        catch { return 0; }
    }

    private static string GetCurrentPartyOwner(IScriptInterface bot)
    {
        try
        {
            string raw = (bot.Flash.GetGameObject<string>("world.partyOwner") ?? string.Empty).Trim().Trim('"');
            return string.Equals(raw, "null", StringComparison.OrdinalIgnoreCase) ? string.Empty : raw;
        }
        catch { return string.Empty; }
    }

    private HashSet<string> GetCurrentPartyMembers(IScriptInterface bot)
    {
        HashSet<string> set = new(StringComparer.OrdinalIgnoreCase);
        try
        {
            string self = (bot.Player.Username ?? string.Empty).Trim();
            if (!string.IsNullOrWhiteSpace(self))
                set.Add(self);

            int partyId = GetCurrentPartyId(bot);
            string owner = GetCurrentPartyOwner(bot);
            if (partyId > 0 && !string.IsNullOrWhiteSpace(owner))
                set.Add(owner);

            string? raw = bot.Flash.GetGameObject("world.partyMembers");
            if (!string.IsNullOrWhiteSpace(raw) && !string.Equals(raw, "null", StringComparison.OrdinalIgnoreCase))
            {
                using JsonDocument doc = JsonDocument.Parse(raw);
                if (doc.RootElement.ValueKind == JsonValueKind.Array)
                {
                    foreach (JsonElement el in doc.RootElement.EnumerateArray())
                    {
                        if (el.ValueKind == JsonValueKind.String)
                        {
                            string? u = el.GetString()?.Trim();
                            if (!string.IsNullOrWhiteSpace(u))
                                set.Add(u);
                        }
                        else if (el.ValueKind == JsonValueKind.Object)
                        {
                            foreach (string key in new[] { "unm", "sName", "strUsername", "username" })
                            {
                                if (el.TryGetProperty(key, out JsonElement prop) && prop.ValueKind == JsonValueKind.String)
                                {
                                    string? u = prop.GetString()?.Trim();
                                    if (!string.IsNullOrWhiteSpace(u))
                                        set.Add(u);
                                }
                            }
                        }
                    }
                }
                else if (doc.RootElement.ValueKind == JsonValueKind.Object)
                {
                    foreach (JsonProperty prop in doc.RootElement.EnumerateObject())
                    {
                        if (!string.IsNullOrWhiteSpace(prop.Name))
                            set.Add(prop.Name.Trim());
                    }
                }
            }

            lock (_partyStateLock)
            {
                if (partyId > 0)
                {
                    foreach (string u in _packetPartyMembers)
                        set.Add(u);
                }
                else if (set.Count <= 1)
                {
                    _packetPartyMembers.Clear();
                }
            }
        }
        catch { }
        return set;
    }

    private void OnExtensionPacketForParty(dynamic packet)
    {
        if (!_isRunning || packet == null)
            return;

        try
        {
            dynamic? p = packet["params"];
            if (p == null)
                return;

            dynamic? data = p.dataObj;
            string cmd = (data != null ? Convert.ToString(data.cmd) : null)
                ?? Convert.ToString(p.cmd)
                ?? string.Empty;

            if (string.Equals(cmd, "pi", StringComparison.OrdinalIgnoreCase))
            {
                string owner = ((data != null ? Convert.ToString(data.owner) : null)
                    ?? Convert.ToString(p.owner)
                    ?? string.Empty).Trim();
                string pidStr = ((data != null ? Convert.ToString(data.pid) : null)
                    ?? Convert.ToString(p.pid)
                    ?? string.Empty).Trim();
                if (string.IsNullOrWhiteSpace(pidStr))
                    return;

                if (_knownPeerUsernames.Contains(owner))
                {
                    _lazyBot.Value.Send.Packet($"%xt%zm%gp%1%pa%{pidStr}%");
                    lock (_partyStateLock)
                    {
                        if (!string.IsNullOrWhiteSpace(owner))
                            _packetPartyMembers.Add(owner);
                    }
                    _lazyLogger.Value.ScriptLog($"[Army Party] Auto-accepted party invite from {owner}.");
                    AppendActivityLog($"[{(_lazyBot.Value.Player.Username ?? "Tab")}] Auto-accept party dari {owner}.");
                }
            }
            else if (string.Equals(cmd, "pa", StringComparison.OrdinalIgnoreCase)
                     || string.Equals(cmd, "pc", StringComparison.OrdinalIgnoreCase))
            {
                lock (_partyStateLock)
                {
                    string owner = ((data != null ? Convert.ToString(data.owner) : null) ?? string.Empty).Trim();
                    string unm = ((data != null ? Convert.ToString(data.unm) : null) ?? string.Empty).Trim();
                    if (!string.IsNullOrWhiteSpace(owner))
                    {
                        _packetPartyMembers.Add(owner);
                        _peerInviteHistory.Remove(owner);
                    }
                    if (!string.IsNullOrWhiteSpace(unm))
                    {
                        _packetPartyMembers.Add(unm);
                        _peerInviteHistory.Remove(unm);
                    }
                    if (data != null && data.ul != null)
                    {
                        foreach (dynamic item in data.ul)
                        {
                            string u = (Convert.ToString(item) ?? string.Empty).Trim();
                            if (!string.IsNullOrWhiteSpace(u))
                            {
                                _packetPartyMembers.Add(u);
                                _peerInviteHistory.Remove(u);
                            }
                        }
                    }
                }
            }
            else if (string.Equals(cmd, "pr", StringComparison.OrdinalIgnoreCase)
                     || string.Equals(cmd, "pk", StringComparison.OrdinalIgnoreCase))
            {
                string unm = ((data != null ? Convert.ToString(data.unm) : null) ?? string.Empty).Trim();
                string self = (_lazyBot.Value.Player.Username ?? string.Empty).Trim();
                lock (_partyStateLock)
                {
                    if (string.Equals(unm, self, StringComparison.OrdinalIgnoreCase))
                    {
                        _packetPartyMembers.Clear();
                        _peerInviteHistory.Clear();
                    }
                    else if (!string.IsNullOrWhiteSpace(unm))
                    {
                        _packetPartyMembers.Remove(unm);
                        _peerInviteHistory.Remove(unm);
                    }
                }
            }
            else if (string.Equals(cmd, "pl", StringComparison.OrdinalIgnoreCase)
                     || string.Equals(cmd, "pd", StringComparison.OrdinalIgnoreCase))
            {
                lock (_partyStateLock)
                {
                    _packetPartyMembers.Clear();
                    _peerInviteHistory.Clear();
                }
            }
            else if (string.Equals(cmd, "ps", StringComparison.OrdinalIgnoreCase))
            {
                string owner = ((data != null ? Convert.ToString(data.unm) : null)
                    ?? (data != null ? Convert.ToString(data.owner) : null)
                    ?? Convert.ToString(p.owner)
                    ?? string.Empty).Trim();

                if (string.IsNullOrWhiteSpace(owner) || _knownPeerUsernames.Contains(owner))
                    _lazyBot.Value.Send.Packet("%xt%zm%gp%1%psa%");
            }
        }
        catch { }
    }

    private static long ReadCommandQueueLatestSeq(string path)
    {
        ArmyCommandQueue queue = ReadCommandQueue(path);
        return queue.LastSeq;
    }

    private static ArmyCommandQueue ReadCommandQueue(string path)
    {
        ArmyCommandQueue? q = ReadJson<ArmyCommandQueue>(path);
        if (q != null && (q.LastSeq > 0 || q.Commands.Count > 0))
            return q;

        ArmyCommandEnvelope? legacy = ReadJson<ArmyCommandEnvelope>(path);
        if (legacy != null && legacy.Seq > 0)
        {
            return new ArmyCommandQueue
            {
                LastSeq = legacy.Seq,
                Commands = [legacy]
            };
        }

        return new ArmyCommandQueue();
    }

    private static T? ReadJson<T>(string path) where T : class
    {
        try
        {
            if (!File.Exists(path))
                return null;

            using FileStream fs = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using StreamReader sr = new(fs);
            string json = sr.ReadToEnd();
            if (string.IsNullOrWhiteSpace(json))
                return null;

            return JsonSerializer.Deserialize<T>(json, _jsonOptions);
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
            string json = JsonSerializer.Serialize(payload, _jsonOptions);
            File.WriteAllText(tmp, json);
            File.Move(tmp, targetPath, overwrite: true);
        }
        catch { }
    }

    private T WithConfigLock<T>(Func<T> action)
    {
        bool acquired = false;
        try
        {
            acquired = _configMutex.WaitOne(1500);
        }
        catch (AbandonedMutexException)
        {
            acquired = true;
        }

        try
        {
            return action();
        }
        finally
        {
            if (acquired)
            {
                try { _configMutex.ReleaseMutex(); } catch { }
            }
        }
    }

    private void WithConfigLock(Action action)
    {
        WithConfigLock(() =>
        {
            action();
            return true;
        });
    }
}
