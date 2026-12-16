using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.DependencyInjection;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Skua.Core.Interfaces;
using Skua.Core.Interfaces.ViewModels;
using Skua.Core.Messaging;
using Skua.Core.Models;
using Skua.Core.Models.Native;
using Skua.Manager.Avalonia.Services;
using Skua.Shared.Avalonia.ViewModels;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace Skua.Manager.Avalonia.ViewModels;

public sealed class ArmyMissionProfile
{
    [JsonPropertyName("Id")]
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    [JsonPropertyName("Name")]
    public string Name { get; set; } = string.Empty;

    /// <summary>Ultra | StagedStory | ScriptCarry</summary>
    [JsonPropertyName("MissionKind")]
    public string MissionKind { get; set; } = "Ultra";

    [JsonPropertyName("UltraPresetId")]
    public string UltraPresetId { get; set; } = "ultra_dailies_f2p";

    [JsonPropertyName("FolderPath")]
    public string FolderPath { get; set; } = @"Story\LordsofChaos";

    [JsonPropertyName("ScriptPath")]
    public string ScriptPath { get; set; } = @"Good\ArchPaladin.cs";

    [JsonPropertyName("CarryGoalItem")]
    public string CarryGoalItem { get; set; } = string.Empty;

    [JsonPropertyName("TargetServer")]
    public string TargetServer { get; set; } = "Artix";

    [JsonPropertyName("UseTabbedHost")]
    public bool UseTabbedHost { get; set; } = true;

    [JsonPropertyName("AutoFarmMissingHero")]
    public bool AutoFarmMissingHero { get; set; } = true;

    [JsonPropertyName("StaggerSeconds")]
    public int StaggerSeconds { get; set; } = 2;

    public override string ToString() => Name;
}

public sealed partial class SupervisedTabRow : ObservableObject
{
    [ObservableProperty]
    private string _username = string.Empty;

    [ObservableProperty]
    private int _pid;

    [ObservableProperty]
    private string _status = "Starting";

    [ObservableProperty]
    private string _server = "-";

    [ObservableProperty]
    private long _ramMb;

    [ObservableProperty]
    private string _lastScript = "-";

    [ObservableProperty]
    private int _relaunchCount;

    [ObservableProperty]
    private string _note = "Supervised";

    public Process? OsProcess { get; set; }
    public string HostInstanceId { get; set; } = string.Empty;
    public string TargetServer { get; set; } = "Artix";
    public string LastKnownScriptPath { get; set; } = string.Empty;
    public bool IntentionallyStopped { get; set; }
    public bool IsRelaunching { get; set; }
    public int HighRamStrikes { get; set; }
    public DateTime SpawnedUtc { get; set; } = DateTime.UtcNow;
    public bool SeenLiveTelemetry { get; set; }
    public DateTime LastRelaunchUtc { get; set; } = DateTime.MinValue;
    public Queue<DateTime> RelaunchTimestamps { get; } = new();
}

/// <summary>
/// Manager Tab: "Army Ops"
/// Combines Feature #1 (1-Click Army Mission Launcher) and Feature #2 (Process Watchdog & Auto-Relaunch Supervisor).
/// </summary>
public sealed partial class ArmyOperationsViewModel : BotControlViewModelBase, IDisposable
{
    private static readonly JsonSerializerOptions _prettyJson = new() { WriteIndented = true };
    private static string MissionsPath => Path.Combine(ClientFileSources.SkuaDIR, "manager_army_missions.json");

    private readonly AccountManagerViewModel _accountManager;
    private readonly ISettingsService _settingsService;
    private readonly IDialogService _dialogService;
    private readonly IFileDialogService _fileDialogService;
    private readonly Timer _watchdogTimer;
    private readonly object _superviseLock = new();
    private CancellationTokenSource? _missionCts;
    private string _activeHostInstanceId = string.Empty;
    private bool _disposed;

    public ArmyOperationsViewModel(
        AccountManagerViewModel accountManager,
        ISettingsService settingsService,
        IDialogService dialogService,
        IFileDialogService fileDialogService) : base("Army Ops")
    {
        _accountManager = accountManager;
        _settingsService = settingsService;
        _dialogService = dialogService;
        _fileDialogService = fileDialogService;

        _watchdogEnabled = _settingsService.Get("ManagerWatchdogEnabled", true);
        _maxRamMb = _settingsService.Get("ManagerWatchdogMaxRamMb", 750);
        _maxRelaunchesPerHour = _settingsService.Get("ManagerWatchdogMaxRelaunchesPerHour", 5);

        string savedServer = _settingsService.Get("LastServer", "Artix") ?? "Artix";
        if (AvailableServers.Any(s => string.Equals(s, savedServer, StringComparison.OrdinalIgnoreCase)))
            _missionServer = AvailableServers.First(s => string.Equals(s, savedServer, StringComparison.OrdinalIgnoreCase));

        ArmySharedConfig sharedCfg = ArmyLiveIpcHelper.LoadConfig();
        _privatePartyRoomEnabled = sharedCfg.PrivatePartyRoomEnabled;
        _privatePartyRoomNumber = ArmyLiveIpcHelper.EnsurePartyRoomNumber(sharedCfg);
        _autoClassEnhanceBeforeQuest = sharedCfg.AutoClassEnhanceBeforeQuest;
        _partySynergyClassesEnabled = sharedCfg.PartySynergyClassesEnabled;
        _followLeaderWhenIdle = sharedCfg.FollowLeaderWhenIdle;
        _partyAntiLagEnabled = sharedCfg.PartyAntiLagEnabled;
        _partyAutoBoostsEnabled = sharedCfg.PartyAutoBoostsEnabled;
        _strictUltraMetaClasses = sharedCfg.StrictUltraMetaClasses;
        _pinnedUltraUsernamesText = sharedCfg.PinnedUltraUsernames?.Count > 0
            ? string.Join(", ", sharedCfg.PinnedUltraUsernames)
            : "revus, charisna";
        _ultraCarryFifthWaveEnabled = sharedCfg.UltraCarryFifthWaveEnabled;

        _accountManager.Accounts.CollectionChanged += (_, _) => Dispatcher.UIThread.Post(RefreshLeaderOptions);

        LoadMissions();
        RefreshTargetSources();
        if (!string.IsNullOrWhiteSpace(sharedCfg.LeaderUsername)
            && LeaderOptions.Any(o => string.Equals(o, sharedCfg.LeaderUsername, StringComparison.OrdinalIgnoreCase)))
        {
            _selectedLeaderOption = LeaderOptions.First(o => string.Equals(o, sharedCfg.LeaderUsername, StringComparison.OrdinalIgnoreCase));
        }

        StrongReferenceMessenger.Default.Register<AddProcessMessage>(this, (_, msg) => OnExternalProcessAdded(msg));

        _watchdogTimer = new Timer(_ => WatchdogTick(), null, 3000, 3000);
    }

    public string[] AvailableServers { get; } =
    [
        "Artix", "Yokai (SEA)", "Yorumi", "Gravelyn", "Twilly", "Twig", "Galanoth", "Alteon", "Safiria", "Swordhaven", "Sepulchure", "Espada", "Sir Ver"
    ];

    public string[] MissionKinds { get; } = ["Ultra", "StagedStory", "ScriptCarry"];

    public string[] UltraPresetIds { get; } = ArmyLiveIpcHelper.UltraPresets.Select(p => p.Id).ToArray();

    public string[] StoryFolders { get; } =
    [
        @"Story\LordsofChaos",
        @"Story\QueenofMonsters",
        @"Story\ThroneofDarkness",
        @"Story\7DeadlyDragons",
        @"Story\SepulchureSaga",
        @"Story\Doomwood",
        @"Story\ShadowsOfWar",
        @"Story\ShadowsOfChaos",
        @"Story\AgeOfRuin",
        @"Story\ElegyofMadness(Darkon)",
        @"Story\DragonsOfYokai",
        @"Seasonal\Frostvale",
        @"Seasonal\NewYear",
        @"Seasonal\HarvestDay",
        @"Seasonal\Mogloween"
    ];

    public const string AutoLeaderLabel = "Auto (Akun Pertama)";

    public ObservableCollection<ArmyMissionProfile> Missions { get; } = [];
    public ObservableCollection<string> AccountSources { get; } = [];
    public ObservableCollection<string> LeaderOptions { get; } = [];
    public ObservableCollection<SupervisedTabRow> SupervisedTabs { get; } = [];
    public ObservableCollection<string> WatchdogLogs { get; } = [];

    [ObservableProperty]
    private ArmyMissionProfile? _selectedMission;

    [ObservableProperty]
    private string _selectedAccountSource = "Checked Accounts (Accounts Tab)";

    [ObservableProperty]
    private string _selectedLeaderOption = AutoLeaderLabel;

    public string ExplicitLeaderUsername =>
        string.IsNullOrWhiteSpace(SelectedLeaderOption)
        || string.Equals(SelectedLeaderOption, AutoLeaderLabel, StringComparison.OrdinalIgnoreCase)
            ? string.Empty
            : SelectedLeaderOption.Trim();

    [ObservableProperty]
    private string _missionName = string.Empty;

    [ObservableProperty]
    private string _missionKind = "Ultra";

    [ObservableProperty]
    private string _missionUltraPresetId = "ultra_dailies_f2p";

    [ObservableProperty]
    private string _missionFolderPath = @"Story\LordsofChaos";

    [ObservableProperty]
    private string _missionScriptPath = @"Good\ArchPaladin.cs";

    [ObservableProperty]
    private string _missionCarryGoal = string.Empty;

    [ObservableProperty]
    private string _missionServer = "Artix";

    [ObservableProperty]
    private bool _privatePartyRoomEnabled = true;

    [ObservableProperty]
    private int _privatePartyRoomNumber = 45821;

    [ObservableProperty]
    private bool _autoClassEnhanceBeforeQuest = true;

    [ObservableProperty]
    private bool _partySynergyClassesEnabled = true;

    [ObservableProperty]
    private bool _followLeaderWhenIdle = true;

    [ObservableProperty]
    private bool _partyAntiLagEnabled = true;

    [ObservableProperty]
    private bool _partyAutoBoostsEnabled = false;

    [ObservableProperty]
    private bool _strictUltraMetaClasses = true;

    [ObservableProperty]
    private string _pinnedUltraUsernamesText = "revus, charisna";

    [ObservableProperty]
    private bool _ultraCarryFifthWaveEnabled = false;

    partial void OnStrictUltraMetaClassesChanged(bool value) => PersistPartyPreferencesToConfig();
    partial void OnPinnedUltraUsernamesTextChanged(string value) => PersistPartyPreferencesToConfig();
    partial void OnUltraCarryFifthWaveEnabledChanged(bool value) => PersistPartyPreferencesToConfig();

    partial void OnPrivatePartyRoomEnabledChanged(bool value) => PersistPartyPreferencesToConfig();
    partial void OnPrivatePartyRoomNumberChanged(int value) => PersistPartyPreferencesToConfig();
    partial void OnAutoClassEnhanceBeforeQuestChanged(bool value) => PersistPartyPreferencesToConfig();
    partial void OnPartySynergyClassesEnabledChanged(bool value) => PersistPartyPreferencesToConfig();
    partial void OnFollowLeaderWhenIdleChanged(bool value) => PersistPartyPreferencesToConfig();
    partial void OnPartyAntiLagEnabledChanged(bool value) => PersistPartyPreferencesToConfig();
    partial void OnPartyAutoBoostsEnabledChanged(bool value) => PersistPartyPreferencesToConfig();
    partial void OnSelectedLeaderOptionChanged(string value)
    {
        PersistPartyPreferencesToConfig();
        string explicitLeader = ExplicitLeaderUsername;
        if (!string.IsNullOrWhiteSpace(explicitLeader))
        {
            try
            {
                ArmyMemberTelemetry? liveLeader = ArmyLiveIpcHelper.ReadLiveMembers()
                    .FirstOrDefault(m => m.Playing && string.Equals(m.Username, explicitLeader, StringComparison.OrdinalIgnoreCase));
                if (liveLeader != null && !string.IsNullOrWhiteSpace(liveLeader.ServerName))
                {
                    ArmySharedConfig cfg = ArmyLiveIpcHelper.LoadConfig();
                    cfg.LeaderUsername = explicitLeader;
                    cfg.LeaderServerName = liveLeader.ServerName;
                    ArmyLiveIpcHelper.SaveConfig(cfg);
                }
                ArmyLiveIpcHelper.AppendActivityLog($"[Party] Leader utama diatur ke {explicitLeader}.");
            }
            catch { }
            MissionStatusText = $"Leader Party diatur ke: {explicitLeader}";
        }
        else
        {
            MissionStatusText = "Leader Party diatur ke: Auto (Akun Pertama).";
        }
    }

    public void RefreshLeaderOptions()
    {
        string prev = SelectedLeaderOption;
        List<string> options = [AutoLeaderLabel];
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase) { AutoLeaderLabel };

        foreach (IAccountItemViewModel acc in _accountManager.Accounts)
        {
            if (!string.IsNullOrWhiteSpace(acc.Username) && seen.Add(acc.Username))
                options.Add(acc.Username);
        }

        try
        {
            foreach (ArmyMemberTelemetry m in ArmyLiveIpcHelper.ReadLiveMembers())
            {
                if (!string.IsNullOrWhiteSpace(m.Username) && seen.Add(m.Username))
                    options.Add(m.Username);
            }
        }
        catch { }

        LeaderOptions.Clear();
        foreach (string o in options)
            LeaderOptions.Add(o);

        string? match = LeaderOptions.FirstOrDefault(o => string.Equals(o, prev, StringComparison.OrdinalIgnoreCase));
        if (match == null)
        {
            string cfgLeader = ArmyLiveIpcHelper.LoadConfig().LeaderUsername;
            match = !string.IsNullOrWhiteSpace(cfgLeader)
                ? LeaderOptions.FirstOrDefault(o => string.Equals(o, cfgLeader, StringComparison.OrdinalIgnoreCase))
                : null;
        }
        SelectedLeaderOption = match ?? AutoLeaderLabel;
    }

    public List<T> OrderWithPreferredLeader<T>(IReadOnlyList<T> items, Func<T, string> getUsername)
    {
        if (items.Count <= 1)
            return items.ToList();

        string preferred = !string.IsNullOrWhiteSpace(ExplicitLeaderUsername)
            ? ExplicitLeaderUsername
            : ArmyLiveIpcHelper.LoadConfig().LeaderUsername;

        if (string.IsNullOrWhiteSpace(preferred))
            return items.ToList();

        int idx = -1;
        for (int i = 0; i < items.Count; i++)
        {
            if (string.Equals(getUsername(items[i]), preferred, StringComparison.OrdinalIgnoreCase))
            {
                idx = i;
                break;
            }
        }

        if (idx <= 0)
            return items.ToList();

        List<T> ordered = new(items.Count) { items[idx] };
        for (int i = 0; i < items.Count; i++)
        {
            if (i != idx)
                ordered.Add(items[i]);
        }
        return ordered;
    }

    public void PersistPartyPreferencesToConfig()
    {
        try
        {
            ArmySharedConfig cfg = ArmyLiveIpcHelper.LoadConfig();
            if (!string.IsNullOrWhiteSpace(ExplicitLeaderUsername))
                cfg.LeaderUsername = ExplicitLeaderUsername;
            cfg.PrivatePartyRoomEnabled = PrivatePartyRoomEnabled;
            cfg.PrivatePartyRoomNumber = PrivatePartyRoomNumber >= 1000 ? PrivatePartyRoomNumber : ArmyLiveIpcHelper.GenerateRandomPartyRoomNumber();
            cfg.AutoClassEnhanceBeforeQuest = AutoClassEnhanceBeforeQuest;
            cfg.PartySynergyClassesEnabled = PartySynergyClassesEnabled;
            cfg.PartyKeepAliveEnabled = true;
            cfg.FollowLeaderWhenIdle = FollowLeaderWhenIdle;
            cfg.PartyAntiLagEnabled = PartyAntiLagEnabled;
            cfg.PartyAutoBoostsEnabled = PartyAutoBoostsEnabled;
            cfg.StrictUltraMetaClasses = StrictUltraMetaClasses;
            cfg.PinnedUltraUsernames = ArmyLiveIpcHelper.ParsePinnedUltraUsernames(PinnedUltraUsernamesText);
            cfg.UltraCarryFifthWaveEnabled = UltraCarryFifthWaveEnabled;
            cfg.UltraClassQueueActive = false;
            cfg.UltraClassQueueDispatchedIndex = -1;
            ArmyLiveIpcHelper.SaveConfig(cfg);
        }
        catch { }
    }

    public int SyncPartyCboForAccounts(IReadOnlyList<string> usernames)
    {
        PersistPartyPreferencesToConfig();
        ArmySharedConfig cfg = ArmyLiveIpcHelper.LoadConfig();
        return ArmyLiveIpcHelper.SyncPartyAndPreQuestCboForSquad(usernames, cfg);
    }

    [RelayCommand]
    public void RandomizePartyRoom()
    {
        PrivatePartyRoomNumber = ArmyLiveIpcHelper.GenerateRandomPartyRoomNumber();
        MissionStatusText = $"Private Party Room diganti ke #{PrivatePartyRoomNumber}.";
    }

    [RelayCommand]
    public void InviteAllPartyNow()
    {
        List<ArmyMemberTelemetry> live = ArmyLiveIpcHelper.ReadLiveMembers().Where(m => m.Playing).ToList();
        if (live.Count < 2)
        {
            MissionStatusText = "Butuh minimal 2 akun aktif in-game untuk Invite Party.";
            return;
        }

        ArmySharedConfig cfg = ArmyLiveIpcHelper.LoadConfig();
        string preferredLeader = !string.IsNullOrWhiteSpace(ExplicitLeaderUsername) ? ExplicitLeaderUsername : cfg.LeaderUsername;
        ArmyMemberTelemetry leader = (!string.IsNullOrWhiteSpace(preferredLeader)
            ? live.FirstOrDefault(m => string.Equals(m.Username, preferredLeader, StringComparison.OrdinalIgnoreCase))
            : null) ?? live[0];

        cfg.LeaderUsername = leader.Username;
        cfg.PartyKeepAliveEnabled = true;
        ArmyLiveIpcHelper.SaveConfig(cfg);

        string targets = string.Join(",", live.Where(m => m.Pid != leader.Pid).Select(m => m.Username));
        ArmyLiveIpcHelper.SendTargetedCommand(leader.Pid, "PartyInvite", new Dictionary<string, string>
        {
            ["targets"] = targets
        });
        string ok = $"[Party] {leader.Username} mengirim Party Invite ke {live.Count - 1} akun ({targets}).";
        MissionStatusText = ok;
        LogWatchdog(ok);
    }

    [RelayCommand]
    public void GatherToLeaderNow()
    {
        List<ArmyMemberTelemetry> live = ArmyLiveIpcHelper.ReadLiveMembers().Where(m => m.Playing).ToList();
        if (live.Count < 2)
        {
            MissionStatusText = "Butuh minimal 2 akun aktif in-game untuk Kumpul ke Leader.";
            return;
        }

        ArmySharedConfig cfg = ArmyLiveIpcHelper.LoadConfig();
        string preferredLeader = !string.IsNullOrWhiteSpace(ExplicitLeaderUsername) ? ExplicitLeaderUsername : cfg.LeaderUsername;
        ArmyMemberTelemetry leader = (!string.IsNullOrWhiteSpace(preferredLeader)
            ? live.FirstOrDefault(m => string.Equals(m.Username, preferredLeader, StringComparison.OrdinalIgnoreCase))
            : null) ?? live[0];

        int targetRoom = leader.RoomNumber > 0
            ? leader.RoomNumber
            : (PrivatePartyRoomEnabled ? PrivatePartyRoomNumber : 0);

        ArmyLiveIpcHelper.SendBroadcastCommand("GatherToLeader", new Dictionary<string, string>
        {
            ["map"] = leader.MapName,
            ["room"] = targetRoom.ToString(),
            ["cell"] = string.IsNullOrWhiteSpace(leader.Cell) ? "Enter" : leader.Cell,
            ["pad"] = string.IsNullOrWhiteSpace(leader.Pad) ? "Spawn" : leader.Pad,
            ["leader"] = leader.Username
        });

        string ok = $"[Party] Mengumpulkan semua akun ke Leader {leader.Username} di /{leader.MapName}{(targetRoom > 0 ? $"-{targetRoom}" : "")} [{leader.Cell}].";
        MissionStatusText = ok;
        LogWatchdog(ok);
    }

    [RelayCommand]
    public void SmartEnhanceAllNow()
    {
        List<ArmyMemberTelemetry> live = ArmyLiveIpcHelper.ReadLiveMembers().Where(m => m.Playing).ToList();
        List<string> users = live.Count > 0
            ? live.Select(m => m.Username).Distinct(StringComparer.OrdinalIgnoreCase).ToList()
            : _accountManager.Accounts.Select(a => a.Username).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        int cboSynced = SyncPartyCboForAccounts(users);
        if (live.Count > 0)
            ArmyLiveIpcHelper.SendBroadcastCommand("SmartEnhanceNow");

        string ok = live.Count > 0
            ? $"[Auto Class & Enh] Sync CBO ({cboSynced} akun) + perintah Auto Class & Smart Enhance dikirim ke {live.Count} tab aktif!"
            : $"[Auto Class & Enh] CBO & Private Room (#{PrivatePartyRoomNumber}) disinkronkan untuk {cboSynced} akun (siap saat login).";
        MissionStatusText = ok;
        LogWatchdog(ok);
    }

    [RelayCommand]
    public void ParkYulgarPrivateNow()
    {
        PersistPartyPreferencesToConfig();
        int room = PrivatePartyRoomEnabled ? PrivatePartyRoomNumber : 0;
        ArmyLiveIpcHelper.SendBroadcastCommand("ParkPartySafeRoom", new Dictionary<string, string>
        {
            ["room"] = room.ToString()
        });
        string dest = room > 0 ? $"/yulgar-{room}" : "/yulgar";
        string ok = $"[Party] Memarkir & istirahat semua tab di {dest}.";
        MissionStatusText = ok;
        LogWatchdog(ok);
    }

    [RelayCommand]
    public void ToggleHeadlessAllNow()
    {
        List<ArmyMemberTelemetry> live = ArmyLiveIpcHelper.ReadLiveMembers().Where(m => m.Playing).ToList();
        bool turnOn = live.Count == 0 || !live.All(m => m.HeadlessMode);
        ArmyLiveIpcHelper.SendBroadcastCommand("SetHeadlessMode", new Dictionary<string, string>
        {
            ["mode"] = turnOn ? "true" : "false"
        });
        string msg = turnOn
            ? $"[Headless] Mengaktifkan Headless Mode di semua tab aktif ({live.Count} tab) — pantau live via Roadmap!"
            : $"[Headless] Mematikan Headless Mode (layar game aktif kembali di {live.Count} tab).";
        MissionStatusText = msg;
        LogWatchdog(msg);
    }

    [RelayCommand]
    public void TrimRamAllNow()
    {
        ArmyLiveIpcHelper.SendBroadcastCommand("TrimMemoryNow");
        try { Skua.Core.Utils.MemoryUtils.TrimWorkingSet(false); } catch { }
        string msg = "[RAM] Perintah Trim RAM dikirim ke seluruh tab KannaKiwek + Manager.";
        MissionStatusText = msg;
        LogWatchdog(msg);
    }

    public string BuildWatchdogLogClipboardText()
    {
        return WatchdogLogs.Count > 0
            ? string.Join(Environment.NewLine, WatchdogLogs)
            : "Belum ada log supervisor.";
    }

    [ObservableProperty]
    private bool _missionUseTabbedHost = true;

    [ObservableProperty]
    private bool _missionAutoFarmHero = true;

    [ObservableProperty]
    private int _missionStaggerSeconds = 2;

    [ObservableProperty]
    private bool _isMissionLaunching;

    [ObservableProperty]
    private string _missionStatusText = "Siap menjalankan misi Army sekali klik.";

    [ObservableProperty]
    private bool _watchdogEnabled = true;

    [ObservableProperty]
    private int _maxRamMb = 750;

    [ObservableProperty]
    private int _maxRelaunchesPerHour = 5;

    [ObservableProperty]
    private string _watchdogSummaryText = "Supervisor aktif • 0 tab terpantau";

    public bool IsUltraKind => string.Equals(MissionKind, "Ultra", StringComparison.OrdinalIgnoreCase);
    public bool IsStoryKind => string.Equals(MissionKind, "StagedStory", StringComparison.OrdinalIgnoreCase);
    public bool IsScriptKind => string.Equals(MissionKind, "ScriptCarry", StringComparison.OrdinalIgnoreCase);

    partial void OnMissionKindChanged(string value)
    {
        OnPropertyChanged(nameof(IsUltraKind));
        OnPropertyChanged(nameof(IsStoryKind));
        OnPropertyChanged(nameof(IsScriptKind));
    }

    partial void OnSelectedMissionChanged(ArmyMissionProfile? value)
    {
        if (value == null)
            return;
        MissionName = value.Name;
        MissionKind = value.MissionKind;
        MissionUltraPresetId = value.UltraPresetId;
        MissionFolderPath = value.FolderPath;
        MissionScriptPath = value.ScriptPath;
        MissionCarryGoal = value.CarryGoalItem;
        MissionServer = string.IsNullOrWhiteSpace(value.TargetServer) ? "Artix" : value.TargetServer;
        MissionUseTabbedHost = value.UseTabbedHost;
        MissionAutoFarmHero = value.AutoFarmMissingHero;
        MissionStaggerSeconds = Math.Clamp(value.StaggerSeconds, 1, 15);
    }

    partial void OnWatchdogEnabledChanged(bool value)
    {
        _settingsService.Set("ManagerWatchdogEnabled", value);
        LogWatchdog(value ? "Process Watchdog DIAKTIFKAN (penjaga AFK & crash)." : "Process Watchdog DIMATIKAN.");
        UpdateWatchdogSummary();
    }

    partial void OnMaxRamMbChanged(int value)
    {
        _settingsService.Set("ManagerWatchdogMaxRamMb", Math.Clamp(value, 0, 4096));
    }

    partial void OnMaxRelaunchesPerHourChanged(int value)
    {
        _settingsService.Set("ManagerWatchdogMaxRelaunchesPerHour", Math.Clamp(value, 1, 20));
    }

    private void LoadMissions()
    {
        Missions.Clear();
        List<ArmyMissionProfile>? loaded = null;
        try
        {
            if (File.Exists(MissionsPath))
                loaded = JsonSerializer.Deserialize<List<ArmyMissionProfile>>(File.ReadAllText(MissionsPath));
        }
        catch { }

        if (loaded == null || loaded.Count == 0)
        {
            loaded =
            [
                new ArmyMissionProfile
                {
                    Name = "Ultra Dailies F2P (4-Man Auto)",
                    MissionKind = "Ultra",
                    UltraPresetId = "ultra_dailies_f2p",
                    TargetServer = "Artix",
                    UseTabbedHost = true,
                    AutoFarmMissingHero = true,
                    StaggerSeconds = 2
                },
                new ArmyMissionProfile
                {
                    Name = "Ultra Speaker Weekly (4-Man F2P)",
                    MissionKind = "Ultra",
                    UltraPresetId = "ultra_speaker",
                    TargetServer = "Artix",
                    UseTabbedHost = true,
                    AutoFarmMissingHero = true,
                    StaggerSeconds = 2
                },
                new ArmyMissionProfile
                {
                    Name = "Champion Drakath Weekly (4-Man F2P)",
                    MissionKind = "Ultra",
                    UltraPresetId = "champion_drakath",
                    TargetServer = "Artix",
                    UseTabbedHost = true,
                    AutoFarmMissingHero = true,
                    StaggerSeconds = 2
                },
                new ArmyMissionProfile
                {
                    Name = "Story Party Bertahap — 13 Lords of Chaos",
                    MissionKind = "StagedStory",
                    FolderPath = @"Story\LordsofChaos",
                    TargetServer = "Artix",
                    UseTabbedHost = true,
                    StaggerSeconds = 2
                },
                new ArmyMissionProfile
                {
                    Name = "Farm ArchPaladin + Auto Carry",
                    MissionKind = "ScriptCarry",
                    ScriptPath = @"Good\ArchPaladin.cs",
                    CarryGoalItem = "ArchPaladin",
                    TargetServer = "Artix",
                    UseTabbedHost = true,
                    StaggerSeconds = 2
                }
            ];
            SaveMissionsToDisk(loaded);
        }

        foreach (ArmyMissionProfile m in loaded)
            Missions.Add(m);

        SelectedMission = Missions.FirstOrDefault();
    }

    private void SaveMissionsToDisk(IEnumerable<ArmyMissionProfile>? overrideList = null)
    {
        try
        {
            Directory.CreateDirectory(ClientFileSources.SkuaDIR);
            File.WriteAllText(MissionsPath, JsonSerializer.Serialize(overrideList ?? Missions, _prettyJson));
        }
        catch { }
    }

    [RelayCommand]
    public void RefreshTargetSources()
    {
        string prev = SelectedAccountSource;
        AccountSources.Clear();
        AccountSources.Add("Checked Accounts (Accounts Tab)");
        AccountSources.Add("All Managed Accounts");
        foreach (IGroupItemViewModel g in _accountManager.Groups)
        {
            if (!string.IsNullOrWhiteSpace(g.Name))
                AccountSources.Add($"Group: {g.Name}");
        }
        SelectedAccountSource = AccountSources.Contains(prev) ? prev : AccountSources[0];
        RefreshLeaderOptions();
    }

    [RelayCommand]
    private void SaveMissionProfile()
    {
        string name = string.IsNullOrWhiteSpace(MissionName) ? $"Mission {Missions.Count + 1}" : MissionName.Trim();
        ArmyMissionProfile profile = SelectedMission ?? new ArmyMissionProfile();
        profile.Name = name;
        profile.MissionKind = MissionKind;
        profile.UltraPresetId = MissionUltraPresetId;
        profile.FolderPath = MissionFolderPath;
        profile.ScriptPath = MissionScriptPath;
        profile.CarryGoalItem = MissionCarryGoal;
        profile.TargetServer = MissionServer;
        profile.UseTabbedHost = MissionUseTabbedHost;
        profile.AutoFarmMissingHero = MissionAutoFarmHero;
        profile.StaggerSeconds = Math.Clamp(MissionStaggerSeconds, 1, 15);

        if (!Missions.Contains(profile))
            Missions.Add(profile);

        SaveMissionsToDisk();
        MissionStatusText = $"Profil misi '{profile.Name}' disimpan.";
    }

    [RelayCommand]
    private void NewMissionProfile()
    {
        ArmyMissionProfile created = new()
        {
            Name = $"Custom Mission {Missions.Count + 1}",
            MissionKind = "ScriptCarry",
            TargetServer = "Artix"
        };
        Missions.Add(created);
        SelectedMission = created;
        SaveMissionsToDisk();
    }

    [RelayCommand]
    private void DeleteMissionProfile()
    {
        if (SelectedMission == null || Missions.Count <= 1)
            return;
        string removed = SelectedMission.Name;
        Missions.Remove(SelectedMission);
        SelectedMission = Missions.FirstOrDefault();
        SaveMissionsToDisk();
        MissionStatusText = $"Profil '{removed}' dihapus.";
    }

    [RelayCommand]
    private void BrowseMissionScript()
    {
        string? file = _fileDialogService.OpenFile(ClientFileSources.SkuaScriptsDIR, "Script Files (*.cs)|*.cs|All Files (*.*)|*.*");
        if (string.IsNullOrWhiteSpace(file))
            return;
        string root = Path.GetFullPath(ClientFileSources.SkuaScriptsDIR);
        string full = Path.GetFullPath(file);
        MissionScriptPath = full.StartsWith(root, StringComparison.OrdinalIgnoreCase)
            ? Path.GetRelativePath(root, full)
            : full;
    }

    private List<IAccountItemViewModel> ResolveSelectedAccounts()
    {
        if (SelectedAccountSource.StartsWith("Group: ", StringComparison.Ordinal))
        {
            string gName = SelectedAccountSource["Group: ".Length..];
            IGroupItemViewModel? grp = _accountManager.Groups.FirstOrDefault(g => string.Equals(g.Name, gName, StringComparison.OrdinalIgnoreCase));
            if (grp != null && grp.Accounts.Count > 0)
                return grp.Accounts.ToList();
        }

        if (string.Equals(SelectedAccountSource, "Checked Accounts (Accounts Tab)", StringComparison.Ordinal))
        {
            List<IAccountItemViewModel> checkedAccs = _accountManager.Accounts.Where(a => a.UseCheck).ToList();
            if (checkedAccs.Count > 0)
                return checkedAccs;
        }

        return _accountManager.Accounts.ToList();
    }

    [RelayCommand]
    private async Task LaunchMissionAsync()
    {
        if (IsMissionLaunching)
            return;

        List<IAccountItemViewModel> selected = ResolveSelectedAccounts();
        if (selected.Count == 0)
        {
            _dialogService.ShowMessageBox("Belum ada akun di tab Accounts untuk dijalankan.", "Army Mission Launcher");
            return;
        }

        selected = OrderWithPreferredLeader(selected, a => a.Username);

        List<string> pinnedUltraUsers = ArmyLiveIpcHelper.ParsePinnedUltraUsernames(PinnedUltraUsernamesText);
        List<string> preParkedUltraUsers = [];
        if (IsUltraKind && selected.Count > 4)
        {
            List<AccountVaultSnapshot> preVaults = ArmyLiveIpcHelper.ReadVaultSnapshots();
            List<ArmyMemberTelemetry> preLive = ArmyLiveIpcHelper.ReadLiveMembers();
            var (chosenUsers, parkedUsers, allOwned) = ArmyLiveIpcHelper.SelectAccountsForUltraLaunch(
                MissionUltraPresetId,
                selected.Select(a => a.Username).ToList(),
                ExplicitLeaderUsername,
                preLive,
                preVaults,
                MissionAutoFarmHero || UltraCarryFifthWaveEnabled,
                StrictUltraMetaClasses,
                pinnedUltraUsers);

            if (UltraCarryFifthWaveEnabled)
            {
                LogWatchdog($"[Ultra Pre-Check 2-Wave] Meluncurkan semua {selected.Count} akun (Wajib Hadir: {string.Join(", ", pinnedUltraUsers)}). Akun ke-5 akan diparkir saat Wave 1 lalu otomatis di-carry di Wave 2.");
            }
            else
            {
                selected = chosenUsers
                    .Select(u => selected.FirstOrDefault(a => string.Equals(a.Username, u, StringComparison.OrdinalIgnoreCase)))
                    .Where(a => a != null)
                    .Cast<IAccountItemViewModel>()
                    .ToList();
                preParkedUltraUsers = parkedUsers;

                if (parkedUsers.Count > 0)
                {
                    LogWatchdog($"[Ultra Pre-Check] Dari {chosenUsers.Count + parkedUsers.Count} akun, dipilih 4 akun optimal ({string.Join(", ", chosenUsers)}; Leader: {selected[0].Username}). Diparkir di luar party/room: {string.Join(", ", parkedUsers)}.");
                }
                else if (!allOwned && MissionAutoFarmHero)
                {
                    LogWatchdog($"[Ultra Pre-Check] Ada hero Ultra yang belum dimiliki → meluncurkan {selected.Count} akun untuk Carry Farm Hero dulu sebelum masuk Ultra 4-pemain.");
                }
            }
        }

        _missionCts?.Cancel();
        _missionCts = new CancellationTokenSource();
        CancellationToken ct = _missionCts.Token;

        IsMissionLaunching = true;
        try
        {
            string server = string.IsNullOrWhiteSpace(MissionServer) ? "Artix" : MissionServer.Trim();
            string hostId = MissionUseTabbedHost ? Guid.NewGuid().ToString("N") : string.Empty;
            _activeHostInstanceId = hostId;

            ArmySharedConfig cfg = ArmyLiveIpcHelper.LoadConfig();
            cfg.LeaderUsername = selected[0].Username;
            cfg.LeaderServerName = server;
            cfg.AutoSyncServerWithLeader = true;
            cfg.RoomGuardEnabled = false;
            cfg.PrivatePartyRoomEnabled = PrivatePartyRoomEnabled;
            cfg.PrivatePartyRoomNumber = PrivatePartyRoomNumber >= 1000 ? PrivatePartyRoomNumber : ArmyLiveIpcHelper.GenerateRandomPartyRoomNumber();
            cfg.AutoClassEnhanceBeforeQuest = AutoClassEnhanceBeforeQuest;
            cfg.PartySynergyClassesEnabled = PartySynergyClassesEnabled;
            cfg.PartyKeepAliveEnabled = true;
            cfg.FollowLeaderWhenIdle = FollowLeaderWhenIdle;
            cfg.PartyAntiLagEnabled = PartyAntiLagEnabled;
            cfg.PartyAutoBoostsEnabled = PartyAutoBoostsEnabled;
            cfg.StrictUltraMetaClasses = StrictUltraMetaClasses;
            cfg.PinnedUltraUsernames = pinnedUltraUsers;
            cfg.UltraCarryFifthWaveEnabled = UltraCarryFifthWaveEnabled;
            cfg.UltraClassQueueActive = false;
            cfg.UltraClassQueueDispatchedIndex = -1;
            if (IsUltraKind && preParkedUltraUsers.Count > 0)
            {
                cfg.ActiveUltraSquadUsernames = selected.Select(a => a.Username).ToList();
                cfg.ActiveUltraPresetId = MissionUltraPresetId;
            }
            else if (!IsUltraKind)
            {
                cfg.ActiveUltraSquadUsernames.Clear();
                cfg.ActiveUltraPresetId = string.Empty;
                cfg.UltraWave2Pending = false;
            }
            ArmyLiveIpcHelper.SaveConfig(cfg);
            ArmyLiveIpcHelper.SyncPartyAndPreQuestCboForSquad(selected.Select(a => a.Username).ToList(), cfg);

            List<ArmyMemberTelemetry> alreadyLive = ArmyLiveIpcHelper.ReadLiveMembers();
            if (IsUltraKind && preParkedUltraUsers.Count > 0)
            {
                HashSet<string> parkedSet = new(preParkedUltraUsers, StringComparer.OrdinalIgnoreCase);
                foreach (ArmyMemberTelemetry liveExtra in alreadyLive.Where(m => m.Playing && parkedSet.Contains(m.Username)))
                {
                    ArmyLiveIpcHelper.SendTargetedCommand(liveExtra.Pid, "ParkForUltra", new Dictionary<string, string>
                    {
                        ["parkMap"] = "battleon"
                    });
                }
            }
            int staggerMs = Math.Clamp(MissionStaggerSeconds, 1, 15) * 1000;

            for (int i = 0; i < selected.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                IAccountItemViewModel acc = selected[i];

                ArmyMemberTelemetry? existing = alreadyLive.FirstOrDefault(m =>
                    string.Equals(m.Username, acc.Username, StringComparison.OrdinalIgnoreCase));

                if (existing != null)
                {
                    EnrollSupervisedAccount(acc.Username, existing.Pid, null, hostId, server);
                    MissionStatusText = $"Akun {acc.Username} sudah aktif (PID {existing.Pid})...";
                    continue;
                }

                MissionStatusText = $"Membuka akun {i + 1}/{selected.Count}: {acc.Username} ({server})...";
                Process? proc = SpawnClientProcess(acc, server, hostId, scriptPath: null);
                if (proc != null)
                {
                    EnrollSupervisedAccount(acc.Username, proc.Id, proc, hostId, server);
                    LogWatchdog($"[Mission] Launch {acc.Username} (PID {proc.Id}) → {server}.");
                }

                if (i < selected.Count - 1)
                    await Task.Delay(staggerMs, ct);
            }

            // Wait for all squad accounts to report Playing == true in army_live\pid_*.json
            HashSet<string> expectedUsers = selected.Select(a => a.Username).ToHashSet(StringComparer.OrdinalIgnoreCase);
            DateTime waitStart = DateTime.UtcNow;
            List<ArmyMemberTelemetry> onlineSquad = [];

            while ((DateTime.UtcNow - waitStart).TotalSeconds < 120)
            {
                ct.ThrowIfCancellationRequested();
                List<ArmyMemberTelemetry> live = ArmyLiveIpcHelper.ReadLiveMembers();
                onlineSquad = live
                    .Where(m => m.Playing && expectedUsers.Contains(m.Username))
                    .ToList();

                MissionStatusText = $"Menunggu login in-game ({onlineSquad.Count}/{expectedUsers.Count} akun siap)...";
                if (onlineSquad.Count >= expectedUsers.Count)
                    break;

                await Task.Delay(1500, ct);
            }

            if (onlineSquad.Count == 0)
            {
                MissionStatusText = "Timeout menunggu akun login in-game (120d).";
                LogWatchdog("[Mission] Timeout — belum ada akun yang masuk in-game.");
                return;
            }

            await DispatchCurrentMissionToMembersAsync(onlineSquad, ct, expectedUsers.ToList());
        }
        catch (OperationCanceledException)
        {
            MissionStatusText = "Peluncuran misi dibatalkan.";
        }
        catch (Exception ex)
        {
            MissionStatusText = $"Error misi: {ex.Message}";
            LogWatchdog($"[Mission Error] {ex.Message}");
        }
        finally
        {
            IsMissionLaunching = false;
        }
    }

    [RelayCommand]
    private async Task DispatchMissionToLiveTabsAsync()
    {
        List<ArmyMemberTelemetry> livePlaying = ArmyLiveIpcHelper.ReadLiveMembers().Where(m => m.Playing).ToList();
        if (livePlaying.Count == 0)
        {
            MissionStatusText = "Belum ada tab akun yang sedang in-game.";
            return;
        }

        EnrollLiveTabs();
        await DispatchCurrentMissionToMembersAsync(livePlaying, CancellationToken.None);
    }

    private async Task DispatchCurrentMissionToMembersAsync(
        List<ArmyMemberTelemetry> squad,
        CancellationToken ct,
        IReadOnlyList<string>? expectedUsernames = null)
    {
        if (squad.Count == 0)
            return;

        squad = OrderWithPreferredLeader(squad, m => m.Username);

        PersistPartyPreferencesToConfig();
        ArmySharedConfig preSyncCfg = ArmyLiveIpcHelper.LoadConfig();

        if (IsUltraKind)
        {
            // Screen ALL online accounts BEFORE forming party so the optimal 4 unique-class accounts are chosen
            // (with Pinned Core accounts guaranteed present) and any 5th+ account is cleanly parked (or queued for Wave 2)!
            List<string> pinnedUltraUsers = ArmyLiveIpcHelper.ParsePinnedUltraUsernames(PinnedUltraUsernamesText);
            List<AccountVaultSnapshot> vaults = ArmyLiveIpcHelper.ReadVaultSnapshots();
            var (ultraSquad, roles, scriptFull, missingJobs) = ArmyLiveIpcHelper.PrepareUltraPresetForSquad(
                MissionUltraPresetId,
                squad,
                vaults,
                ExplicitLeaderUsername,
                StrictUltraMetaClasses,
                pinnedUltraUsers);

            if (ultraSquad.Count == 0)
            {
                MissionStatusText = "Tidak ada akun yang tersedia untuk misi Ultra.";
                return;
            }

            var wave2Plan = UltraCarryFifthWaveEnabled && squad.Count > 4
                ? ArmyLiveIpcHelper.BuildWave2UltraPlan(
                    MissionUltraPresetId,
                    squad,
                    ultraSquad,
                    vaults,
                    ExplicitLeaderUsername,
                    StrictUltraMetaClasses,
                    pinnedUltraUsers)
                : null;

            if (wave2Plan.HasValue && wave2Plan.Value.MissingHeroJobs.Count > 0)
            {
                foreach (var w2Job in wave2Plan.Value.MissingHeroJobs)
                {
                    if (!missingJobs.Any(j => j.Member.Pid == w2Job.Member.Pid && string.Equals(j.ClassName, w2Job.ClassName, StringComparison.OrdinalIgnoreCase)))
                        missingJobs.Add(w2Job);
                }
            }

            if (MissionAutoFarmHero && missingJobs.Count > 0)
            {
                // During Hero Farm (+Carry), all online accounts can party together to carry the farm fast
                ArmyLiveIpcHelper.SyncPartyAndPreQuestCboForSquad(squad.Select(m => m.Username).ToList(), preSyncCfg);

                ArmySharedConfig cfg = ArmyLiveIpcHelper.LoadConfig();
                cfg.LeaderUsername = squad[0].Username;
                cfg.ActiveUltraSquadUsernames.Clear();
                cfg.ActiveUltraPresetId = string.Empty;
                cfg.UltraClassQueueActive = false;
                cfg.UltraClassQueueDispatchedIndex = -1;
                cfg.RoomGuardEnabled = false;
                cfg.StagedQueueActive = false;
                cfg.CarrySupportEnabled = true;
                cfg.CarryFocusOneTargetAtATime = true;
                cfg.CarryTaskName = "Farm Hero Ultra";
                cfg.CarryTargetUsernames = missingJobs.Select(j => j.Member.Username).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                cfg.CarryActiveFocusUsername = cfg.CarryTargetUsernames[0];
                cfg.CarryGoalItemName = missingJobs.Select(j => j.ClassName).Distinct(StringComparer.OrdinalIgnoreCase).Count() == 1
                    ? missingJobs[0].ClassName
                    : string.Empty;
                cfg.CarryPerUserGoalItems = missingJobs
                    .GroupBy(j => j.Member.Username, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(g => g.Key, g => g.First().ClassName, StringComparer.OrdinalIgnoreCase);
                foreach (string clsName in missingJobs.Select(j => j.ClassName).Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    if (!cfg.ExtraTrackedItems.Contains(clsName, StringComparer.OrdinalIgnoreCase))
                        cfg.ExtraTrackedItems.Add(clsName);
                }
                cfg.CarryNextScriptPath = File.Exists(scriptFull) ? scriptFull : string.Empty;
                cfg.CarryNextTargetUsernames = ultraSquad.Select(m => m.Username).ToList();
                cfg.CarryNextUltraPresetId = MissionUltraPresetId;
                cfg.CarryNextUltraRoles = roles;
                if (wave2Plan.HasValue)
                {
                    cfg.UltraWave2Pending = true;
                    cfg.UltraWave2PresetId = MissionUltraPresetId;
                    cfg.UltraWave2OptionsStorage = wave2Plan.Value.OptionsStorage;
                    cfg.UltraWave2ScriptPath = File.Exists(wave2Plan.Value.ScriptFullPath) ? wave2Plan.Value.ScriptFullPath : scriptFull;
                    cfg.UltraWave2SquadUsernames = wave2Plan.Value.Wave2Squad.Select(m => m.Username).ToList();
                    cfg.UltraWave2Roles = wave2Plan.Value.Wave2Assignments;
                }
                else
                {
                    cfg.UltraWave2Pending = false;
                    cfg.UltraWave2SquadUsernames.Clear();
                    cfg.UltraWave2Roles.Clear();
                }
                ArmyLiveIpcHelper.SaveConfig(cfg);

                if (squad.Count >= 2)
                {
                    string farmTargets = string.Join(",", squad.Skip(1).Select(m => m.Username));
                    ArmyLiveIpcHelper.SendTargetedCommand(squad[0].Pid, "PartyInvite", new Dictionary<string, string>
                    {
                        ["targets"] = farmTargets
                    });
                    await Task.Delay(400, ct);
                }

                foreach (var job in missingJobs)
                    ArmyLiveIpcHelper.SendTargetedCommand(job.Member.Pid, "RunScript", new Dictionary<string, string> { ["path"] = job.FarmFullPath });

                string msg = $"[Mission Ultra] {missingJobs.Count} akun belum punya hero F2P Meta → Auto Farm (+Carry {squad.Count} akun) dulu sebelum lanjut Ultra 4-pemain.";
                MissionStatusText = msg;
                LogWatchdog(msg);
                ArmyLiveIpcHelper.AppendActivityLog(msg);
                return;
            }

            List<ArmyMemberTelemetry> parkedExtras = squad
                .Where(m => !ultraSquad.Any(u => u.Pid == m.Pid))
                .ToList();

            ArmyMemberTelemetry ultraLeader = ultraSquad[0];

            ArmySharedConfig cleanCfg = ArmyLiveIpcHelper.LoadConfig();
            cleanCfg.LeaderUsername = ultraLeader.Username;
            cleanCfg.ActiveUltraSquadUsernames = ultraSquad.Select(m => m.Username).ToList();
            cleanCfg.ActiveUltraPresetId = MissionUltraPresetId;
            cleanCfg.UltraWave1DispatchedUtc = DateTime.UtcNow;
            if (wave2Plan.HasValue)
            {
                cleanCfg.UltraWave2Pending = true;
                cleanCfg.UltraWave2PresetId = MissionUltraPresetId;
                cleanCfg.UltraWave2OptionsStorage = wave2Plan.Value.OptionsStorage;
                cleanCfg.UltraWave2ScriptPath = File.Exists(wave2Plan.Value.ScriptFullPath) ? wave2Plan.Value.ScriptFullPath : scriptFull;
                cleanCfg.UltraWave2SquadUsernames = wave2Plan.Value.Wave2Squad.Select(m => m.Username).ToList();
                cleanCfg.UltraWave2Roles = wave2Plan.Value.Wave2Assignments;
            }
            else
            {
                cleanCfg.UltraWave2Pending = false;
                cleanCfg.UltraWave2PresetId = string.Empty;
                cleanCfg.UltraWave2OptionsStorage = string.Empty;
                cleanCfg.UltraWave2ScriptPath = string.Empty;
                cleanCfg.UltraWave2SquadUsernames.Clear();
                cleanCfg.UltraWave2Roles.Clear();
            }
            cleanCfg.UltraClassQueueActive = false;
            cleanCfg.UltraClassQueueDispatchedIndex = -1;
            cleanCfg.RoomGuardEnabled = false;
            cleanCfg.StagedQueueActive = false;
            cleanCfg.CarrySupportEnabled = false;
            cleanCfg.CarryTargetUsernames.Clear();
            cleanCfg.CarryPerUserGoalItems.Clear();
            cleanCfg.CarryNextUltraPresetId = string.Empty;
            cleanCfg.CarryNextUltraRoles.Clear();
            ArmyLiveIpcHelper.SaveConfig(cleanCfg);

            ArmyLiveIpcHelper.SyncPartyAndPreQuestCboForSquad(ultraSquad.Select(m => m.Username).ToList(), cleanCfg);

            // Isolate any 5th+ account BEFORE sending Ultra PartyInvites so it never enters party or 4-man Ultra room
            if (parkedExtras.Count > 0)
            {
                foreach (ArmyMemberTelemetry extra in parkedExtras)
                {
                    ArmyLiveIpcHelper.SendTargetedCommand(extra.Pid, "ParkForUltra", new Dictionary<string, string>
                    {
                        ["parkMap"] = "battleon"
                    });
                }
                await Task.Delay(400, ct);
            }

            if (ultraSquad.Count >= 2)
            {
                string ultraTargets = string.Join(",", ultraSquad.Skip(1).Select(m => m.Username));
                ArmyLiveIpcHelper.SendTargetedCommand(ultraLeader.Pid, "PartyInvite", new Dictionary<string, string>
                {
                    ["targets"] = ultraTargets
                });
                await Task.Delay(400, ct);
            }

            ArmyLiveIpcHelper.ClearStaleUltraSyncFiles();

            foreach (ArmyRoleAssignment r in roles)
            {
                ArmyMemberTelemetry? m = ultraSquad.FirstOrDefault(x => string.Equals(x.Username, r.AccountUsername, StringComparison.OrdinalIgnoreCase));
                if (m == null)
                    continue;

                ArmyLiveIpcHelper.SendTargetedCommand(m.Pid, "ApplyRole", new Dictionary<string, string>
                {
                    ["role"] = r.RoleName,
                    ["className"] = r.ClassName,
                    ["potion"] = r.PotionOrScroll,
                    ["skillMode"] = r.SkillMode
                });
                if (File.Exists(scriptFull))
                    ArmyLiveIpcHelper.SendTargetedCommand(m.Pid, "RunScript", new Dictionary<string, string> { ["path"] = scriptFull });
            }

            string parkedNote = parkedExtras.Count > 0
                ? (wave2Plan.HasValue
                    ? $" | Wave 2 Carry antre: {string.Join(", ", parkedExtras.Select(p => p.Username))}"
                    : $" | Diparkir: {string.Join(", ", parkedExtras.Select(p => p.Username))}")
                : string.Empty;
            string okMsg = $"[Mission Ultra] '{MissionUltraPresetId}' dimulai pada {ultraSquad.Count} akun ({string.Join(", ", roles.Select(r => $"{r.AccountUsername}={r.ClassName}"))}){parkedNote}!";
            MissionStatusText = okMsg;
            LogWatchdog(okMsg);
            ArmyLiveIpcHelper.AppendActivityLog(okMsg);
            return;
        }

        // Non-Ultra missions: clear any previous 4-man Ultra squad restriction so all accounts reunite in party
        if (preSyncCfg.ActiveUltraSquadUsernames.Count > 0 || !string.IsNullOrWhiteSpace(preSyncCfg.ActiveUltraPresetId))
        {
            preSyncCfg.ActiveUltraSquadUsernames.Clear();
            preSyncCfg.ActiveUltraPresetId = string.Empty;
            ArmyLiveIpcHelper.SaveConfig(preSyncCfg);
        }

        ArmyLiveIpcHelper.SyncPartyAndPreQuestCboForSquad(squad.Select(m => m.Username).ToList(), preSyncCfg);

        // Send PartyInvite from Leader to all other squad members
        ArmyMemberTelemetry leader = squad[0];
        if (squad.Count >= 2)
        {
            string targets = string.Join(",", squad.Skip(1).Select(m => m.Username));
            ArmyLiveIpcHelper.SendTargetedCommand(leader.Pid, "PartyInvite", new Dictionary<string, string>
            {
                ["targets"] = targets
            });
            await Task.Delay(400, ct);
        }

        if (IsStoryKind)
        {
            bool includeMember = squad.All(m => m.IsMember);
            List<ManagerChapterInfo> chapters = ArmyLiveIpcHelper.DiscoverChaptersForMission(MissionFolderPath, includeMember);
            if (chapters.Count == 0)
            {
                MissionStatusText = $"Tidak ada chapter ditemukan di folder '{MissionFolderPath}'.";
                return;
            }

            ArmySharedConfig cfg = ArmyLiveIpcHelper.LoadConfig();
            cfg.LeaderUsername = leader.Username;
            cfg.RoomGuardEnabled = false;
            cfg.CarrySupportEnabled = true;
            cfg.CarryFocusOneTargetAtATime = true;
            cfg.StagedQueueActive = true;
            cfg.StagedQueueName = MissionName;
            cfg.StagedQueueIndex = 0;
            cfg.StagedQueueDispatchedIndex = -1;
            cfg.UltraClassQueueActive = false;
            cfg.UltraClassQueueDispatchedIndex = -1;
            cfg.StagedParticipantUsernames = squad.Select(m => m.Username).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            cfg.StagedExpectedUsernames = (expectedUsernames != null && expectedUsernames.Count > 0
                ? expectedUsernames
                : cfg.StagedParticipantUsernames)
                .Where(u => !string.IsNullOrWhiteSpace(u))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            cfg.StagedChapters = chapters.Select(c => new ArmyStagedChapterStep
            {
                Name = c.Name,
                ScriptPath = c.FullScriptPath,
                CheckSlot = c.CheckSlot,
                CheckValue = c.CheckValue
            }).ToList();

            foreach (int slot in chapters.Select(c => c.CheckSlot).Where(s => s > 0).Distinct().Take(24))
            {
                if (cfg.ExtraTrackedSlots.Count < 45 && !cfg.ExtraTrackedSlots.Contains(slot))
                    cfg.ExtraTrackedSlots.Add(slot);
            }
            cfg.ActiveUltraSquadUsernames.Clear();
            cfg.ActiveUltraPresetId = string.Empty;
            ArmyLiveIpcHelper.SaveConfig(cfg);

            string msg = $"[Mission Story] Party Bertahap '{MissionName}' ({chapters.Count} chapter) aktif untuk {squad.Count} akun (Leader: {leader.Username})!";
            MissionStatusText = msg;
            LogWatchdog(msg);
            ArmyLiveIpcHelper.AppendActivityLog(msg);
        }
        else
        {
            string fullPath = Path.IsPathRooted(MissionScriptPath)
                ? MissionScriptPath
                : Path.Combine(ClientFileSources.SkuaScriptsDIR, MissionScriptPath);
            if (!File.Exists(fullPath))
            {
                MissionStatusText = $"Script tidak ditemukan: {MissionScriptPath}";
                return;
            }

            ArmySharedConfig cfg = ArmyLiveIpcHelper.LoadConfig();
            cfg.LeaderUsername = leader.Username;
            cfg.RoomGuardEnabled = false;
            cfg.StagedQueueActive = false;
            cfg.UltraClassQueueActive = false;
            cfg.UltraClassQueueDispatchedIndex = -1;
            cfg.ActiveUltraSquadUsernames.Clear();
            cfg.ActiveUltraPresetId = string.Empty;
            cfg.CarrySupportEnabled = true;
            cfg.CarryFocusOneTargetAtATime = true;
            cfg.CarryTaskName = string.IsNullOrWhiteSpace(MissionName) ? Path.GetFileNameWithoutExtension(fullPath) : MissionName;
            cfg.CarryGoalItemName = (MissionCarryGoal ?? string.Empty).Trim();
            cfg.CarryTargetUsernames = squad.Select(m => m.Username).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            cfg.CarryActiveFocusUsername = cfg.CarryTargetUsernames[0];
            ArmyLiveIpcHelper.SaveConfig(cfg);

            foreach (ArmyMemberTelemetry m in squad)
                ArmyLiveIpcHelper.SendTargetedCommand(m.Pid, "RunScript", new Dictionary<string, string> { ["path"] = fullPath });

            string msg = $"[Mission Script] Menjalankan {Path.GetFileName(fullPath)} + Auto Carry pada {squad.Count} akun.";
            MissionStatusText = msg;
            LogWatchdog(msg);
            ArmyLiveIpcHelper.AppendActivityLog(msg);
        }
    }

    /// <summary>
    /// Called from ProgressionRecapViewModel (Feature #3) to farm missing accounts with Auto Carry.
    /// </summary>
    public async Task LaunchRoadmapFarmWithCarryAsync(
        string goalName,
        string goalItemName,
        List<(string Username, string ScriptFullPath)> missingJobs,
        List<string> readyUsernames)
    {
        if (missingJobs.Count == 0)
            return;

        List<ArmyMemberTelemetry> live = ArmyLiveIpcHelper.ReadLiveMembers().Where(m => m.Playing).ToList();
        List<string> allInvolved = missingJobs.Select(j => j.Username)
            .Concat(readyUsernames)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        allInvolved = OrderWithPreferredLeader(allInvolved, u => u);

        string server = string.IsNullOrWhiteSpace(MissionServer) ? "Artix" : MissionServer.Trim();
        string hostId = string.IsNullOrWhiteSpace(_activeHostInstanceId) ? Guid.NewGuid().ToString("N") : _activeHostInstanceId;

        SyncPartyCboForAccounts(allInvolved);
        ArmySharedConfig preCfg = ArmyLiveIpcHelper.LoadConfig();
        preCfg.LeaderUsername = allInvolved[0];
        preCfg.LeaderServerName = server;
        preCfg.AutoSyncServerWithLeader = true;
        preCfg.ActiveUltraSquadUsernames.Clear();
        preCfg.ActiveUltraPresetId = string.Empty;
        ArmyLiveIpcHelper.SaveConfig(preCfg);

        // Launch any involved accounts that are not yet open
        foreach (string user in allInvolved)
        {
            if (live.Any(m => string.Equals(m.Username, user, StringComparison.OrdinalIgnoreCase)))
                continue;

            IAccountItemViewModel? acc = _accountManager.Accounts.FirstOrDefault(a =>
                string.Equals(a.Username, user, StringComparison.OrdinalIgnoreCase));
            if (acc == null)
                continue;

            Process? proc = SpawnClientProcess(acc, server, hostId, scriptPath: null);
            if (proc != null)
            {
                EnrollSupervisedAccount(acc.Username, proc.Id, proc, hostId, server);
                await Task.Delay(1800);
            }
        }

        // Wait up to 90s for at least all missing runners to appear Playing
        HashSet<string> neededRunners = missingJobs.Select(j => j.Username).ToHashSet(StringComparer.OrdinalIgnoreCase);
        DateTime start = DateTime.UtcNow;
        while ((DateTime.UtcNow - start).TotalSeconds < 90)
        {
            live = ArmyLiveIpcHelper.ReadLiveMembers().Where(m => m.Playing).ToList();
            if (neededRunners.All(u => live.Any(m => string.Equals(m.Username, u, StringComparison.OrdinalIgnoreCase))))
                break;
            await Task.Delay(1500);
        }

        List<ArmyMemberTelemetry> involvedLive = OrderWithPreferredLeader(
            live.Where(m => allInvolved.Contains(m.Username, StringComparer.OrdinalIgnoreCase)).ToList(),
            m => m.Username);

        if (involvedLive.Count >= 2)
        {
            ArmyMemberTelemetry roadLeader = involvedLive[0];
            string targets = string.Join(",", involvedLive.Skip(1).Select(m => m.Username));
            ArmyLiveIpcHelper.SendTargetedCommand(roadLeader.Pid, "PartyInvite", new Dictionary<string, string>
            {
                ["targets"] = targets
            });
            await Task.Delay(400);
        }

        ArmySharedConfig cfg = ArmyLiveIpcHelper.LoadConfig();
        cfg.LeaderUsername = involvedLive.FirstOrDefault()?.Username ?? allInvolved[0];
        cfg.RoomGuardEnabled = false;
        cfg.StagedQueueActive = false;
        cfg.UltraClassQueueActive = false;
        cfg.UltraClassQueueDispatchedIndex = -1;
        cfg.ActiveUltraSquadUsernames.Clear();
        cfg.ActiveUltraPresetId = string.Empty;
        cfg.CarrySupportEnabled = true;
        cfg.CarryFocusOneTargetAtATime = true;
        cfg.CarryTaskName = $"Roadmap: {goalName}";
        cfg.CarryGoalItemName = goalItemName;
        cfg.CarryTargetUsernames = missingJobs.Select(j => j.Username).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        cfg.CarryActiveFocusUsername = cfg.CarryTargetUsernames[0];
        ArmyLiveIpcHelper.SaveConfig(cfg);

        int dispatched = 0;
        foreach (var (username, scriptPath) in missingJobs)
        {
            ArmyMemberTelemetry? m = live.FirstOrDefault(x => string.Equals(x.Username, username, StringComparison.OrdinalIgnoreCase));
            if (m != null && File.Exists(scriptPath))
            {
                ArmyLiveIpcHelper.SendTargetedCommand(m.Pid, "RunScript", new Dictionary<string, string> { ["path"] = scriptPath });
                dispatched++;
            }
        }

        string msg = $"[Roadmap Farm] {dispatched} akun mulai farm '{goalName}' + {readyUsernames.Count} akun siap Carry (fokus {cfg.CarryActiveFocusUsername}).";
        MissionStatusText = msg;
        LogWatchdog(msg);
        ArmyLiveIpcHelper.AppendActivityLog(msg);
    }

    /// <summary>
    /// Called from Seasons & Scripts Hub to directly play a single script or a full seasonal event folder (StagedStory Party)
    /// without requiring the user to browse Windows folders.
    /// </summary>
    public async Task<string> LaunchFromScriptsHubAsync(
        string title,
        string? fullScriptPath,
        string? seasonalFolderPath,
        List<IAccountItemViewModel> targetAccounts,
        bool targetLiveTabsOnly,
        string server,
        bool useTabbedHost,
        bool autoPartyAndCarry,
        CancellationToken ct = default)
    {
        string safeServer = string.IsNullOrWhiteSpace(server) ? "Artix" : server.Trim();

        if (!string.IsNullOrWhiteSpace(fullScriptPath) && !File.Exists(fullScriptPath))
            return $"Script tidak ditemukan: {fullScriptPath}";

        List<ArmyMemberTelemetry> livePlaying = ArmyLiveIpcHelper.ReadLiveMembers()
            .Where(m => m.Playing)
            .ToList();

        if (targetLiveTabsOnly)
        {
            if (livePlaying.Count == 0)
                return "Belum ada tab akun yang sedang aktif in-game.";

            EnrollLiveTabs();
            return await DispatchQuickPlayToLiveSquadAsync(title, fullScriptPath, seasonalFolderPath, livePlaying, autoPartyAndCarry, ct);
        }

        if (targetAccounts.Count == 0)
            return "Belum ada akun terpilih untuk dijalankan.";

        targetAccounts = OrderWithPreferredLeader(targetAccounts, a => a.Username);
        SyncPartyCboForAccounts(targetAccounts.Select(a => a.Username).ToList());

        // Fast path: 1 solo account running a single script without staged folder mode
        if (targetAccounts.Count == 1 && string.IsNullOrWhiteSpace(seasonalFolderPath) && !string.IsNullOrWhiteSpace(fullScriptPath))
        {
            IAccountItemViewModel solo = targetAccounts[0];
            ArmyMemberTelemetry? existingSolo = livePlaying.FirstOrDefault(m =>
                string.Equals(m.Username, solo.Username, StringComparison.OrdinalIgnoreCase));

            if (existingSolo != null)
            {
                EnrollSupervisedAccount(solo.Username, existingSolo.Pid, null, _activeHostInstanceId, safeServer);
                ArmyLiveIpcHelper.SendTargetedCommand(existingSolo.Pid, "RunScript", new Dictionary<string, string>
                {
                    ["path"] = fullScriptPath
                });
                string liveMsg = $"[Quick Play] Mengirim '{Path.GetFileName(fullScriptPath)}' langsung ke tab aktif {solo.Username}!";
                MissionStatusText = liveMsg;
                LogWatchdog(liveMsg);
                return liveMsg;
            }

            Process? soloProc = SpawnClientProcess(solo, safeServer, hostInstanceId: string.Empty, scriptPath: fullScriptPath);
            if (soloProc == null)
                return $"Gagal membuka client untuk {solo.Username}.";

            EnrollSupervisedAccount(solo.Username, soloProc.Id, soloProc, string.Empty, safeServer);
            string launchMsg = $"[Quick Play] Membuka {solo.Username} ({safeServer}) & langsung jalankan {Path.GetFileName(fullScriptPath)}!";
            MissionStatusText = launchMsg;
            LogWatchdog(launchMsg);
            return launchMsg;
        }

        // Multi-account or Seasonal Party (StagedStory) launch pipeline
        string hostId = useTabbedHost ? Guid.NewGuid().ToString("N") : string.Empty;
        if (!string.IsNullOrWhiteSpace(hostId))
            _activeHostInstanceId = hostId;

        ArmySharedConfig cfg = ArmyLiveIpcHelper.LoadConfig();
        cfg.LeaderUsername = targetAccounts[0].Username;
        cfg.LeaderServerName = safeServer;
        cfg.AutoSyncServerWithLeader = true;
        cfg.RoomGuardEnabled = false;
        ArmyLiveIpcHelper.SaveConfig(cfg);

        List<ArmyMemberTelemetry> alreadyLive = ArmyLiveIpcHelper.ReadLiveMembers();
        for (int i = 0; i < targetAccounts.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            IAccountItemViewModel acc = targetAccounts[i];
            ArmyMemberTelemetry? existing = alreadyLive.FirstOrDefault(m =>
                string.Equals(m.Username, acc.Username, StringComparison.OrdinalIgnoreCase));

            if (existing != null)
            {
                EnrollSupervisedAccount(acc.Username, existing.Pid, null, hostId, safeServer);
                continue;
            }

            // If multi-account without Party/Carry and single script, pass --run-script directly for zero wait
            string? startupScript = (!autoPartyAndCarry && string.IsNullOrWhiteSpace(seasonalFolderPath)) ? fullScriptPath : null;
            Process? proc = SpawnClientProcess(acc, safeServer, hostId, startupScript);
            if (proc != null)
            {
                EnrollSupervisedAccount(acc.Username, proc.Id, proc, hostId, safeServer);
                LogWatchdog($"[Quick Play] Launch {acc.Username} (PID {proc.Id}) -> {safeServer}.");
            }

            if (i < targetAccounts.Count - 1)
                await Task.Delay(1800, ct);
        }

        if (!autoPartyAndCarry && string.IsNullOrWhiteSpace(seasonalFolderPath) && !string.IsNullOrWhiteSpace(fullScriptPath))
        {
            // Dispatch RunScript to any accounts that were already live
            foreach (IAccountItemViewModel acc in targetAccounts)
            {
                ArmyMemberTelemetry? existing = livePlaying.FirstOrDefault(m =>
                    string.Equals(m.Username, acc.Username, StringComparison.OrdinalIgnoreCase));
                if (existing != null)
                {
                    ArmyLiveIpcHelper.SendTargetedCommand(existing.Pid, "RunScript", new Dictionary<string, string>
                    {
                        ["path"] = fullScriptPath
                    });
                }
            }
            string directMsg = $"[Quick Play] Menjalankan '{Path.GetFileName(fullScriptPath)}' pada {targetAccounts.Count} akun ({safeServer}).";
            MissionStatusText = directMsg;
            LogWatchdog(directMsg);
            return directMsg;
        }

        // Wait up to 120s for accounts to enter in-game before PartyInvite + StagedStory / Carry dispatch
        HashSet<string> expected = targetAccounts.Select(a => a.Username).ToHashSet(StringComparer.OrdinalIgnoreCase);
        DateTime waitStart = DateTime.UtcNow;
        List<ArmyMemberTelemetry> readySquad = [];
        while ((DateTime.UtcNow - waitStart).TotalSeconds < 120)
        {
            ct.ThrowIfCancellationRequested();
            readySquad = ArmyLiveIpcHelper.ReadLiveMembers()
                .Where(m => m.Playing && expected.Contains(m.Username))
                .ToList();
            if (readySquad.Count >= expected.Count)
                break;
            await Task.Delay(1500, ct);
        }

        if (readySquad.Count == 0)
            return "Timeout menunggu akun login in-game (120d).";

        return await DispatchQuickPlayToLiveSquadAsync(
            title, fullScriptPath, seasonalFolderPath, readySquad, autoPartyAndCarry, ct, expected.ToList());
    }

    private async Task<string> DispatchQuickPlayToLiveSquadAsync(
        string title,
        string? fullScriptPath,
        string? seasonalFolderPath,
        List<ArmyMemberTelemetry> squad,
        bool autoPartyAndCarry,
        CancellationToken ct,
        IReadOnlyList<string>? expectedUsernames = null)
    {
        if (squad.Count == 0)
            return "Belum ada akun in-game.";

        squad = OrderWithPreferredLeader(squad, m => m.Username);
        SyncPartyCboForAccounts(squad.Select(m => m.Username).ToList());

        ArmyMemberTelemetry leader = squad[0];
        if (autoPartyAndCarry && squad.Count >= 2)
        {
            string targets = string.Join(",", squad.Skip(1).Select(m => m.Username));
            ArmyLiveIpcHelper.SendTargetedCommand(leader.Pid, "PartyInvite", new Dictionary<string, string>
            {
                ["targets"] = targets
            });
            await Task.Delay(400, ct);
        }

        if (!string.IsNullOrWhiteSpace(seasonalFolderPath))
        {
            bool includeMember = squad.All(m => m.IsMember);
            List<ManagerChapterInfo> chapters = ArmyLiveIpcHelper.DiscoverChaptersForMission(seasonalFolderPath, includeMember);
            if (chapters.Count == 0)
                return $"Tidak ada chapter runnable ditemukan di '{seasonalFolderPath}'.";

            ArmySharedConfig cfg = ArmyLiveIpcHelper.LoadConfig();
            cfg.LeaderUsername = leader.Username;
            cfg.RoomGuardEnabled = false;
            cfg.CarrySupportEnabled = autoPartyAndCarry && squad.Count >= 2;
            cfg.CarryFocusOneTargetAtATime = true;
            cfg.StagedQueueActive = true;
            cfg.StagedQueueName = title;
            cfg.StagedQueueIndex = 0;
            cfg.StagedQueueDispatchedIndex = -1;
            cfg.StagedParticipantUsernames = squad.Select(m => m.Username).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            cfg.StagedExpectedUsernames = (expectedUsernames != null && expectedUsernames.Count > 0
                ? expectedUsernames
                : cfg.StagedParticipantUsernames)
                .Where(u => !string.IsNullOrWhiteSpace(u))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            cfg.StagedChapters = chapters.Select(c => new ArmyStagedChapterStep
            {
                Name = c.Name,
                ScriptPath = c.FullScriptPath,
                CheckSlot = c.CheckSlot,
                CheckValue = c.CheckValue
            }).ToList();

            foreach (int slot in chapters.Select(c => c.CheckSlot).Where(s => s > 0).Distinct().Take(24))
            {
                if (cfg.ExtraTrackedSlots.Count < 45 && !cfg.ExtraTrackedSlots.Contains(slot))
                    cfg.ExtraTrackedSlots.Add(slot);
            }
            cfg.ActiveUltraSquadUsernames.Clear();
            cfg.ActiveUltraPresetId = string.Empty;
            ArmyLiveIpcHelper.SaveConfig(cfg);

            string partyMsg = $"[Seasonal Party] '{title}' ({chapters.Count} chapter bertahap) aktif pada {squad.Count} akun (Leader: {leader.Username})!";
            MissionStatusText = partyMsg;
            LogWatchdog(partyMsg);
            ArmyLiveIpcHelper.AppendActivityLog(partyMsg);
            return partyMsg;
        }

        if (string.IsNullOrWhiteSpace(fullScriptPath) || !File.Exists(fullScriptPath))
            return "File script tidak valid.";

        ArmySharedConfig scriptCfg = ArmyLiveIpcHelper.LoadConfig();
        scriptCfg.LeaderUsername = leader.Username;
        scriptCfg.RoomGuardEnabled = false;
        scriptCfg.StagedQueueActive = false;
        scriptCfg.UltraClassQueueActive = false;
        scriptCfg.UltraClassQueueDispatchedIndex = -1;
        scriptCfg.CarrySupportEnabled = autoPartyAndCarry && squad.Count >= 2;
        scriptCfg.CarryFocusOneTargetAtATime = true;
        scriptCfg.CarryTaskName = string.IsNullOrWhiteSpace(title) ? Path.GetFileNameWithoutExtension(fullScriptPath) : title;
        scriptCfg.CarryGoalItemName = string.Empty;
        scriptCfg.CarryTargetUsernames = squad.Select(m => m.Username).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        scriptCfg.CarryActiveFocusUsername = scriptCfg.CarryTargetUsernames[0];
        scriptCfg.ActiveUltraSquadUsernames.Clear();
        scriptCfg.ActiveUltraPresetId = string.Empty;
        ArmyLiveIpcHelper.SaveConfig(scriptCfg);

        foreach (ArmyMemberTelemetry m in squad)
            ArmyLiveIpcHelper.SendTargetedCommand(m.Pid, "RunScript", new Dictionary<string, string> { ["path"] = fullScriptPath });

        string okMsg = $"[Quick Play] Menjalankan {Path.GetFileName(fullScriptPath)} pada {squad.Count} akun" +
                       (scriptCfg.CarrySupportEnabled ? $" (+Auto Party & Carry, Leader: {leader.Username})." : ".");
        MissionStatusText = okMsg;
        LogWatchdog(okMsg);
        ArmyLiveIpcHelper.AppendActivityLog(okMsg);
        return okMsg;
    }

    [RelayCommand]
    private Task LaunchMandatoryUltraClassesOnAllAccountsAsync() => LaunchMandatoryUltraClassesAsync(launchOfflineAccounts: true);

    /// <summary>
    /// Enforces that ALL selected accounts (e.g. all 5 accounts) sequentially obtain all 9 Mandatory F2P Ultra Meta Classes.
    /// Accounts that already own the active stage's class automatically enter Carry Support (focusing 1 target at a time).
    /// </summary>
    public async Task LaunchMandatoryUltraClassesAsync(bool launchOfflineAccounts = true)
    {
        if (IsMissionLaunching)
            return;

        List<ArmyUltraClassStep> steps = ArmyLiveIpcHelper.BuildMandatoryUltraClassSteps();
        if (steps.Count == 0)
        {
            MissionStatusText = "Script farming class Ultra belum ditemukan di folder Scripts.";
            return;
        }

        List<IAccountItemViewModel> selected = ResolveSelectedAccounts();
        if (selected.Count == 0)
        {
            _dialogService.ShowMessageBox("Belum ada akun di tab Accounts untuk dijalankan.", "Wajib Semua Class Ultra");
            return;
        }

        selected = OrderWithPreferredLeader(selected, a => a.Username);

        _missionCts?.Cancel();
        _missionCts = new CancellationTokenSource();
        CancellationToken ct = _missionCts.Token;

        IsMissionLaunching = true;
        try
        {
            string server = string.IsNullOrWhiteSpace(MissionServer) ? "Artix" : MissionServer.Trim();
            string hostId = MissionUseTabbedHost ? Guid.NewGuid().ToString("N") : string.Empty;
            _activeHostInstanceId = hostId;

            ArmySharedConfig preCfg = ArmyLiveIpcHelper.LoadConfig();
            preCfg.LeaderUsername = selected[0].Username;
            preCfg.LeaderServerName = server;
            preCfg.AutoSyncServerWithLeader = true;
            preCfg.RoomGuardEnabled = false;
            preCfg.StagedQueueActive = false;
            preCfg.UltraClassQueueActive = false;
            preCfg.UltraClassQueueDispatchedIndex = -1;
            preCfg.ActiveUltraSquadUsernames.Clear();
            preCfg.ActiveUltraPresetId = string.Empty;
            preCfg.PrivatePartyRoomEnabled = PrivatePartyRoomEnabled;
            preCfg.PrivatePartyRoomNumber = PrivatePartyRoomNumber >= 1000 ? PrivatePartyRoomNumber : ArmyLiveIpcHelper.GenerateRandomPartyRoomNumber();
            preCfg.AutoClassEnhanceBeforeQuest = AutoClassEnhanceBeforeQuest;
            preCfg.PartySynergyClassesEnabled = PartySynergyClassesEnabled;
            preCfg.PartyKeepAliveEnabled = true;
            preCfg.FollowLeaderWhenIdle = FollowLeaderWhenIdle;
            preCfg.PartyAntiLagEnabled = PartyAntiLagEnabled;
            preCfg.PartyAutoBoostsEnabled = PartyAutoBoostsEnabled;
            preCfg.StrictUltraMetaClasses = StrictUltraMetaClasses;
            ArmyLiveIpcHelper.SaveConfig(preCfg);
            ArmyLiveIpcHelper.SyncPartyAndPreQuestCboForSquad(selected.Select(a => a.Username).ToList(), preCfg);

            if (launchOfflineAccounts)
            {
                List<ArmyMemberTelemetry> alreadyLive = ArmyLiveIpcHelper.ReadLiveMembers();
                int staggerMs = Math.Clamp(MissionStaggerSeconds, 1, 15) * 1000;
                for (int i = 0; i < selected.Count; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    IAccountItemViewModel acc = selected[i];
                    ArmyMemberTelemetry? existing = alreadyLive.FirstOrDefault(m =>
                        string.Equals(m.Username, acc.Username, StringComparison.OrdinalIgnoreCase));
                    if (existing != null)
                    {
                        EnrollSupervisedAccount(acc.Username, existing.Pid, null, hostId, server);
                        continue;
                    }

                    MissionStatusText = $"[Wajib Class Ultra] Membuka akun {i + 1}/{selected.Count}: {acc.Username}...";
                    Process? proc = SpawnClientProcess(acc, server, hostId, scriptPath: null);
                    if (proc != null)
                        EnrollSupervisedAccount(acc.Username, proc.Id, proc, hostId, server);
                    if (i < selected.Count - 1)
                        await Task.Delay(staggerMs, ct);
                }

                HashSet<string> expectedSet = selected.Select(a => a.Username).ToHashSet(StringComparer.OrdinalIgnoreCase);
                DateTime waitStart = DateTime.UtcNow;
                while ((DateTime.UtcNow - waitStart).TotalSeconds < 120)
                {
                    ct.ThrowIfCancellationRequested();
                    List<ArmyMemberTelemetry> live = ArmyLiveIpcHelper.ReadLiveMembers();
                    int readyCount = live.Count(m => m.Playing && expectedSet.Contains(m.Username));
                    MissionStatusText = $"[Wajib Class Ultra] Menunggu login in-game ({readyCount}/{expectedSet.Count})...";
                    if (readyCount >= expectedSet.Count)
                        break;
                    await Task.Delay(1500, ct);
                }
            }

            List<ArmyMemberTelemetry> onlineSquad = OrderWithPreferredLeader(
                ArmyLiveIpcHelper.ReadLiveMembers()
                    .Where(m => m.Playing && selected.Any(a => string.Equals(a.Username, m.Username, StringComparison.OrdinalIgnoreCase)))
                    .ToList(),
                m => m.Username);

            if (onlineSquad.Count == 0)
            {
                MissionStatusText = "[Wajib Class Ultra] Belum ada akun in-game.";
                return;
            }

            ArmyMemberTelemetry leader = onlineSquad[0];
            if (onlineSquad.Count >= 2)
            {
                string targets = string.Join(",", onlineSquad.Skip(1).Select(m => m.Username));
                ArmyLiveIpcHelper.SendTargetedCommand(leader.Pid, "PartyInvite", new Dictionary<string, string>
                {
                    ["targets"] = targets
                });
                await Task.Delay(400, ct);
            }

            ArmySharedConfig cfg = ArmyLiveIpcHelper.LoadConfig();
            cfg.LeaderUsername = leader.Username;
            cfg.ActiveUltraSquadUsernames.Clear();
            cfg.ActiveUltraPresetId = string.Empty;
            cfg.RoomGuardEnabled = false;
            cfg.StagedQueueActive = false;
            cfg.CarrySupportEnabled = true;
            cfg.CarryFocusOneTargetAtATime = true;
            cfg.UltraClassQueueActive = true;
            cfg.UltraClassQueueIndex = 0;
            cfg.UltraClassQueueDispatchedIndex = -1;
            cfg.UltraClassSteps = steps;
            cfg.UltraClassParticipantUsernames = onlineSquad.Select(m => m.Username).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            cfg.UltraClassExpectedUsernames = selected.Select(a => a.Username).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            foreach (ArmyUltraClassStep st in steps)
            {
                if (!cfg.ExtraTrackedItems.Contains(st.ClassName, StringComparer.OrdinalIgnoreCase))
                    cfg.ExtraTrackedItems.Add(st.ClassName);
            }
            ArmyLiveIpcHelper.SaveConfig(cfg);

            string okMsg = $"[Wajib Class Ultra] Aktif untuk {onlineSquad.Count} akun ({steps.Count} class meta bertahap + Auto Carry fokus 1 target)!";
            MissionStatusText = okMsg;
            LogWatchdog(okMsg);
            ArmyLiveIpcHelper.AppendActivityLog(okMsg);
        }
        catch (OperationCanceledException)
        {
            MissionStatusText = "Wajib Semua Class Ultra dibatalkan.";
        }
        catch (Exception ex)
        {
            MissionStatusText = $"Error Wajib Class Ultra: {ex.Message}";
            LogWatchdog($"[Wajib Class Ultra Error] {ex.Message}");
        }
        finally
        {
            IsMissionLaunching = false;
        }
    }

    [RelayCommand]
    private void OpenSeasonsHub()
    {
        Ioc.Default.GetService<ManagerMainViewModel>()?.SelectTabByContent<ScriptUpdaterViewModel>();
    }

    [RelayCommand]
    private void StopMissionAndDisarm()
    {
        _missionCts?.Cancel();
        WatchdogEnabled = false;

        lock (_superviseLock)
        {
            foreach (SupervisedTabRow row in SupervisedTabs)
                row.IntentionallyStopped = true;
        }

        ArmySharedConfig cfg = ArmyLiveIpcHelper.LoadConfig();
        cfg.StagedQueueActive = false;
        cfg.StagedChapters.Clear();
        cfg.StagedParticipantUsernames.Clear();
        cfg.StagedExpectedUsernames.Clear();
        cfg.CarrySupportEnabled = false;
        cfg.CarryTargetUsernames.Clear();
        cfg.CarryNextScriptPath = string.Empty;
        cfg.CarryNextTargetUsernames.Clear();
        cfg.CarryPerUserGoalItems.Clear();
        cfg.CarryNextUltraPresetId = string.Empty;
        cfg.CarryNextUltraRoles.Clear();
        cfg.ActiveUltraSquadUsernames.Clear();
        cfg.ActiveUltraPresetId = string.Empty;
        cfg.UltraClassQueueActive = false;
        cfg.UltraClassQueueDispatchedIndex = -1;
        cfg.UltraClassSteps.Clear();
        cfg.UltraClassParticipantUsernames.Clear();
        cfg.UltraClassExpectedUsernames.Clear();
        ArmyLiveIpcHelper.SaveConfig(cfg);

        ArmyLiveIpcHelper.SendBroadcastCommand("StopScript");
        MissionStatusText = "Misi dihentikan & Process Watchdog di-disarm.";
        LogWatchdog("Stop Mission & Disarm Watchdog dijalankan.");
    }

    [RelayCommand]
    public void EnrollLiveTabs()
    {
        List<ArmyMemberTelemetry> live = ArmyLiveIpcHelper.ReadLiveMembers();
        int added = 0;
        foreach (ArmyMemberTelemetry m in live)
        {
            Process? proc = null;
            try { proc = Process.GetProcessById(m.Pid); } catch { }
            if (EnrollSupervisedAccount(m.Username, m.Pid, proc, _activeHostInstanceId, string.IsNullOrWhiteSpace(m.ServerName) ? MissionServer : m.ServerName))
                added++;
        }
        LogWatchdog($"Sinkronisasi supervisor: {live.Count} tab live terpantau (+{added} baru).");
        UpdateWatchdogSummary();
    }

    public void DisarmForIntentionalShutdown(bool disableWatchdogToggle = false)
    {
        if (disableWatchdogToggle)
            WatchdogEnabled = false;
        try { _missionCts?.Cancel(); } catch { }
        lock (_superviseLock)
        {
            foreach (SupervisedTabRow r in SupervisedTabs)
                r.IntentionallyStopped = true;
        }
    }

    public void MarkIntentionalStopForProcess(string? accountOrLabel, int pid)
    {
        List<string> matchedUsers = [];
        lock (_superviseLock)
        {
            foreach (SupervisedTabRow r in SupervisedTabs)
            {
                bool pidMatch = pid > 0 && r.Pid == pid;
                bool nameMatch = !string.IsNullOrWhiteSpace(accountOrLabel)
                    && string.Equals(r.Username, accountOrLabel.Trim(), StringComparison.OrdinalIgnoreCase);
                if (pidMatch || nameMatch)
                {
                    r.IntentionallyStopped = true;
                    matchedUsers.Add(r.Username);
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(accountOrLabel) && !matchedUsers.Contains(accountOrLabel.Trim(), StringComparer.OrdinalIgnoreCase))
            matchedUsers.Add(accountOrLabel.Trim());

        Skua.Core.Services.ArmyCoordinatorService.RecordIntentionalUserClose(
            matchedUsers,
            pid > 0 ? new[] { pid } : null,
            closedEntireHost: false);
    }

    [RelayCommand]
    private async Task DisarmAndCloseAllAsync()
    {
        DisarmForIntentionalShutdown(disableWatchdogToggle: true);
        List<SupervisedTabRow> snapshot;
        lock (_superviseLock)
        {
            snapshot = SupervisedTabs.ToList();
        }

        await Task.Run(async () =>
        {
            HashSet<int> closedPids = [];
            foreach (SupervisedTabRow r in snapshot)
            {
                try
                {
                    Process? p = r.OsProcess;
                    if (p == null && r.Pid > 0)
                        try { p = Process.GetProcessById(r.Pid); } catch { }
                    if (p != null && !p.HasExited)
                    {
                        closedPids.Add(p.Id);
                        await ProcessCloser.CloseAsync(p, ProcessCloser.DefaultTimeout);
                    }
                    if (r.Pid > 0)
                        Skua.Core.Models.Native.KannaKiwekRustBridge.TryRemoveTelemetry(r.Pid);
                }
                catch { }
            }

            // Close any remaining KannaKiwek processes (including parent TabbedHostWindow shell)
            try
            {
                foreach (Process p in Process.GetProcessesByName("KannaKiwek"))
                {
                    try
                    {
                        if (p.Id == Environment.ProcessId || closedPids.Contains(p.Id))
                            continue;
                        if (!p.HasExited)
                            await ProcessCloser.CloseAsync(p, ProcessCloser.DefaultTimeout);
                    }
                    catch { }
                    finally
                    {
                        try { p.Dispose(); } catch { }
                    }
                }
            }
            catch { }
        });

        Dispatcher.UIThread.Post(() =>
        {
            lock (_superviseLock)
                SupervisedTabs.Clear();
            UpdateWatchdogSummary();
        });
        LogWatchdog("Seluruh tab yang diawasi ditutup dengan aman (Watchdog dimatikan).");
    }

    private void OnExternalProcessAdded(AddProcessMessage msg)
    {
        if (msg.SuppressWatchdog || msg.Process == null || string.IsNullOrWhiteSpace(msg.AccountName))
            return;

        IAccountItemViewModel? matchedAcc = _accountManager.Accounts.FirstOrDefault(a =>
            string.Equals(a.Username, msg.AccountName, StringComparison.OrdinalIgnoreCase)
            || string.Equals(a.DisplayName, msg.AccountName, StringComparison.OrdinalIgnoreCase));

        if (matchedAcc != null)
        {
            // Do not overwrite an actively supervised live row with a newly spawned Named-Pipe forwarder stub.
            lock (_superviseLock)
            {
                SupervisedTabRow? existing = SupervisedTabs.FirstOrDefault(r =>
                    string.Equals(r.Username, matchedAcc.Username, StringComparison.OrdinalIgnoreCase));
                if (existing != null && existing.SeenLiveTelemetry && !existing.IntentionallyStopped)
                    return;
            }

            // KannaKiwek.exe without --embed always launches via TabbedHostWindow / Named-Pipe forwarder
            // (which exits in ~0.2s when forwarding to an existing host). Pass pid=0, proc=null so
            // WatchdogTick binds to the real embedded child PID once live telemetry arrives.
            EnrollSupervisedAccount(matchedAcc.Username, 0, null, _activeHostInstanceId, MissionServer);
        }
    }

    private bool EnrollSupervisedAccount(string username, int pid, Process? proc, string hostId, string server)
    {
        if (string.IsNullOrWhiteSpace(username))
            return false;

        // Only bind an OS Process directly when called from explicit live-telemetry sync (EnrollLiveTabs).
        // All freshly spawned KannaKiwek.exe processes are pipe-capable and bind once telemetry arrives.
        bool hasVerifiedLivePid = pid > 0 && proc != null;
        Process? trackedProc = hasVerifiedLivePid ? proc : null;

        bool isNew = false;
        Dispatcher.UIThread.Post(() =>
        {
            lock (_superviseLock)
            {
                SupervisedTabRow? row = SupervisedTabs.FirstOrDefault(r =>
                    string.Equals(r.Username, username, StringComparison.OrdinalIgnoreCase));

                if (row == null)
                {
                    row = new SupervisedTabRow
                    {
                        Username = username,
                        Pid = hasVerifiedLivePid ? pid : 0,
                        OsProcess = trackedProc,
                        HostInstanceId = hostId,
                        TargetServer = server,
                        Status = hasVerifiedLivePid ? "Live" : "Starting",
                        Server = server,
                        SpawnedUtc = DateTime.UtcNow,
                        SeenLiveTelemetry = hasVerifiedLivePid
                    };
                    SupervisedTabs.Add(row);
                    isNew = true;
                }
                else
                {
                    if (hasVerifiedLivePid)
                    {
                        row.Pid = pid;
                        row.OsProcess = trackedProc;
                        row.SeenLiveTelemetry = true;
                    }
                    else
                    {
                        row.Pid = 0;
                        row.OsProcess = null;
                        row.SpawnedUtc = DateTime.UtcNow;
                        row.SeenLiveTelemetry = false;
                    }
                    if (!string.IsNullOrWhiteSpace(hostId))
                        row.HostInstanceId = hostId;
                    row.TargetServer = server;
                    row.IntentionallyStopped = false;
                    row.HighRamStrikes = 0;
                }
            }
            UpdateWatchdogSummary();
        });
        return isNew;
    }

    private void WatchdogTick()
    {
        if (_disposed)
            return;

        List<ArmyMemberTelemetry> live = ArmyLiveIpcHelper.ReadLiveMembers();
        Dictionary<string, ArmyMemberTelemetry> liveByUser = live
            .GroupBy(m => m.Username, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.LastHeartbeatUtc).First(), StringComparer.OrdinalIgnoreCase);

        ArmySharedConfig cfg = ArmyLiveIpcHelper.LoadConfig();
        string leaderServer = !string.IsNullOrWhiteSpace(cfg.LeaderServerName) ? cfg.LeaderServerName : MissionServer;

        List<SupervisedTabRow> rows;
        lock (_superviseLock)
            rows = SupervisedTabs.ToList();

        foreach (SupervisedTabRow row in rows)
        {
            liveByUser.TryGetValue(row.Username, out ArmyMemberTelemetry? tel);

            // Rebind supervised row to actual live child PID (essential for Tabbed Host --embed children)
            if (tel != null && tel.Pid > 0)
            {
                row.SeenLiveTelemetry = true;
                bool needRebind = row.Pid != tel.Pid || row.OsProcess == null;
                if (!needRebind && row.OsProcess != null)
                {
                    try { row.OsProcess.Refresh(); if (row.OsProcess.HasExited) needRebind = true; }
                    catch { needRebind = true; }
                }
                if (needRebind)
                {
                    int boundPid = tel.Pid;
                    try { row.OsProcess = Process.GetProcessById(boundPid); }
                    catch { row.OsProcess = null; }
                    Dispatcher.UIThread.Post(() => row.Pid = boundPid);
                }
            }

            bool exited = false;
            long ramMb = tel?.WorkingSetMb ?? 0;
            bool isTabbed = !string.IsNullOrWhiteSpace(row.HostInstanceId);
            double sinceSpawnSec = (DateTime.UtcNow - row.SpawnedUtc).TotalSeconds;
            bool freshHeartbeat = tel != null && (DateTime.UtcNow - tel.LastHeartbeatUtc).TotalSeconds < 18;
            bool reloggingGrace = tel != null
                && string.Equals(tel.Status, "Relogging", StringComparison.OrdinalIgnoreCase)
                && (DateTime.UtcNow - tel.LastHeartbeatUtc).TotalSeconds < 40;

            if (freshHeartbeat || reloggingGrace)
            {
                exited = false;
                if (row.IntentionallyStopped
                    && freshHeartbeat
                    && tel != null
                    && tel.Pid > 0
                    && !(cfg.IntentionallyClosedPids?.Contains(tel.Pid) ?? false))
                {
                    // User re-opened this account externally (e.g. TabbedHostWindow '+' Quick Launch): resume supervision
                    row.IntentionallyStopped = false;
                    row.SpawnedUtc = DateTime.UtcNow;
                }
                if (row.OsProcess != null)
                {
                    try
                    {
                        row.OsProcess.Refresh();
                        if (!row.OsProcess.HasExited)
                            ramMb = row.OsProcess.WorkingSet64 / (1024 * 1024);
                    }
                    catch { }
                }
            }
            else if (!row.SeenLiveTelemetry && sinceSpawnSec < 75)
            {
                // Startup grace window while TabbedHost spawns embedded child & Flash loads
                exited = false;
            }
            else
            {
                try
                {
                    if (row.OsProcess == null && row.Pid > 0)
                    {
                        try { row.OsProcess = Process.GetProcessById(row.Pid); } catch { }
                    }

                    if (row.OsProcess != null)
                    {
                        row.OsProcess.Refresh();
                        exited = row.OsProcess.HasExited;
                        if (!exited)
                            ramMb = row.OsProcess.WorkingSet64 / (1024 * 1024);
                    }
                    else if (tel == null)
                    {
                        exited = true;
                    }
                }
                catch
                {
                    exited = tel == null;
                }
            }

            if (tel != null && !string.IsNullOrWhiteSpace(tel.LoadedScriptPath))
                row.LastKnownScriptPath = tel.LoadedScriptPath;

            string statusText = exited
                ? "Exited"
                : (tel?.HeadlessMode == true ? $"{(tel.Status ?? "Live")} [H]" : (tel?.Status ?? "Starting"));
            string serverText = !string.IsNullOrWhiteSpace(tel?.ServerName) ? tel!.ServerName : row.TargetServer;
            string scriptLabel = !string.IsNullOrWhiteSpace(tel?.LoadedScriptName)
                ? tel!.LoadedScriptName
                : (!string.IsNullOrWhiteSpace(row.LastKnownScriptPath) ? Path.GetFileName(row.LastKnownScriptPath) : "-");

            Dispatcher.UIThread.Post(() =>
            {
                row.Status = statusText;
                row.Server = serverText;
                row.RamMb = ramMb;
                row.LastScript = scriptLabel;
            });

            if (!WatchdogEnabled || row.IntentionallyStopped || row.IsRelaunching)
                continue;

            bool closedWholeHost = cfg.AllClientsClosedByUserUtc > row.SpawnedUtc.AddSeconds(-2);
            bool closedUser = cfg.IntentionallyClosedUsernamesUtc != null
                && cfg.IntentionallyClosedUsernamesUtc.TryGetValue(row.Username, out DateTime closedUserUtc)
                && closedUserUtc > row.SpawnedUtc.AddSeconds(-2);
            bool closedPid = row.Pid > 0
                && cfg.IntentionallyClosedPids != null
                && cfg.IntentionallyClosedPids.Contains(row.Pid);
            if (exited && (closedWholeHost || closedUser || closedPid))
            {
                row.IntentionallyStopped = true;
                Dispatcher.UIThread.Post(() =>
                {
                    row.Status = "Closed by User";
                    row.Note = "Ditutup manual oleh user";
                });
                LogWatchdog($"[Watchdog] {row.Username} ditutup manual oleh user — auto-relaunch dilewati.");
                continue;
            }

            // 1. RAM Budget Guard (3 consecutive strikes = 9s above MaxRamMb)
            if (!exited && MaxRamMb >= 350 && ramMb > MaxRamMb && !string.Equals(tel?.Status, "Relogging", StringComparison.OrdinalIgnoreCase))
            {
                row.HighRamStrikes++;
                if (row.HighRamStrikes >= 3)
                {
                    row.HighRamStrikes = 0;
                    _ = RestartSupervisedRowAsync(row, leaderServer, cfg, $"RAM {ramMb} MB > batas {MaxRamMb} MB", closeFirst: true);
                }
            }
            else
            {
                row.HighRamStrikes = 0;
            }

            // 2. Crash / Unexpected Process Exit Auto-Relaunch
            if (exited)
            {
                _ = RestartSupervisedRowAsync(row, leaderServer, cfg, "Proses tertutup tak terduga (crash/exit)", closeFirst: false);
            }
        }

        Dispatcher.UIThread.Post(UpdateWatchdogSummary);
    }

    private async Task RestartSupervisedRowAsync(
        SupervisedTabRow row,
        string preferredServer,
        ArmySharedConfig cfg,
        string reason,
        bool closeFirst)
    {
        if (row.IsRelaunching || row.IntentionallyStopped)
            return;

        DateTime now = DateTime.UtcNow;
        if ((now - row.LastRelaunchUtc).TotalSeconds < 12)
            return;

        while (row.RelaunchTimestamps.Count > 0 && (now - row.RelaunchTimestamps.Peek()).TotalMinutes > 60)
            row.RelaunchTimestamps.Dequeue();

        if (row.RelaunchTimestamps.Count >= Math.Max(1, MaxRelaunchesPerHour))
        {
            Dispatcher.UIThread.Post(() => row.Note = $"Batas relaunch ({MaxRelaunchesPerHour}/jam) tercapai");
            return;
        }

        IAccountItemViewModel? acc = _accountManager.Accounts.FirstOrDefault(a =>
            string.Equals(a.Username, row.Username, StringComparison.OrdinalIgnoreCase));
        if (acc == null)
            return;

        row.IsRelaunching = true;
        row.LastRelaunchUtc = now;
        row.RelaunchTimestamps.Enqueue(now);

        try
        {
            LogWatchdog($"[Watchdog] {row.Username}: {reason} → auto-relaunch...");
            if (closeFirst)
            {
                int oldPid = row.Pid;
                Process? targetProc = row.OsProcess;
                if ((targetProc == null || targetProc.HasExited) && oldPid > 0)
                {
                    try { targetProc = Process.GetProcessById(oldPid); } catch { targetProc = null; }
                }
                if (targetProc != null && !targetProc.HasExited)
                {
                    try { await ProcessCloser.CloseAsync(targetProc, ProcessCloser.DefaultTimeout); } catch { }
                }
                if (oldPid > 0)
                    Skua.Core.Models.Native.KannaKiwekRustBridge.TryRemoveTelemetry(oldPid);
            }

            await Task.Delay(3000);
            if (!WatchdogEnabled || row.IntentionallyStopped)
                return;

            // Final anti-duplicate guard: if the account already appeared live while waiting, rebind instead of spawning a duplicate!
            ArmyMemberTelemetry? alreadyBack = ArmyLiveIpcHelper.ReadLiveMembers()
                .Where(m => string.Equals(m.Username, row.Username, StringComparison.OrdinalIgnoreCase)
                            && (DateTime.UtcNow - m.LastHeartbeatUtc).TotalSeconds < 20)
                .OrderByDescending(m => m.LastHeartbeatUtc)
                .FirstOrDefault();
            if (alreadyBack != null)
            {
                row.SeenLiveTelemetry = true;
                try { row.OsProcess = Process.GetProcessById(alreadyBack.Pid); } catch { row.OsProcess = null; }
                Dispatcher.UIThread.Post(() =>
                {
                    row.Pid = alreadyBack.Pid;
                    row.Status = alreadyBack.Status;
                    row.Note = $"Rebound PID {alreadyBack.Pid}";
                });
                LogWatchdog($"[Watchdog] {row.Username} sudah aktif kembali (PID {alreadyBack.Pid}), batal relaunch ganda.");
                return;
            }

            string targetServer = !string.IsNullOrWhiteSpace(preferredServer) ? preferredServer : row.TargetServer;
            bool letCoordinatorDispatch = cfg.StagedQueueActive || cfg.CarrySupportEnabled;
            string? resumeScript = (!letCoordinatorDispatch && !string.IsNullOrWhiteSpace(row.LastKnownScriptPath) && File.Exists(row.LastKnownScriptPath))
                ? row.LastKnownScriptPath
                : null;

            Process? newProc = SpawnClientProcess(acc, targetServer, row.HostInstanceId, resumeScript);
            if (newProc != null)
            {
                row.SpawnedUtc = DateTime.UtcNow;
                row.SeenLiveTelemetry = false;
                row.OsProcess = null;
                Dispatcher.UIThread.Post(() =>
                {
                    row.Pid = 0;
                    row.RelaunchCount++;
                    row.Status = "Relaunched";
                    row.Note = $"Restarted {DateTime.Now:HH:mm:ss}";
                });
                LogWatchdog($"[Watchdog] {row.Username} berhasil dibuka ulang (PID {newProc.Id}) ke {targetServer}.");
            }
        }
        catch (Exception ex)
        {
            LogWatchdog($"[Watchdog Error] Gagal relaunch {row.Username}: {ex.Message}");
        }
        finally
        {
            row.IsRelaunching = false;
        }
    }

    private Process? SpawnClientProcess(IAccountItemViewModel acc, string server, string hostInstanceId, string? scriptPath)
    {
        try
        {
            string exePath = SkuaExecutableLocator.ExecutablePath;
            ProcessStartInfo psi = new(exePath)
            {
                WorkingDirectory = SkuaExecutableLocator.WorkingDirectory,
                ArgumentList =
                {
                    "-u", acc.Username,
                    "-p", acc.Password,
                    "-s", string.IsNullOrWhiteSpace(server) ? "Artix" : server
                }
            };

            if (!string.IsNullOrWhiteSpace(hostInstanceId))
            {
                psi.ArgumentList.Add("--host-instance");
                psi.ArgumentList.Add(hostInstanceId);
            }

            if (_settingsService.Get("syncTheme", false))
            {
                psi.ArgumentList.Add("--use-theme");
                psi.ArgumentList.Add(_settingsService.Get("CurrentTheme", "no-theme"));
            }

            if (!string.IsNullOrWhiteSpace(scriptPath) && File.Exists(scriptPath))
            {
                psi.ArgumentList.Add("--run-script");
                psi.ArgumentList.Add(scriptPath);
            }

            Process? p = Process.Start(psi);
            if (p != null)
                StrongReferenceMessenger.Default.Send(new AddProcessMessage(p, acc.DisplayOrUsername));
            return p;
        }
        catch
        {
            return null;
        }
    }

    private void UpdateWatchdogSummary()
    {
        int total;
        int alive;
        long totalRam;
        lock (_superviseLock)
        {
            total = SupervisedTabs.Count;
            alive = SupervisedTabs.Count(r => !string.Equals(r.Status, "Exited", StringComparison.OrdinalIgnoreCase));
            totalRam = SupervisedTabs.Sum(r => r.RamMb);
        }

        string state = WatchdogEnabled ? "AKTIF" : "NONAKTIF";
        string rustTag = KannaKiwekRustBridge.IsAvailable
            ? (KannaKiwekRustBridge.TryGetStats(out _, out ulong reads, out ulong writes)
                ? $"Rust Core ON ({reads + writes:N0} RAM ops) • "
                : "Rust Core ON • ")
            : string.Empty;
        WatchdogSummaryText = $"{rustTag}Supervisor {state} • {alive}/{total} tab aktif • Total RAM {totalRam:N0} MB";
    }

    private void LogWatchdog(string message)
    {
        string line = $"[{DateTime.Now:HH:mm:ss}] {message}";
        Dispatcher.UIThread.Post(() =>
        {
            WatchdogLogs.Insert(0, line);
            while (WatchdogLogs.Count > 50)
                WatchdogLogs.RemoveAt(WatchdogLogs.Count - 1);
        });
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _missionCts?.Cancel();
        _missionCts?.Dispose();
        _watchdogTimer.Dispose();
        StrongReferenceMessenger.Default.UnregisterAll(this);
    }
}
