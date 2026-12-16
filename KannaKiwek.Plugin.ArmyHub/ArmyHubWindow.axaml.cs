using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Skua.Core.Interfaces;
using Skua.Core.Interfaces.Services;
using Skua.Core.Models;

namespace Skua.Plugin.ArmyHub;

public partial class ArmyHubWindow : Window
{
    private readonly IScriptInterface _bot;
    private readonly IArmyCoordinatorService _coordinator;
    private readonly ObservableCollection<CompRoleRow> _compRoleRows = [];

    private List<ArmyCompPreset> _presets = [];
    private List<ArmyProgressionItem> _progressionItems = [];
    private List<ArmyMemberTelemetry> _latestMembers = [];
    private readonly Dictionary<string, List<ArmyChapterEntry>> _chapterCache = new(StringComparer.OrdinalIgnoreCase);
    private bool _chapterCacheIncludeMember;
    private readonly HashSet<string> _expandedMatrixIds = new(StringComparer.OrdinalIgnoreCase);
    private string _selectedCategory = "Event Bulanan";
    private Timer? _pollTimer;
    private bool _suppressUiEvents;

    public ArmyHubWindow() : this(null!, null!)
    {
    }

    public ArmyHubWindow(IScriptInterface bot, IArmyCoordinatorService coordinator)
    {
        InitializeComponent();
        _bot = bot;
        _coordinator = coordinator;
        Skua.Shared.Avalonia.Services.WindowPlacementHelper.CenterOnActiveScreen(this);

        CompRolesControl.ItemsSource = _compRoleRows;
        Loaded += OnLoaded;
        Closed += OnClosed;
    }

    private void OnLoaded(object? sender, RoutedEventArgs e)
    {
        _presets = ArmyCompCatalog.LoadAllPresets();
        _progressionItems = ArmyProgressionCatalog.BuildAll();

        SyncTrackedMetadataToConfig();
        LoadConfigIntoUi();
        PopulatePresetsCombo();

        RefreshTelemetryNow();
        _pollTimer = new Timer(_ => Dispatcher.UIThread.Post(RefreshTelemetryNow), null, 1500, 1500);
    }

    private void SyncTrackedMetadataToConfig()
    {
        if (_coordinator == null)
            return;

        ArmySharedConfig cfg = _coordinator.LoadConfig();
        bool changed = false;

        foreach (ArmyProgressionItem item in _progressionItems)
        {
            if (item.CheckSlot > 0 && !cfg.ExtraTrackedSlots.Contains(item.CheckSlot))
            {
                cfg.ExtraTrackedSlots.Add(item.CheckSlot);
                changed = true;
            }
            if (!string.IsNullOrWhiteSpace(item.CheckItemName) && !cfg.ExtraTrackedItems.Contains(item.CheckItemName, StringComparer.OrdinalIgnoreCase))
            {
                cfg.ExtraTrackedItems.Add(item.CheckItemName);
                changed = true;
            }
        }

        if (changed)
            _coordinator.SaveConfig(cfg);
    }

    private void LoadConfigIntoUi()
    {
        if (_coordinator == null)
            return;

        _suppressUiEvents = true;
        try
        {
            ArmySharedConfig cfg = _coordinator.LoadConfig();
            GuardMapBox.Text = cfg.GuardMap;
            GuardRoomBox.Text = cfg.GuardRoom > 0 ? cfg.GuardRoom.ToString() : string.Empty;
            GuardCellBox.Text = string.IsNullOrWhiteSpace(cfg.GuardCell) ? "Enter" : cfg.GuardCell;
            RoomGuardCheck.IsChecked = cfg.RoomGuardEnabled;
            AutoSyncServerCheck.IsChecked = cfg.AutoSyncServerWithLeader;
            CarryFocusOneCheck.IsChecked = cfg.CarryFocusOneTargetAtATime;

            WipeResetCheck.IsChecked = cfg.CoordinatedWipeResetEnabled;
            WipeThresholdBox.Text = Math.Max(1, cfg.WipeDeathThreshold).ToString();
            AutoRecoverStallCheck.IsChecked = cfg.AutoRecoverStall;
            StallThresholdBox.Text = Math.Max(30, cfg.StallThresholdSeconds).ToString();

            GoalItemBox.Text = cfg.GoalItemName;
            GoalTargetBox.Text = Math.Max(1, cfg.GoalTargetQty).ToString();
            StaySupportCheck.IsChecked = cfg.StaySupportUntilAllDone;
            GoalNextScriptBox.Text = cfg.GoalNextScriptPath;

            if (StrictMetaClassCheck != null)
                StrictMetaClassCheck.IsChecked = cfg.StrictUltraMetaClasses;
            if (PinnedUltraBox != null)
                PinnedUltraBox.Text = cfg.PinnedUltraUsernames?.Count > 0 ? string.Join(", ", cfg.PinnedUltraUsernames) : "revus, charisna";
            if (CarryFifthWaveCheck != null)
                CarryFifthWaveCheck.IsChecked = cfg.UltraCarryFifthWaveEnabled;
        }
        finally
        {
            _suppressUiEvents = false;
        }
    }

    private void PopulatePresetsCombo()
    {
        CompPresetCombo.ItemsSource = _presets.Select(p => p.Name).ToList();
        if (_presets.Count > 0)
            CompPresetCombo.SelectedIndex = 0;
    }

    private void RefreshTelemetryNow()
    {
        if (_coordinator == null)
            return;

        _latestMembers = _coordinator.ReadLiveMembers();
        ArmySharedConfig cfg = _coordinator.LoadConfig();

        UpdateLeaderCombo(cfg);
        string leaderServer = !string.IsNullOrWhiteSpace(ResolveLeader()?.ServerName)
            ? ResolveLeader()!.ServerName
            : cfg.LeaderServerName;

        UpdateHeaderSummary(cfg, leaderServer);
        UpdateLiveProgressBanner(cfg, leaderServer);
        LiveMembersControl.ItemsSource = _latestMembers.Select(m => new LiveMemberRow(m, cfg.LeaderUsername, leaderServer)).ToList();
        GoalMembersControl.ItemsSource = _latestMembers.Select(m => new GoalMemberRow(m, cfg)).ToList();
        UpdateActivityLogDisplay();
        EvaluatePreFlightRows();
        RefreshProgressionMatrix();
    }

    private void UpdateActivityLogDisplay()
    {
        if (_coordinator == null || ActivityLogText == null)
            return;

        List<string> logs = _coordinator.ReadActivityLog();
        ActivityLogText.Text = logs.Count > 0
            ? string.Join(Environment.NewLine, logs.TakeLast(5))
            : "Belum ada aktivitas army tercatat.";
    }

    private void UpdateLiveProgressBanner(ArmySharedConfig cfg, string leaderServer)
    {
        if (LiveStatePill == null || LiveStateBadgeText == null || LiveBannerText == null || LiveUpdatedText == null || LiveProgressBar == null)
            return;

        List<ArmyMemberTelemetry> busyMembers = _latestMembers.Where(m => m.IsBusy).ToList();
        List<ArmyMemberTelemetry> syncingMembers = _latestMembers.Where(m => m.Status is "Syncing" or "Relogging").ToList();
        List<ArmyMemberTelemetry> issueMembers = _latestMembers.Where(m => m.Status is "Stuck" or "Dead" or "Offline").ToList();
        int serverMismatches = string.IsNullOrWhiteSpace(leaderServer)
            ? 0
            : _latestMembers.Count(m => m.Playing && !string.IsNullOrWhiteSpace(m.ServerName)
                && !string.Equals(m.ServerName, leaderServer, StringComparison.OrdinalIgnoreCase));

        bool isWorking = busyMembers.Count > 0 || cfg.ReadyCheckActive;
        LiveProgressBar.IsVisible = isWorking;

        if (syncingMembers.Count > 0)
        {
            LiveStatePill.Background = new SolidColorBrush(Color.Parse("#0284C7"));
            LiveStateBadgeText.Text = "SYNCING";
        }
        else if (busyMembers.Count > 0)
        {
            LiveStatePill.Background = new SolidColorBrush(Color.Parse("#15803D"));
            LiveStateBadgeText.Text = "BERJALAN";
        }
        else if (issueMembers.Count > 0)
        {
            LiveStatePill.Background = new SolidColorBrush(Color.Parse("#B91C1C"));
            LiveStateBadgeText.Text = "ISSUE";
        }
        else
        {
            LiveStatePill.Background = new SolidColorBrush(Color.Parse("#475569"));
            LiveStateBadgeText.Text = "SIAP / IDLE";
        }

        string mismatchNote = serverMismatches > 0 ? $" • ⚠ {serverMismatches} akun beda server" : string.Empty;

        if (_latestMembers.Count == 0)
        {
            LiveBannerText.Text = "Belum ada tab client terdeteksi.";
        }
        else if (busyMembers.Count > 0)
        {
            string topActivities = string.Join(" • ", busyMembers.Take(2).Select(m => $"{m.Username}: {m.CurrentActivity}"));
            LiveBannerText.Text = $"{busyMembers.Count}/{_latestMembers.Count} aktif • {topActivities}{mismatchNote}";
        }
        else if (issueMembers.Count > 0)
        {
            LiveBannerText.Text = $"{issueMembers.Count} akun bermasalah ({string.Join(", ", issueMembers.Take(2).Select(m => $"{m.Username}:{m.Status}"))}){mismatchNote}";
        }
        else
        {
            LiveBannerText.Text = $"Semua akun sedang diam (Idle) — tidak ada script/sync berjalan.{mismatchNote}";
        }

        LiveUpdatedText.Text = $"Update {DateTime.Now:HH:mm:ss}";
    }

    private void UpdateLeaderCombo(ArmySharedConfig cfg)
    {
        _suppressUiEvents = true;
        try
        {
            List<string> names = _latestMembers
                .Select(m => m.Username)
                .Where(u => !string.IsNullOrWhiteSpace(u))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            LeaderCombo.ItemsSource = names;
            int idx = names.FindIndex(n => string.Equals(n, cfg.LeaderUsername, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0)
                LeaderCombo.SelectedIndex = idx;
            else if (names.Count > 0)
                LeaderCombo.SelectedIndex = 0;
        }
        finally
        {
            _suppressUiEvents = false;
        }
    }

    private void UpdateHeaderSummary(ArmySharedConfig cfg, string leaderServer)
    {
        int total = _latestMembers.Count;
        int playing = _latestMembers.Count(m => m.Playing);
        int busy = _latestMembers.Count(m => m.IsBusy);
        int issues = _latestMembers.Count(m => m.Status is "Stuck" or "Dead" or "Offline");
        string guard = cfg.RoomGuardEnabled && !string.IsNullOrWhiteSpace(cfg.GuardMap)
            ? $" • Guard: /{cfg.GuardMap}-{cfg.GuardRoom}"
            : string.Empty;
        string srv = !string.IsNullOrWhiteSpace(leaderServer)
            ? $" • Server: {leaderServer}"
            : string.Empty;
        string ready = cfg.ReadyCheckActive
            ? $" • Ready: {_latestMembers.Count(m => m.IsReady)}/{playing}"
            : string.Empty;
        string carry = cfg.CarrySupportEnabled
            ? $" • Carry: {(string.IsNullOrWhiteSpace(cfg.CarryTaskName) ? "ON" : cfg.CarryTaskName)}"
            : string.Empty;
        string staged = cfg.StagedQueueActive && cfg.StagedChapters.Count > 0
            ? $" • Bertahap {cfg.StagedQueueIndex + 1}/{cfg.StagedChapters.Count}"
            : string.Empty;

        HeaderSummaryText.Text = $"{total} tab terdeteksi • {playing} in-game • {busy} berjalan • {issues} bermasalah{srv}{guard}{ready}{carry}{staged}";
    }

    private ArmyMemberTelemetry? ResolveLeader()
    {
        if (_latestMembers.Count == 0)
            return null;

        string? selectedLeader = LeaderCombo.SelectedItem as string;
        return _latestMembers.FirstOrDefault(m => !string.IsNullOrWhiteSpace(selectedLeader)
            && string.Equals(m.Username, selectedLeader, StringComparison.OrdinalIgnoreCase))
            ?? _latestMembers.FirstOrDefault(m => m.Playing)
            ?? _latestMembers[0];
    }

    private void LeaderCombo_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_suppressUiEvents || _coordinator == null || LeaderCombo.SelectedItem is not string chosen)
            return;

        ArmySharedConfig cfg = _coordinator.LoadConfig();
        cfg.LeaderUsername = chosen;
        ArmyMemberTelemetry? chosenMember = _latestMembers.FirstOrDefault(m => string.Equals(m.Username, chosen, StringComparison.OrdinalIgnoreCase));
        if (chosenMember != null && !string.IsNullOrWhiteSpace(chosenMember.ServerName))
            cfg.LeaderServerName = chosenMember.ServerName;
        _coordinator.SaveConfig(cfg);
        _coordinator.AppendActivityLog($"Leader diatur ke {chosen} (Server: {(string.IsNullOrWhiteSpace(cfg.LeaderServerName) ? "-" : cfg.LeaderServerName)}).");
        SetStatus($"Leader diatur ke {chosen}.");
    }

    private void SyncServer_Click(object? sender, RoutedEventArgs e)
    {
        if (_coordinator == null)
            return;

        ArmyMemberTelemetry? leader = ResolveLeader();
        if (leader == null || !leader.Playing || string.IsNullOrWhiteSpace(leader.ServerName))
        {
            SetStatus("Leader belum login di server manapun.");
            return;
        }

        ArmySharedConfig cfg = _coordinator.LoadConfig();
        cfg.LeaderUsername = leader.Username;
        cfg.LeaderServerName = leader.ServerName;
        _coordinator.SaveConfig(cfg);

        List<ArmyMemberTelemetry> toMove = _latestMembers
            .Where(m => m.Playing && m.Pid != leader.Pid
                && !string.Equals(m.ServerName, leader.ServerName, StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (toMove.Count == 0)
        {
            _coordinator.AppendActivityLog($"Sync Server: seluruh akun sudah berada di {leader.ServerName}.");
            SetStatus($"Semua akun sudah berada di server {leader.ServerName}.");
            return;
        }

        foreach (ArmyMemberTelemetry m in toMove)
        {
            _coordinator.SendTargetedCommand(m.Pid, "SyncServer", new Dictionary<string, string>
            {
                ["server"] = leader.ServerName
            });
        }

        _coordinator.AppendActivityLog($"Sync Server: memindahkan {toMove.Count} akun ke server {leader.ServerName}...");
        SetStatus($"Memindahkan {toMove.Count} akun ke server {leader.ServerName}...");
    }

    private void AutoSyncServerCheck_Changed(object? sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents || _coordinator == null)
            return;

        ArmySharedConfig cfg = _coordinator.LoadConfig();
        cfg.AutoSyncServerWithLeader = AutoSyncServerCheck.IsChecked == true;
        ArmyMemberTelemetry? leader = ResolveLeader();
        if (leader != null && !string.IsNullOrWhiteSpace(leader.ServerName))
        {
            cfg.LeaderUsername = leader.Username;
            cfg.LeaderServerName = leader.ServerName;
        }
        _coordinator.SaveConfig(cfg);
        _coordinator.AppendActivityLog(cfg.AutoSyncServerWithLeader
            ? $"Auto Pindah Server Leader diaktifkan (Target: {(string.IsNullOrWhiteSpace(cfg.LeaderServerName) ? "Server Leader" : cfg.LeaderServerName)})."
            : "Auto Pindah Server Leader dimatikan.");
        SetStatus(cfg.AutoSyncServerWithLeader
            ? "Auto Pindah Server Leader diaktifkan."
            : "Auto Pindah Server Leader dimatikan.");
    }

    private void GenSyncRoom_Click(object? sender, RoutedEventArgs e)
    {
        if (_coordinator == null)
            return;

        ArmyMemberTelemetry? leader = ResolveLeader();
        string map = (GuardMapBox.Text ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(map))
            map = !string.IsNullOrWhiteSpace(leader?.MapName) ? leader!.MapName : "battleon";

        if (!int.TryParse((GuardRoomBox.Text ?? string.Empty).Trim(), out int room) || room <= 0)
            room = _coordinator.GeneratePrivateRoomNumber();

        string cell = string.IsNullOrWhiteSpace(GuardCellBox.Text) ? "Enter" : GuardCellBox.Text.Trim();

        _suppressUiEvents = true;
        GuardMapBox.Text = map;
        GuardRoomBox.Text = room.ToString();
        RoomGuardCheck.IsChecked = true;
        _suppressUiEvents = false;

        ArmySharedConfig cfg = _coordinator.LoadConfig();
        cfg.LeaderUsername = leader?.Username ?? cfg.LeaderUsername;
        cfg.RoomGuardEnabled = true;
        cfg.GuardMap = map;
        cfg.GuardRoom = room;
        cfg.GuardCell = cell;
        cfg.GuardPad = "Spawn";
        _coordinator.SaveConfig(cfg);

        _coordinator.SendBroadcastCommand("JoinRoom", new Dictionary<string, string>
        {
            ["map"] = map,
            ["room"] = room.ToString(),
            ["cell"] = cell,
            ["pad"] = "Spawn"
        });
        SetStatus($"Semua tab ditarik ke /{map}-{room} [{cell}] dengan Room Guard aktif.");
    }

    private void RoomGuardCheck_Changed(object? sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents || _coordinator == null)
            return;

        ArmySharedConfig cfg = _coordinator.LoadConfig();
        cfg.RoomGuardEnabled = RoomGuardCheck.IsChecked == true;
        cfg.GuardMap = (GuardMapBox.Text ?? string.Empty).Trim();
        int.TryParse((GuardRoomBox.Text ?? string.Empty).Trim(), out int r);
        cfg.GuardRoom = r;
        cfg.GuardCell = string.IsNullOrWhiteSpace(GuardCellBox.Text) ? "Enter" : GuardCellBox.Text.Trim();
        _coordinator.SaveConfig(cfg);
        SetStatus(cfg.RoomGuardEnabled ? "Anti-Desync Room Guard diaktifkan." : "Room Guard dimatikan.");
    }

    private void StartReadyCheck_Click(object? sender, RoutedEventArgs e)
    {
        if (_coordinator == null)
            return;

        ArmyMemberTelemetry? leader = ResolveLeader();
        string map = !string.IsNullOrWhiteSpace(GuardMapBox.Text) ? GuardMapBox.Text.Trim() : (leader?.MapName ?? "battleon");
        if (!int.TryParse(GuardRoomBox.Text?.Trim(), out int room) || room <= 0)
            room = leader?.RoomNumber > 0 ? leader.RoomNumber : _coordinator.GeneratePrivateRoomNumber();

        string cell = string.IsNullOrWhiteSpace(GuardCellBox.Text) ? (leader?.Cell ?? "Enter") : GuardCellBox.Text.Trim();

        ArmySharedConfig cfg = _coordinator.LoadConfig();
        cfg.ReadyCheckActive = true;
        cfg.ReadyDispatched = false;
        cfg.ReadyMap = map;
        cfg.ReadyRoom = room;
        cfg.ReadyCell = cell;
        cfg.ReadyPad = "Spawn";
        cfg.AutoStartWhenAllReady = AutoStartOnReadyCheck.IsChecked == true;
        if (GetSelectedPreset() is { } preset && !string.IsNullOrWhiteSpace(preset.ScriptPath))
            cfg.ReadyAutoStartScriptPath = Path.Combine(ClientFileSources.SkuaScriptsDIR, preset.ScriptPath);
        _coordinator.SaveConfig(cfg);
        SetStatus($"Ready-Check dimulai di /{map}-{room} [{cell}].");
    }

    private void ClearReadyCheck_Click(object? sender, RoutedEventArgs e)
    {
        if (_coordinator == null)
            return;

        ArmySharedConfig cfg = _coordinator.LoadConfig();
        cfg.ReadyCheckActive = false;
        cfg.ReadyDispatched = false;
        _coordinator.SaveConfig(cfg);
        SetStatus("Ready-Check dihentikan.");
    }

    private void WatchdogSettings_Changed(object? sender, RoutedEventArgs e) => SaveWatchdogSettings();

    private void WatchdogText_Changed(object? sender, TextChangedEventArgs e) => SaveWatchdogSettings();

    private void SaveWatchdogSettings()
    {
        if (_suppressUiEvents || _coordinator == null)
            return;

        ArmySharedConfig cfg = _coordinator.LoadConfig();
        cfg.CoordinatedWipeResetEnabled = WipeResetCheck.IsChecked == true;
        cfg.AutoRecoverStall = AutoRecoverStallCheck.IsChecked == true;
        if (int.TryParse(WipeThresholdBox.Text?.Trim(), out int w) && w > 0)
            cfg.WipeDeathThreshold = w;
        if (int.TryParse(StallThresholdBox.Text?.Trim(), out int s) && s >= 30)
            cfg.StallThresholdSeconds = s;
        _coordinator.SaveConfig(cfg);
    }

    private void CoordinatedResetNow_Click(object? sender, RoutedEventArgs e)
    {
        ArmyMemberTelemetry? leader = ResolveLeader();
        string map = !string.IsNullOrWhiteSpace(GuardMapBox.Text) ? GuardMapBox.Text.Trim() : (leader?.MapName ?? string.Empty);
        int.TryParse(GuardRoomBox.Text?.Trim(), out int room);
        if (room <= 0 && leader != null)
            room = leader.RoomNumber;

        _coordinator.SendBroadcastCommand("CoordinatedReset", new Dictionary<string, string>
        {
            ["safeMap"] = "battleon",
            ["resumeMap"] = map,
            ["resumeRoom"] = room.ToString(),
            ["resumeCell"] = string.IsNullOrWhiteSpace(GuardCellBox.Text) ? "Enter" : GuardCellBox.Text.Trim(),
            ["resumePad"] = "Spawn"
        });
        SetStatus("Coordinated Wipe Reset dikirim ke seluruh tab.");
    }

    private void PartyAll_Click(object? sender, RoutedEventArgs e)
    {
        ArmyMemberTelemetry? leader = ResolveLeader();
        if (leader == null)
            return;

        string targets = string.Join(",", _latestMembers
            .Where(m => m.Playing && m.Pid != leader.Pid)
            .Select(m => m.Username));

        if (string.IsNullOrWhiteSpace(targets))
        {
            SetStatus("Butuh minimal 2 akun in-game untuk Party All.");
            return;
        }

        _coordinator.SendTargetedCommand(leader.Pid, "PartyInvite", new Dictionary<string, string> { ["targets"] = targets });
        SetStatus($"Party invite dikirim dari {leader.Username} ke {targets}.");
    }

    private void DisableRoomGuardIfDifferentMap(string targetMap, int targetRoom, string reason)
    {
        if (_coordinator == null || string.IsNullOrWhiteSpace(targetMap))
            return;

        ArmySharedConfig cfg = _coordinator.LoadConfig();
        if (!cfg.RoomGuardEnabled)
            return;

        bool diffMap = !string.Equals(cfg.GuardMap, targetMap, StringComparison.OrdinalIgnoreCase);
        bool diffRoom = targetRoom > 0 && cfg.GuardRoom > 0 && cfg.GuardRoom != targetRoom;
        if (!diffMap && !diffRoom)
            return;

        cfg.RoomGuardEnabled = false;
        _coordinator.SaveConfig(cfg);
        SyncRoomGuardCheckboxUi(false);
        _coordinator.AppendActivityLog($"Room Guard dimatikan otomatis karena {reason} ke /{targetMap}{(targetRoom > 0 ? $"-{targetRoom}" : "")}.");
    }

    private void GotoLeader_Click(object? sender, RoutedEventArgs e)
    {
        ArmyMemberTelemetry? leader = ResolveLeader();
        if (leader == null || !leader.Playing)
            return;

        if (string.IsNullOrWhiteSpace(leader.MapName))
        {
            SetStatus($"Map leader {leader.Username} belum terbaca.");
            return;
        }

        DisableRoomGuardIfDifferentMap(leader.MapName, leader.RoomNumber, $"Goto Leader {leader.Username}");

        int sent = 0;
        foreach (ArmyMemberTelemetry m in _latestMembers.Where(x => x.Playing && x.Pid != leader.Pid))
        {
            sent++;
            _coordinator.SendTargetedCommand(m.Pid, "JoinRoom", new Dictionary<string, string>
            {
                ["map"] = leader.MapName,
                ["room"] = leader.RoomNumber.ToString(),
                ["cell"] = string.IsNullOrWhiteSpace(leader.Cell) ? "Enter" : leader.Cell,
                ["pad"] = string.IsNullOrWhiteSpace(leader.Pad) ? "Spawn" : leader.Pad,
                ["username"] = leader.Username
            });
        }

        _coordinator.AppendActivityLog($"Goto Leader: {sent} akun menuju {leader.Username} (/{leader.FullMapName} [{leader.Cell}]).");
        SetStatus(sent > 0
            ? $"Semua akun ({sent}) menuju {leader.Username} (/{leader.FullMapName} [{leader.Cell}])."
            : "Tidak ada akun lain yang sedang in-game.");
    }

    private string BuildDiagnosticLogReport()
    {
        ArmySharedConfig cfg = _coordinator.LoadConfig();
        List<ArmyMemberTelemetry> members = _coordinator.ReadLiveMembers();
        List<string> logs = _coordinator.ReadActivityLog();

        StringBuilder sb = new();
        sb.AppendLine($"=== KannaKiwek Army Diagnostic Log ({DateTime.Now:yyyy-MM-dd HH:mm:ss}) ===");
        sb.AppendLine($"Leader={cfg.LeaderUsername} | Server={cfg.LeaderServerName} | AutoSyncServer={cfg.AutoSyncServerWithLeader}");
        sb.AppendLine($"RoomGuard={cfg.RoomGuardEnabled} (/{cfg.GuardMap}-{cfg.GuardRoom} [{cfg.GuardCell}/{cfg.GuardPad}])");
        sb.AppendLine($"Carry={cfg.CarrySupportEnabled} | FocusOne={cfg.CarryFocusOneTargetAtATime} | ActiveFocus={cfg.CarryActiveFocusUsername} | Targets=[{string.Join(", ", cfg.CarryTargetUsernames)}]");
        sb.AppendLine();
        sb.AppendLine("--- Live Squad Snapshot ---");
        if (members.Count == 0)
        {
            sb.AppendLine("(Tidak ada akun aktif)");
        }
        else
        {
            foreach (ArmyMemberTelemetry m in members)
            {
                string script = string.IsNullOrWhiteSpace(m.LoadedScriptName) ? "None" : m.LoadedScriptName;
                sb.AppendLine($"{m.Username} (PID {m.Pid}) | {m.Status} | Server={m.ServerName} | Map=/{m.FullMapName} [{m.Cell}/{m.Pad}] | Class={m.ClassName} | Script={script} | Activity={m.CurrentActivity}");
            }
        }
        sb.AppendLine();
        sb.AppendLine("--- Activity Log (Latest) ---");
        if (logs.Count == 0)
        {
            sb.AppendLine("(Kosong)");
        }
        else
        {
            foreach (string line in logs)
                sb.AppendLine(line);
        }
        return sb.ToString();
    }

    private async void CopyActivityLog_Click(object? sender, RoutedEventArgs e)
    {
        if (_coordinator == null)
            return;

        try
        {
            string report = BuildDiagnosticLogReport();
            IClipboard? clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
            if (clipboard != null)
            {
                await clipboard.SetTextAsync(report);
                SetStatus("Log aktivitas & status squad berhasil disalin ke clipboard!");
            }
            else
            {
                SetStatus("Clipboard tidak tersedia; gunakan tombol 'Simpan Log'.");
            }
        }
        catch (Exception ex)
        {
            SetStatus($"Gagal menyalin log: {ex.Message}");
        }
    }

    private async void SaveActivityLog_Click(object? sender, RoutedEventArgs e)
    {
        if (_coordinator == null)
            return;

        try
        {
            string report = BuildDiagnosticLogReport();
            string logDir = Path.Combine(ClientFileSources.SkuaDIR, "army_live", "logs");
            Directory.CreateDirectory(logDir);
            string filePath = Path.Combine(logDir, $"army_log_{DateTime.Now:yyyyMMdd_HHmmss}.txt");
            File.WriteAllText(filePath, report);

            IClipboard? clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
            if (clipboard != null)
            {
                try { await clipboard.SetTextAsync(filePath); } catch { }
            }

            SetStatus($"Log tersimpan di: {filePath}");
        }
        catch (Exception ex)
        {
            SetStatus($"Gagal menyimpan log: {ex.Message}");
        }
    }

    private void PauseResumeAll_Click(object? sender, RoutedEventArgs e)
    {
        bool anyRunning = _latestMembers.Any(m => m.ScriptRunning && !m.ScriptPaused);
        _coordinator.SendBroadcastCommand(anyRunning ? "PauseScript" : "ResumeScript");
        SetStatus(anyRunning ? "Seluruh script di-pause." : "Seluruh script di-resume.");
    }

    private void StartCarryManual_Click(object? sender, RoutedEventArgs e)
    {
        if (_coordinator == null)
            return;

        List<ArmyMemberTelemetry> runners = _latestMembers.Where(m => m.Playing && m.ScriptRunning).ToList();
        if (runners.Count == 0)
        {
            SetStatus("Belum ada akun yang sedang menjalankan script untuk dibantu.");
            return;
        }

        List<ArmyMemberTelemetry> helpers = _latestMembers.Where(m => m.Playing && !m.ScriptRunning).ToList();
        if (helpers.Count == 0)
        {
            SetStatus("Semua akun sedang menjalankan script (tidak ada akun Idle untuk Carry).");
            return;
        }

        ArmySharedConfig cfg = _coordinator.LoadConfig();
        cfg.CarrySupportEnabled = true;
        cfg.CarryFocusOneTargetAtATime = CarryFocusOneCheck?.IsChecked != false;
        cfg.CarryTaskName = string.IsNullOrWhiteSpace(runners[0].LoadedScriptName) ? "Party Carry" : runners[0].LoadedScriptName;
        cfg.CarryTargetUsernames = runners.Select(r => r.Username).ToList();
        cfg.CarryActiveFocusUsername = cfg.CarryTargetUsernames.FirstOrDefault() ?? string.Empty;
        cfg.CarryGoalItemName = string.Empty;
        cfg.CarryGoalSlot = 0;
        cfg.CarryGoalSlotValue = 0;
        if (cfg.RoomGuardEnabled)
        {
            cfg.RoomGuardEnabled = false;
            SyncRoomGuardCheckboxUi(false);
            _coordinator.AppendActivityLog("Room Guard dimatikan otomatis agar tim Carry bisa mengikuti pindah map.");
        }
        _coordinator.SaveConfig(cfg);

        _coordinator.AppendActivityLog($"Carry Support aktif ({(cfg.CarryFocusOneTargetAtATime ? "Fokus 1 Target" : "Split")}): {helpers.Count} akun membantu {string.Join(", ", cfg.CarryTargetUsernames)}.");
        SetStatus($"Carry Support aktif: {helpers.Count} akun membantu {cfg.CarryActiveFocusUsername}.");
    }

    private void CarryFocusOneCheck_Changed(object? sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents || _coordinator == null)
            return;

        ArmySharedConfig cfg = _coordinator.LoadConfig();
        cfg.CarryFocusOneTargetAtATime = CarryFocusOneCheck.IsChecked == true;
        _coordinator.SaveConfig(cfg);
        SetStatus(cfg.CarryFocusOneTargetAtATime
            ? "Mode Carry: Fokus bantu 1 akun dulu sampai selesai."
            : "Mode Carry: Bagi tim ke masing-masing akun.");
    }

    private void StopCarry_Click(object? sender, RoutedEventArgs e)
    {
        if (_coordinator == null)
            return;

        ArmySharedConfig cfg = _coordinator.LoadConfig();
        cfg.StagedQueueActive = false;
        cfg.StagedQueueDispatchedIndex = -1;
        cfg.StagedQueueIndex = 0;
        cfg.StagedQueueName = string.Empty;
        cfg.StagedChapters.Clear();
        cfg.StagedParticipantUsernames.Clear();
        cfg.StagedExpectedUsernames.Clear();
        cfg.UltraClassQueueActive = false;
        cfg.UltraClassQueueDispatchedIndex = -1;
        cfg.CarrySupportEnabled = false;
        cfg.CarryTargetUsernames.Clear();
        cfg.CarryActiveFocusUsername = string.Empty;
        cfg.CarryTaskName = string.Empty;
        cfg.CarryGoalItemName = string.Empty;
        cfg.CarryGoalSlot = 0;
        cfg.CarryGoalSlotValue = 0;
        cfg.CarryNextScriptPath = string.Empty;
        cfg.CarryNextTargetUsernames.Clear();
        _coordinator.SaveConfig(cfg);
        _coordinator.AppendActivityLog("Carry Support & antrean bertahap dimatikan.");
        SetStatus("Carry Support & antrean bertahap dimatikan.");
    }

    private void SyncRoomGuardCheckboxUi(bool isEnabled)
    {
        _suppressUiEvents = true;
        try { RoomGuardCheck.IsChecked = isEnabled; }
        finally { _suppressUiEvents = false; }
    }

    private void StopAll_Click(object? sender, RoutedEventArgs e)
    {
        if (_coordinator != null)
        {
            ArmySharedConfig cfg = _coordinator.LoadConfig();
            if (cfg.CarrySupportEnabled
                || cfg.CarryTargetUsernames.Count > 0
                || cfg.StagedQueueActive
                || cfg.UltraClassQueueActive
                || cfg.ActiveUltraSquadUsernames.Count > 0
                || cfg.ReadyCheckActive
                || cfg.SharedGoalEnabled)
            {
                cfg.StagedQueueActive = false;
                cfg.StagedQueueDispatchedIndex = -1;
                cfg.StagedQueueIndex = 0;
                cfg.StagedQueueName = string.Empty;
                cfg.StagedChapters.Clear();
                cfg.StagedParticipantUsernames.Clear();
                cfg.StagedExpectedUsernames.Clear();
                cfg.UltraClassQueueActive = false;
                cfg.UltraClassQueueDispatchedIndex = -1;
                cfg.UltraClassSteps.Clear();
                cfg.ActiveUltraSquadUsernames.Clear();
                cfg.ActiveUltraPresetId = string.Empty;
                cfg.CarrySupportEnabled = false;
                cfg.CarryTargetUsernames.Clear();
                cfg.CarryActiveFocusUsername = string.Empty;
                cfg.CarryTaskName = string.Empty;
                cfg.CarryGoalItemName = string.Empty;
                cfg.CarryGoalSlot = 0;
                cfg.CarryGoalSlotValue = 0;
                cfg.CarryNextScriptPath = string.Empty;
                cfg.CarryNextTargetUsernames.Clear();
                cfg.ReadyCheckActive = false;
                cfg.ReadyDispatched = false;
                cfg.SharedGoalEnabled = false;
                cfg.GoalAllCompletedDispatched = false;
                _coordinator.SaveConfig(cfg);
            }
        }
        _coordinator?.SendBroadcastCommand("StopScript");
        SetStatus("Perintah Stop All dikirim.");
    }

    private void MemberGoto_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: int pid })
            return;

        ArmyMemberTelemetry? target = _latestMembers.FirstOrDefault(m => m.Pid == pid);
        if (target == null || !target.Playing || string.IsNullOrWhiteSpace(target.MapName))
            return;

        DisableRoomGuardIfDifferentMap(target.MapName, target.RoomNumber, $"Goto {target.Username}");

        int sent = 0;
        foreach (ArmyMemberTelemetry m in _latestMembers.Where(x => x.Playing && x.Pid != target.Pid))
        {
            sent++;
            _coordinator.SendTargetedCommand(m.Pid, "JoinRoom", new Dictionary<string, string>
            {
                ["map"] = target.MapName,
                ["room"] = target.RoomNumber.ToString(),
                ["cell"] = string.IsNullOrWhiteSpace(target.Cell) ? "Enter" : target.Cell,
                ["pad"] = string.IsNullOrWhiteSpace(target.Pad) ? "Spawn" : target.Pad,
                ["username"] = target.Username
            });
        }

        _coordinator.AppendActivityLog($"Goto {target.Username}: {sent} akun menuju /{target.FullMapName} [{target.Cell}].");
        SetStatus(sent > 0
            ? $"{sent} akun bergerak ke {target.Username} (/{target.FullMapName})."
            : "Tidak ada akun lain yang sedang in-game.");
    }

    private void MemberStop_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: int pid })
            _coordinator.SendTargetedCommand(pid, "StopScript");
    }

    private void MemberRelog_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: int pid })
            _coordinator.SendTargetedCommand(pid, "Relog");
    }

    // ─── Tab 2: Comp & Pre-Flight ──────────────────────────────────────
    private ArmyCompPreset? GetSelectedPreset()
    {
        int idx = CompPresetCombo.SelectedIndex;
        return idx >= 0 && idx < _presets.Count ? _presets[idx] : null;
    }

    private void CompPresetCombo_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        ArmyCompPreset? preset = GetSelectedPreset();
        if (preset == null)
            return;

        UltraTacticMeta? tactic = UltraF2pTactician.GetTacticMeta(preset.Id);
        string mechNote = tactic != null ? $" • Mekanik: {tactic.MechanicsSummary}" : string.Empty;
        CompNotesText.Text = $"{preset.Category} • Map /{preset.MapName} • {preset.Notes}{mechNote}";
        _compRoleRows.Clear();
        foreach (ArmyRoleAssignment r in preset.Roles)
            _compRoleRows.Add(new CompRoleRow(r));
        EvaluatePreFlightRows();
    }

    private ArmyMemberTelemetry? ResolveMemberForCompRow(CompRoleRow row, int index, List<ArmyMemberTelemetry> playing)
    {
        return !string.IsNullOrWhiteSpace(row.AccountUsername)
            ? playing.FirstOrDefault(m => string.Equals(m.Username, row.AccountUsername.Trim(), StringComparison.OrdinalIgnoreCase))
            : (index < playing.Count ? playing[index] : null);
    }

    private void AutoAssignF2p_Click(object? sender, RoutedEventArgs e)
    {
        ArmyCompPreset? preset = GetSelectedPreset();
        if (preset == null)
            return;

        List<ArmyMemberTelemetry> playing = _latestMembers.Where(m => m.Playing).ToList();
        if (playing.Count == 0)
        {
            SetStatus("Belum ada akun in-game untuk disusun otomatis.");
            return;
        }

        ArmyMemberTelemetry? prefLeader = ResolveLeader();
        bool strictMeta = StrictMetaClassCheck?.IsChecked != false;
        List<string> pinnedUsers = UltraF2pTactician.ParsePinnedUsernames(PinnedUltraBox?.Text);
        ArmySharedConfig prefCfg = _coordinator.LoadConfig();
        prefCfg.StrictUltraMetaClasses = strictMeta;
        prefCfg.PinnedUltraUsernames = pinnedUsers;
        prefCfg.UltraCarryFifthWaveEnabled = CarryFifthWaveCheck?.IsChecked == true;
        _coordinator.SaveConfig(prefCfg);

        var (assignments, ready, missing) = UltraF2pTactician.AutoAssignF2pSquad(preset, playing, prefLeader?.Username, strictMeta, pinnedUsers);
        _compRoleRows.Clear();
        foreach (ArmyRoleAssignment a in assignments)
            _compRoleRows.Add(new CompRoleRow(a));
        EvaluatePreFlightRows();

        string msg = missing > 0
            ? $"Auto Susun F2P: {ready} akun cocok hero, {missing} akun belum punya hero (klik 'Farm Hero Kurang (+Carry)')."
            : $"Auto Susun F2P: seluruh {ready} akun siap dengan komposisi F2P terbaik!";
        _coordinator.AppendActivityLog(msg);
        SetStatus(msg);
    }

    private void FarmSingleRoleHero_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: CompRoleRow row } || !row.CanFarmHero)
            return;

        int idx = _compRoleRows.IndexOf(row);
        List<ArmyMemberTelemetry> playing = _latestMembers.Where(m => m.Playing).ToList();
        ArmyMemberTelemetry? targetMember = idx >= 0 ? ResolveMemberForCompRow(row, idx, playing) : null;
        if (targetMember == null)
        {
            SetStatus("Akun target tidak sedang in-game.");
            return;
        }

        if (!UltraF2pTactician.TryGetClassFarmScript(row.ClassName, out string relPath))
        {
            SetStatus($"Script farm untuk class '{row.ClassName}' tidak ditemukan.");
            return;
        }

        string fullPath = Path.Combine(ClientFileSources.SkuaScriptsDIR, relPath);
        if (!File.Exists(fullPath))
        {
            SetStatus($"File script tidak ditemukan: {relPath}");
            return;
        }

        List<ArmyMemberTelemetry> helpers = playing.Where(m => m.Pid != targetMember.Pid).ToList();
        LaunchHeroFarmQueue([(targetMember, row.ClassName, fullPath)], helpers);
    }

    private void FarmAllMissingHeroes_Click(object? sender, RoutedEventArgs e)
    {
        List<ArmyMemberTelemetry> playing = _latestMembers.Where(m => m.Playing).ToList();
        if (playing.Count == 0)
        {
            SetStatus("Tidak ada akun in-game.");
            return;
        }

        List<(ArmyMemberTelemetry Member, string ClassName, string FullPath)> jobs = [];
        HashSet<int> queuedPids = [];

        for (int i = 0; i < _compRoleRows.Count; i++)
        {
            CompRoleRow row = _compRoleRows[i];
            ArmyMemberTelemetry? m = ResolveMemberForCompRow(row, i, playing);
            if (m == null || queuedPids.Contains(m.Pid) || string.IsNullOrWhiteSpace(row.ClassName))
                continue;

            if (!UltraF2pTactician.MemberOwnsClass(m, row.ClassName)
                && UltraF2pTactician.TryGetClassFarmScript(row.ClassName, out string relPath))
            {
                string fullPath = Path.Combine(ClientFileSources.SkuaScriptsDIR, relPath);
                if (File.Exists(fullPath))
                {
                    queuedPids.Add(m.Pid);
                    jobs.Add((m, row.ClassName, fullPath));
                }
            }
        }

        if (jobs.Count == 0)
        {
            SetStatus("Semua akun yang dipetakan sudah memiliki hero untuk preset ini!");
            return;
        }

        List<ArmyMemberTelemetry> helpers = playing.Where(m => !queuedPids.Contains(m.Pid)).ToList();
        LaunchHeroFarmQueue(jobs, helpers);
    }

    private void FarmAllMandatoryUltraClasses_Click(object? sender, RoutedEventArgs e)
    {
        List<ArmyMemberTelemetry> playing = _latestMembers.Where(m => m.Playing).ToList();
        if (playing.Count == 0)
        {
            SetStatus("Belum ada akun in-game.");
            return;
        }

        List<ArmyUltraClassStep> steps = UltraF2pTactician.BuildMandatoryUltraClassSteps();
        if (steps.Count == 0)
        {
            SetStatus("Script farming class wajib Ultra tidak ditemukan di folder Scripts.");
            return;
        }

        ArmyMemberTelemetry leader = ResolveLeader() ?? playing[0];
        if (playing.Count >= 2)
        {
            string inviteTargets = string.Join(",", playing.Where(m => m.Pid != leader.Pid).Select(m => m.Username));
            if (!string.IsNullOrWhiteSpace(inviteTargets))
                _coordinator.SendTargetedCommand(leader.Pid, "PartyInvite", new Dictionary<string, string> { ["targets"] = inviteTargets });
        }

        ArmySharedConfig cfg = _coordinator.LoadConfig();
        cfg.LeaderUsername = leader.Username;
        cfg.ActiveUltraSquadUsernames.Clear();
        cfg.ActiveUltraPresetId = string.Empty;
        cfg.RoomGuardEnabled = false;
        SyncRoomGuardCheckboxUi(false);
        cfg.StagedQueueActive = false;
        cfg.CarrySupportEnabled = true;
        cfg.CarryFocusOneTargetAtATime = CarryFocusOneCheck?.IsChecked != false;
        cfg.UltraClassQueueActive = true;
        cfg.UltraClassQueueIndex = 0;
        cfg.UltraClassQueueDispatchedIndex = -1;
        cfg.UltraClassSteps = steps;
        cfg.UltraClassParticipantUsernames = playing.Select(m => m.Username).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        cfg.UltraClassExpectedUsernames = playing.Select(m => m.Username).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        foreach (ArmyUltraClassStep st in steps)
        {
            if (!cfg.ExtraTrackedItems.Contains(st.ClassName, StringComparer.OrdinalIgnoreCase))
                cfg.ExtraTrackedItems.Add(st.ClassName);
        }
        _coordinator.SaveConfig(cfg);

        string msg = $"Wajib Semua Class Ultra aktif untuk {playing.Count} akun ({steps.Count} class bertahap + Auto Carry)!";
        _coordinator.AppendActivityLog($"[Wajib Class Ultra] {msg}");
        SetStatus(msg);
    }

    private void LaunchHeroFarmQueue(
        List<(ArmyMemberTelemetry Member, string ClassName, string FullPath)> jobs,
        List<ArmyMemberTelemetry> helpers,
        string nextScriptPath = "",
        List<string>? nextTargetUsernames = null,
        string nextUltraPresetId = "",
        List<ArmyRoleAssignment>? nextUltraRoles = null)
    {
        if (_coordinator == null || jobs.Count == 0)
            return;

        ArmySharedConfig cfg = _coordinator.LoadConfig();
        cfg.ActiveUltraSquadUsernames.Clear();
        cfg.ActiveUltraPresetId = string.Empty;
        if (cfg.RoomGuardEnabled)
        {
            cfg.RoomGuardEnabled = false;
            SyncRoomGuardCheckboxUi(false);
            _coordinator.AppendActivityLog("Room Guard dimatikan otomatis untuk farming hero multi-map.");
        }

        List<string> targetUsers = jobs.Select(j => j.Member.Username).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        List<string> distinctClasses = jobs.Select(j => j.ClassName).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        List<string> cleanNextTargets = nextTargetUsernames?
            .Where(u => !string.IsNullOrWhiteSpace(u))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList() ?? [];

        if (helpers.Count > 0 || targetUsers.Count > 1)
        {
            cfg.CarrySupportEnabled = true;
            cfg.CarryFocusOneTargetAtATime = CarryFocusOneCheck?.IsChecked != false;
            cfg.CarryTargetUsernames = targetUsers;
            cfg.CarryActiveFocusUsername = targetUsers[0];
            cfg.CarryGoalSlot = 0;
            cfg.CarryGoalSlotValue = 0;
            cfg.CarryNextScriptPath = nextScriptPath ?? string.Empty;
            cfg.CarryNextTargetUsernames = cleanNextTargets;
            cfg.CarryNextUltraPresetId = nextUltraPresetId ?? string.Empty;
            cfg.CarryNextUltraRoles = nextUltraRoles?.ToList() ?? [];
            cfg.CarryPerUserGoalItems = jobs
                .GroupBy(j => j.Member.Username, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First().ClassName, StringComparer.OrdinalIgnoreCase);
            foreach (string clsName in distinctClasses)
            {
                if (!cfg.ExtraTrackedItems.Contains(clsName, StringComparer.OrdinalIgnoreCase))
                    cfg.ExtraTrackedItems.Add(clsName);
            }
            if (distinctClasses.Count == 1)
            {
                cfg.CarryGoalItemName = distinctClasses[0];
                cfg.CarryTaskName = $"Farm {distinctClasses[0]}";
            }
            else
            {
                cfg.CarryGoalItemName = string.Empty;
                cfg.CarryTaskName = "Farm Hero Ultra";
            }
        }
        else
        {
            cfg.CarrySupportEnabled = false;
            cfg.CarryTargetUsernames.Clear();
            cfg.CarryActiveFocusUsername = string.Empty;
            cfg.CarryTaskName = string.Empty;
            cfg.CarryGoalItemName = string.Empty;
            cfg.CarryNextScriptPath = string.Empty;
            cfg.CarryNextTargetUsernames.Clear();
            cfg.CarryPerUserGoalItems.Clear();
            cfg.CarryNextUltraPresetId = string.Empty;
            cfg.CarryNextUltraRoles.Clear();
        }
        _coordinator.SaveConfig(cfg);

        foreach (var job in jobs)
            _coordinator.SendTargetedCommand(job.Member.Pid, "RunScript", new Dictionary<string, string> { ["path"] = job.FullPath });

        string queueNote = cfg.CarrySupportEnabled
            ? $"{helpers.Count} akun helper masuk Carry (fokus ke {cfg.CarryActiveFocusUsername} dulu, antrean {jobs.Count} akun)."
            : "Tanpa helper idle.";
        string chainNote = !string.IsNullOrWhiteSpace(nextScriptPath) ? $" Setelah selesai otomatis lanjut {Path.GetFileName(nextScriptPath)}." : string.Empty;
        string logMsg = $"Farm Hero dimulai untuk {string.Join(", ", jobs.Select(j => $"{j.Member.Username}={j.ClassName}"))}. {queueNote}{chainNote}";
        _coordinator.AppendActivityLog(logMsg);
        SetStatus(logMsg);
    }

    private void PreFlightCheck_Click(object? sender, RoutedEventArgs e)
    {
        EvaluatePreFlightRows();
        SetStatus("Pre-Flight Check diperbarui untuk semua role.");
    }

    private void EvaluatePreFlightRows()
    {
        if (_compRoleRows.Count == 0)
            return;

        List<ArmyMemberTelemetry> playing = _latestMembers.Where(m => m.Playing).ToList();
        for (int i = 0; i < _compRoleRows.Count; i++)
        {
            CompRoleRow row = _compRoleRows[i];
            ArmyMemberTelemetry? member = !string.IsNullOrWhiteSpace(row.AccountUsername)
                ? playing.FirstOrDefault(m => string.Equals(m.Username, row.AccountUsername.Trim(), StringComparison.OrdinalIgnoreCase))
                : (i < playing.Count ? playing[i] : null);

            row.EvaluateAgainst(member);
        }
    }

    private void ApplyCompAll_Click(object? sender, RoutedEventArgs e)
    {
        List<ArmyMemberTelemetry> playing = _latestMembers.Where(m => m.Playing).ToList();
        if (playing.Count == 0)
        {
            SetStatus("Tidak ada akun in-game untuk di-equip.");
            return;
        }

        int applied = 0;
        for (int i = 0; i < _compRoleRows.Count; i++)
        {
            CompRoleRow row = _compRoleRows[i];
            ArmyMemberTelemetry? member = !string.IsNullOrWhiteSpace(row.AccountUsername)
                ? playing.FirstOrDefault(m => string.Equals(m.Username, row.AccountUsername.Trim(), StringComparison.OrdinalIgnoreCase))
                : (i < playing.Count ? playing[i] : null);

            if (member == null)
                continue;

            _coordinator.SendTargetedCommand(member.Pid, "ApplyRole", new Dictionary<string, string>
            {
                ["role"] = row.RoleName,
                ["className"] = row.ClassName,
                ["weapon"] = row.WeaponName,
                ["helm"] = row.HelmName,
                ["cape"] = row.CapeName,
                ["potion"] = row.PotionOrScroll,
                ["skillMode"] = row.SkillMode
            });
            applied++;
        }

        SetStatus($"Apply Comp dikirim ke {applied} akun.");
    }

    private void RestockEnrage_Click(object? sender, RoutedEventArgs e)
    {
        _coordinator.SendBroadcastCommand("RestockEnrage");
        SetStatus("Mengirim semua akun ke /spellcraft untuk restock Scroll/Potion.");
    }

    private void SaveCompPreset_Click(object? sender, RoutedEventArgs e)
    {
        ArmyCompPreset? preset = GetSelectedPreset();
        if (preset == null)
            return;

        preset.Roles = _compRoleRows.Select(r => r.ToAssignment()).ToList();
        ArmyCompCatalog.SavePreset(preset);
        SetStatus($"Preset '{preset.Name}' disimpan ke army_comps.json.");
    }

    private void RunCompScript_Click(object? sender, RoutedEventArgs e)
    {
        ArmyCompPreset? preset = GetSelectedPreset();
        if (preset == null || string.IsNullOrWhiteSpace(preset.ScriptPath))
        {
            SetStatus("Preset ini belum memiliki script default.");
            return;
        }

        bool hasExplicitMapped = _compRoleRows.Any(r => !string.IsNullOrWhiteSpace(r.AccountUsername));
        List<ArmyRoleAssignment>? explicitRoles = hasExplicitMapped
            ? _compRoleRows.Select(r => r.ToAssignment()).ToList()
            : null;
        bool autoFarmMissing = AutoFarmMissingHeroCheck?.IsChecked != false;

        LaunchUltraPresetWithHeroGate(preset, explicitRoles, autoFarmMissing);
    }

    private void LaunchUltraPresetWithHeroGate(
        ArmyCompPreset preset,
        List<ArmyRoleAssignment>? explicitRoles,
        bool autoFarmMissing)
    {
        if (string.IsNullOrWhiteSpace(preset.ScriptPath))
        {
            SetStatus($"Preset '{preset.Name}' belum memiliki script.");
            return;
        }

        string fullPath = Path.Combine(ClientFileSources.SkuaScriptsDIR, preset.ScriptPath);
        if (!File.Exists(fullPath))
        {
            SetStatus($"File script tidak ditemukan: {preset.ScriptPath}");
            return;
        }

        List<ArmyMemberTelemetry> playing = _latestMembers.Where(m => m.Playing).ToList();
        if (playing.Count == 0)
        {
            SetStatus("Belum ada akun in-game.");
            return;
        }

        UltraTacticMeta? tactic = UltraF2pTactician.GetTacticMeta(preset.Id);
        ArmyMemberTelemetry? preferredLeader = ResolveLeader();
        bool strictMeta = StrictMetaClassCheck?.IsChecked != false;
        bool carryFifthWave = CarryFifthWaveCheck?.IsChecked == true;
        List<string> pinnedUsers = UltraF2pTactician.ParsePinnedUsernames(PinnedUltraBox?.Text);
        List<ArmyRoleAssignment> assignments;
        if (explicitRoles != null && explicitRoles.Count > 0)
        {
            assignments = explicitRoles;
            // If an Ultra tactic has duplicate classes in manually saved/old rows, re-auto-assign cleanly so taunts never collide
            if (tactic != null)
            {
                var nonEmptyFamilies = assignments
                    .Take(4)
                    .Select(a => UltraF2pTactician.CanonicalClassFamily(a.ClassName))
                    .Where(c => !string.IsNullOrWhiteSpace(c))
                    .ToList();
                if (nonEmptyFamilies.Count != nonEmptyFamilies.Distinct(StringComparer.OrdinalIgnoreCase).Count())
                {
                    var (dedupAssigned, _, _) = UltraF2pTactician.AutoAssignF2pSquad(preset, playing, preferredLeader?.Username, strictMeta, pinnedUsers);
                    assignments = dedupAssigned;
                }
            }
        }
        else
        {
            var (autoAssigned, _, _) = UltraF2pTactician.AutoAssignF2pSquad(preset, playing, preferredLeader?.Username, strictMeta, pinnedUsers);
            assignments = autoAssigned;

            if (string.Equals(GetSelectedPreset()?.Id, preset.Id, StringComparison.OrdinalIgnoreCase))
            {
                _compRoleRows.Clear();
                foreach (ArmyRoleAssignment a in assignments)
                    _compRoleRows.Add(new CompRoleRow(a));
                EvaluatePreFlightRows();
            }
        }

        int maxSlots = tactic != null ? Math.Min(4, assignments.Count) : assignments.Count;
        List<(ArmyMemberTelemetry Member, ArmyRoleAssignment Role)> squadPairs = [];
        HashSet<int> assignedPids = [];

        for (int i = 0; i < maxSlots; i++)
        {
            ArmyRoleAssignment role = assignments[i];
            ArmyMemberTelemetry? m = !string.IsNullOrWhiteSpace(role.AccountUsername)
                ? playing.FirstOrDefault(x => !assignedPids.Contains(x.Pid) && string.Equals(x.Username, role.AccountUsername.Trim(), StringComparison.OrdinalIgnoreCase))
                : playing.FirstOrDefault(x => !assignedPids.Contains(x.Pid));
            if (m == null)
                continue;

            assignedPids.Add(m.Pid);
            squadPairs.Add((m, role));
        }

        if (squadPairs.Count == 0)
        {
            SetStatus("Tidak ada akun yang cocok dengan slot komposisi.");
            return;
        }

        if (tactic != null)
            UltraF2pTactician.WriteUltraV2Config(preset.Id, assignments, squadPairs.Count);

        // Check if any mapped squad member lacks its assigned Ultra F2P hero
        List<(ArmyMemberTelemetry Member, string ClassName, string FullPath)> missingJobs = [];
        HashSet<int> missingPids = [];

        foreach (var (m, role) in squadPairs)
        {
            if (missingPids.Contains(m.Pid) || string.IsNullOrWhiteSpace(role.ClassName))
                continue;

            if (!UltraF2pTactician.MemberOwnsClass(m, role.ClassName)
                && UltraF2pTactician.TryGetClassFarmScript(role.ClassName, out string farmRelPath))
            {
                string farmFull = Path.Combine(ClientFileSources.SkuaScriptsDIR, farmRelPath);
                if (File.Exists(farmFull))
                {
                    missingPids.Add(m.Pid);
                    missingJobs.Add((m, role.ClassName, farmFull));
                }
            }
        }

        var wave2Plan = tactic != null && carryFifthWave && playing.Count > 4
            ? UltraF2pTactician.BuildWave2F2pSquad(preset, playing, squadPairs.Select(x => x.Role).ToList(), preferredLeader?.Username, strictMeta, pinnedUsers)
            : null;

        if (autoFarmMissing && missingJobs.Count > 0)
        {
            ArmySharedConfig w2Cfg = _coordinator.LoadConfig();
            w2Cfg.PinnedUltraUsernames = pinnedUsers;
            w2Cfg.UltraCarryFifthWaveEnabled = carryFifthWave;
            if (wave2Plan.HasValue)
            {
                w2Cfg.UltraWave2Pending = true;
                w2Cfg.UltraWave2PresetId = preset.Id;
                w2Cfg.UltraWave2OptionsStorage = wave2Plan.Value.OptionsStorage;
                w2Cfg.UltraWave2ScriptPath = fullPath;
                w2Cfg.UltraWave2SquadUsernames = wave2Plan.Value.Wave2Assignments.Select(r => r.AccountUsername).Where(u => !string.IsNullOrWhiteSpace(u)).ToList();
                w2Cfg.UltraWave2Roles = wave2Plan.Value.Wave2Assignments;
            }
            else
            {
                w2Cfg.UltraWave2Pending = false;
            }
            _coordinator.SaveConfig(w2Cfg);

            List<ArmyMemberTelemetry> helpers = playing.Where(m => !missingPids.Contains(m.Pid)).ToList();
            LaunchHeroFarmQueue(
                missingJobs,
                helpers,
                nextScriptPath: fullPath,
                nextTargetUsernames: squadPairs.Select(x => x.Member.Username).ToList(),
                nextUltraPresetId: tactic != null ? preset.Id : string.Empty,
                nextUltraRoles: tactic != null ? squadPairs.Select(x => x.Role).ToList() : null);
            return;
        }

        ArmyMemberTelemetry partyLeader = (preferredLeader != null && squadPairs.Any(x => x.Member.Pid == preferredLeader.Pid))
            ? preferredLeader
            : squadPairs[0].Member;

        List<ArmyMemberTelemetry> parkedExtras = tactic != null
            ? playing.Where(m => !squadPairs.Any(x => x.Member.Pid == m.Pid)).ToList()
            : [];

        ArmySharedConfig cfg = _coordinator.LoadConfig();
        cfg.LeaderUsername = partyLeader.Username;
        cfg.PinnedUltraUsernames = pinnedUsers;
        cfg.UltraCarryFifthWaveEnabled = carryFifthWave;
        if (tactic != null)
        {
            cfg.ActiveUltraSquadUsernames = squadPairs.Select(x => x.Member.Username).ToList();
            cfg.ActiveUltraPresetId = preset.Id;
            cfg.UltraWave1DispatchedUtc = DateTime.UtcNow;
            if (wave2Plan.HasValue)
            {
                cfg.UltraWave2Pending = true;
                cfg.UltraWave2PresetId = preset.Id;
                cfg.UltraWave2OptionsStorage = wave2Plan.Value.OptionsStorage;
                cfg.UltraWave2ScriptPath = fullPath;
                cfg.UltraWave2SquadUsernames = wave2Plan.Value.Wave2Assignments.Select(r => r.AccountUsername).Where(u => !string.IsNullOrWhiteSpace(u)).ToList();
                cfg.UltraWave2Roles = wave2Plan.Value.Wave2Assignments;
            }
            else
            {
                cfg.UltraWave2Pending = false;
                cfg.UltraWave2SquadUsernames.Clear();
                cfg.UltraWave2Roles.Clear();
            }
        }
        else
        {
            cfg.ActiveUltraSquadUsernames.Clear();
            cfg.ActiveUltraPresetId = string.Empty;
            cfg.UltraWave2Pending = false;
            cfg.UltraWave2SquadUsernames.Clear();
            cfg.UltraWave2Roles.Clear();
        }
        cfg.StagedQueueActive = false;
        cfg.StagedQueueDispatchedIndex = -1;
        cfg.StagedQueueIndex = 0;
        cfg.StagedQueueName = string.Empty;
        cfg.StagedChapters.Clear();
        cfg.StagedParticipantUsernames.Clear();
        cfg.StagedExpectedUsernames.Clear();
        cfg.UltraClassQueueActive = false;
        cfg.UltraClassQueueDispatchedIndex = -1;
        cfg.CarrySupportEnabled = false;
        cfg.CarryTargetUsernames.Clear();
        cfg.CarryActiveFocusUsername = string.Empty;
        cfg.CarryTaskName = string.Empty;
        cfg.CarryGoalItemName = string.Empty;
        cfg.CarryGoalSlot = 0;
        cfg.CarryGoalSlotValue = 0;
        cfg.CarryNextScriptPath = string.Empty;
        cfg.CarryNextTargetUsernames.Clear();
        cfg.CarryPerUserGoalItems.Clear();
        cfg.CarryNextUltraPresetId = string.Empty;
        cfg.CarryNextUltraRoles.Clear();
        if (cfg.RoomGuardEnabled)
        {
            cfg.RoomGuardEnabled = false;
            SyncRoomGuardCheckboxUi(false);
        }
        _coordinator.SaveConfig(cfg);

        // Isolate any 5th+ account BEFORE forming the 4-man Ultra party so it never clashes in party or room
        foreach (ArmyMemberTelemetry extra in parkedExtras)
        {
            _coordinator.SendTargetedCommand(extra.Pid, "ParkForUltra", new Dictionary<string, string>
            {
                ["parkMap"] = "battleon"
            });
        }

        if (squadPairs.Count >= 2)
        {
            string inviteTargets = string.Join(",", squadPairs.Where(x => x.Member.Pid != partyLeader.Pid).Select(x => x.Member.Username));
            if (!string.IsNullOrWhiteSpace(inviteTargets))
                _coordinator.SendTargetedCommand(partyLeader.Pid, "PartyInvite", new Dictionary<string, string> { ["targets"] = inviteTargets });
        }

        foreach (var (m, role) in squadPairs)
        {
            _coordinator.SendTargetedCommand(m.Pid, "ApplyRole", new Dictionary<string, string>
            {
                ["role"] = role.RoleName,
                ["className"] = role.ClassName,
                ["weapon"] = role.WeaponName,
                ["helm"] = role.HelmName,
                ["cape"] = role.CapeName,
                ["potion"] = role.PotionOrScroll,
                ["skillMode"] = role.SkillMode
            });
            _coordinator.SendTargetedCommand(m.Pid, "RunScript", new Dictionary<string, string> { ["path"] = fullPath });
        }

        string extraIdleNote = playing.Count > squadPairs.Count
            ? $" ({playing.Count - squadPairs.Count} akun tambahan Idle karena kapasitas room {squadPairs.Count} pemain)"
            : string.Empty;

        if (tactic != null)
            _coordinator.AppendActivityLog($"Ultra Tactician '{preset.Name}': config {tactic.OptionsStorage}.cfg disimpan, Party ({squadPairs.Count} akun) & Boost Gear disiapkan → start {Path.GetFileName(fullPath)}.{extraIdleNote}");

        SetStatus($"Apply & Start '{preset.Name}' ({squadPairs.Count} akun){extraIdleNote}.");
    }

    // ─── Tab 3: Shared Goal (#6) ───────────────────────────────────────
    private void QuickGoalPreset_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string payload })
        {
            string[] parts = payload.Split('|');
            if (parts.Length == 2)
            {
                GoalItemBox.Text = parts[0];
                GoalTargetBox.Text = parts[1];
            }
        }
    }

    private void ActivateSharedGoal_Click(object? sender, RoutedEventArgs e)
    {
        string item = (GoalItemBox.Text ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(item))
        {
            SetStatus("Masukkan nama item Shared Goal terlebih dahulu.");
            return;
        }

        int.TryParse(GoalTargetBox.Text?.Trim(), out int qty);
        qty = Math.Max(1, qty);

        ArmySharedConfig cfg = _coordinator.LoadConfig();
        cfg.SharedGoalEnabled = true;
        cfg.GoalItemName = item;
        cfg.GoalTargetQty = qty;
        cfg.StaySupportUntilAllDone = StaySupportCheck.IsChecked == true;
        cfg.GoalNextScriptPath = (GoalNextScriptBox.Text ?? string.Empty).Trim();
        cfg.GoalAllCompletedDispatched = false;
        if (!cfg.ExtraTrackedItems.Contains(item, StringComparer.OrdinalIgnoreCase))
            cfg.ExtraTrackedItems.Add(item);

        _coordinator.SaveConfig(cfg);
        RefreshTelemetryNow();
        SetStatus($"Shared Goal '{item}' x{qty} aktif (Stay Support={(cfg.StaySupportUntilAllDone ? "ON" : "OFF")}).");
    }

    private void StopSharedGoal_Click(object? sender, RoutedEventArgs e)
    {
        ArmySharedConfig cfg = _coordinator.LoadConfig();
        cfg.SharedGoalEnabled = false;
        cfg.GoalAllCompletedDispatched = false;
        _coordinator.SaveConfig(cfg);
        RefreshTelemetryNow();
        SetStatus("Shared Goal dinonaktifkan.");
    }

    // ─── Tab 4: 6-Pillar Progression Matrix ────────────────────────────
    private void MatrixCategory_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string cat })
            return;

        _selectedCategory = cat;
        UpdateMatrixCategoryButtons();
        RefreshProgressionMatrix();
    }

    private void UpdateMatrixCategoryButtons()
    {
        Button[] buttons = [CatBtnEvent, CatBtnStory, CatBtnClass, CatBtnBadge, CatBtnForge, CatBtnBoost, CatBtnUltra];
        foreach (Button btn in buttons)
        {
            bool active = string.Equals(btn.Tag as string, _selectedCategory, StringComparison.Ordinal);
            if (active)
            {
                if (!btn.Classes.Contains("skua-primary"))
                    btn.Classes.Add("skua-primary");
            }
            else
            {
                btn.Classes.Remove("skua-primary");
            }
        }
    }

    private void MatrixSearch_TextChanged(object? sender, TextChangedEventArgs e) => RefreshProgressionMatrix();

    private void MatrixFilter_Changed(object? sender, RoutedEventArgs e) => RefreshProgressionMatrix();

    private List<ArmyChapterEntry> GetOrDiscoverChapters(ArmyProgressionItem item)
    {
        if (string.IsNullOrWhiteSpace(item.FolderPath))
            return [];

        List<ArmyMemberTelemetry> playing = _latestMembers.Where(m => m.Playing).ToList();
        bool includeMember = playing.Count > 0 && playing.All(m => m.IsMember);
        if (includeMember != _chapterCacheIncludeMember)
        {
            _chapterCache.Clear();
            _chapterCacheIncludeMember = includeMember;
        }

        if (!_chapterCache.TryGetValue(item.Id, out List<ArmyChapterEntry>? chapters))
        {
            chapters = ArmyChapterService.DiscoverChapters(item.FolderPath, includeMember);
            _chapterCache[item.Id] = chapters;
        }
        return chapters;
    }

    private void RegisterChapterSlotsToConfig(List<ArmyChapterEntry> chapters)
    {
        if (_coordinator == null || chapters.Count == 0)
            return;

        ArmySharedConfig cfg = _coordinator.LoadConfig();
        HashSet<int> itemBaseSlots = _progressionItems
            .Where(i => i.CheckSlot > 0)
            .Select(i => i.CheckSlot)
            .ToHashSet();

        List<int> chapterSlots = chapters
            .Select(c => c.CheckSlot)
            .Where(s => s > 0)
            .Distinct()
            .Take(24)
            .ToList();

        List<int> updated = itemBaseSlots.ToList();
        foreach (int s in chapterSlots)
        {
            if (!updated.Contains(s))
                updated.Add(s);
        }

        if (updated.Count < 45)
        {
            foreach (int existing in cfg.ExtraTrackedSlots)
            {
                if (updated.Count >= 45)
                    break;
                if (existing > 0 && !updated.Contains(existing))
                    updated.Add(existing);
            }
        }

        if (!updated.SequenceEqual(cfg.ExtraTrackedSlots))
        {
            cfg.ExtraTrackedSlots = updated;
            _coordinator.SaveConfig(cfg);
        }
    }

    private void RefreshProgressionMatrix()
    {
        if (MatrixControl == null || _progressionItems.Count == 0)
            return;

        string query = (MatrixSearchBox?.Text ?? string.Empty).Trim();
        bool onlyMissing = MatrixOnlyMissingCheck?.IsChecked == true;
        List<ArmyMemberTelemetry> playing = _latestMembers.Where(m => m.Playing).ToList();

        IEnumerable<ProgressionMatrixRow> rows = _progressionItems
            .Where(i => string.Equals(i.Category, _selectedCategory, StringComparison.Ordinal))
            .Where(i => string.IsNullOrWhiteSpace(query)
                || i.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
                || i.Subtitle.Contains(query, StringComparison.OrdinalIgnoreCase)
                || i.MapName.Contains(query, StringComparison.OrdinalIgnoreCase))
            .Select(i =>
            {
                List<ArmyChapterEntry> chapters = GetOrDiscoverChapters(i);
                bool expanded = _expandedMatrixIds.Contains(i.Id);
                return new ProgressionMatrixRow(i, playing, chapters, expanded);
            });

        if (onlyMissing)
            rows = rows.Where(r => r.MissingPids.Count > 0 || r.CanAlwaysRun || r.HasMissingChapter);

        MatrixControl.ItemsSource = rows.ToList();
    }

    private void MatrixToggleChapters_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: ProgressionMatrixRow row })
            return;

        if (_expandedMatrixIds.Contains(row.Item.Id))
        {
            _expandedMatrixIds.Remove(row.Item.Id);
        }
        else
        {
            _expandedMatrixIds.Add(row.Item.Id);
            List<ArmyChapterEntry> chapters = GetOrDiscoverChapters(row.Item);
            RegisterChapterSlotsToConfig(chapters);
        }

        RefreshProgressionMatrix();
    }

    private void MatrixRunStaged_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: ProgressionMatrixRow row })
            return;

        List<ArmyChapterEntry> chapters = GetOrDiscoverChapters(row.Item)
            .Where(c => File.Exists(c.FullScriptPath))
            .ToList();

        if (chapters.Count == 0)
        {
            SetStatus($"Tidak ditemukan file chapter di '{row.Item.FolderPath}'.");
            return;
        }

        RegisterChapterSlotsToConfig(chapters);
        List<ArmyMemberTelemetry> playing = _latestMembers.Where(m => m.Playing).ToList();
        if (playing.Count == 0)
        {
            SetStatus("Belum ada akun in-game untuk Run Bertahap.");
            return;
        }

        ArmySharedConfig cfg = _coordinator.LoadConfig();
        cfg.RoomGuardEnabled = false;
        SyncRoomGuardCheckboxUi(false);

        cfg.CarrySupportEnabled = true;
        cfg.CarryFocusOneTargetAtATime = CarryFocusOneCheck?.IsChecked != false;
        cfg.CarryNextScriptPath = string.Empty;

        cfg.StagedQueueActive = true;
        cfg.StagedQueueName = row.Name;
        cfg.StagedQueueIndex = 0;
        cfg.StagedQueueDispatchedIndex = -1;
        cfg.UltraClassQueueActive = false;
        cfg.UltraClassQueueDispatchedIndex = -1;
        cfg.ActiveUltraSquadUsernames.Clear();
        cfg.ActiveUltraPresetId = string.Empty;
        cfg.StagedParticipantUsernames = playing
            .Select(m => m.Username)
            .Where(u => !string.IsNullOrWhiteSpace(u))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        cfg.StagedExpectedUsernames = cfg.StagedParticipantUsernames.ToList();
        cfg.StagedChapters = chapters.Select(c => new ArmyStagedChapterStep
        {
            Name = c.Name,
            ScriptPath = c.FullScriptPath,
            CheckSlot = c.CheckSlot,
            CheckValue = c.CheckValue
        }).ToList();

        _coordinator.SaveConfig(cfg);

        _coordinator.AppendActivityLog($"Memulai Party Bertahap '{row.Name}' ({chapters.Count} chapter) — tidak saling meninggalkan!");
        SetStatus($"Memulai '{row.Name}' bertahap ({chapters.Count} chapter)...");
    }

    private void ChapterRunCarry_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: ChapterMatrixRow chRow })
            return;

        ArmyChapterEntry ch = chRow.Entry;
        if (!File.Exists(ch.FullScriptPath))
        {
            SetStatus($"File script chapter tidak ditemukan: {ch.RelativeScriptPath}");
            return;
        }

        RegisterChapterSlotsToConfig([ch]);
        List<ArmyMemberTelemetry> playing = _latestMembers.Where(m => m.Playing).ToList();
        if (playing.Count == 0)
        {
            SetStatus("Belum ada akun in-game.");
            return;
        }

        List<ArmyMemberTelemetry> runners = chRow.MissingPids.Count > 0
            ? playing.Where(m => chRow.MissingPids.Contains(m.Pid)).ToList()
            : playing;

        List<ArmyMemberTelemetry> helpers = playing
            .Where(m => runners.All(r => r.Pid != m.Pid))
            .ToList();

        ArmySharedConfig cfg = _coordinator.LoadConfig();
        cfg.StagedQueueActive = false;
        cfg.StagedQueueDispatchedIndex = -1;
        cfg.StagedChapters.Clear();
        cfg.UltraClassQueueActive = false;
        cfg.UltraClassQueueDispatchedIndex = -1;
        cfg.ActiveUltraSquadUsernames.Clear();
        cfg.ActiveUltraPresetId = string.Empty;

        if (cfg.RoomGuardEnabled)
        {
            cfg.RoomGuardEnabled = false;
            SyncRoomGuardCheckboxUi(false);
        }

        if (MatrixAutoCarryCheck?.IsChecked == true && helpers.Count > 0)
        {
            cfg.CarrySupportEnabled = true;
            cfg.CarryFocusOneTargetAtATime = CarryFocusOneCheck?.IsChecked != false;
            cfg.CarryTaskName = ch.Name;
            cfg.CarryTargetUsernames = runners.Select(r => r.Username).ToList();
            cfg.CarryActiveFocusUsername = cfg.CarryTargetUsernames.FirstOrDefault() ?? string.Empty;
            cfg.CarryGoalItemName = string.Empty;
            cfg.CarryGoalSlot = ch.CheckSlot;
            cfg.CarryGoalSlotValue = ch.CheckValue;
            cfg.CarryNextScriptPath = string.Empty;
        }
        else
        {
            cfg.CarrySupportEnabled = false;
            cfg.CarryTargetUsernames.Clear();
            cfg.CarryActiveFocusUsername = string.Empty;
            cfg.CarryTaskName = string.Empty;
        }
        _coordinator.SaveConfig(cfg);

        foreach (ArmyMemberTelemetry runner in runners)
            _coordinator.SendTargetedCommand(runner.Pid, "RunScript", new Dictionary<string, string> { ["path"] = ch.FullScriptPath });

        string msg = helpers.Count > 0 && cfg.CarrySupportEnabled
            ? $"Chapter '{ch.Name}': {runners.Count} akun jalan, {helpers.Count} akun bantu Carry (fokus {cfg.CarryActiveFocusUsername})."
            : $"Menjalankan chapter '{ch.Name}' di {runners.Count} akun.";
        _coordinator.AppendActivityLog(msg);
        SetStatus(msg);
    }

    private void MatrixJoin_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: ProgressionMatrixRow row } || string.IsNullOrWhiteSpace(row.Item.MapName))
            return;

        int room = MatrixAutoSyncRoomCheck.IsChecked == true ? _coordinator.GeneratePrivateRoomNumber() : 0;
        if (MatrixAutoSyncRoomCheck.IsChecked == true && room > 0)
        {
            ArmySharedConfig cfg = _coordinator.LoadConfig();
            cfg.RoomGuardEnabled = true;
            cfg.GuardMap = row.Item.MapName;
            cfg.GuardRoom = room;
            cfg.GuardCell = "Enter";
            cfg.GuardPad = "Spawn";
            _coordinator.SaveConfig(cfg);
        }

        _coordinator.SendBroadcastCommand("JoinRoom", new Dictionary<string, string>
        {
            ["map"] = row.Item.MapName,
            ["room"] = room.ToString(),
            ["cell"] = "Enter",
            ["pad"] = "Spawn"
        });
        SetStatus(room > 0
            ? $"Semua tab join /{row.Item.MapName}-{room} (Room Guard ON)."
            : $"Semua tab join /{row.Item.MapName}.");
    }

    private void MatrixRunMissing_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: ProgressionMatrixRow row })
            return;

        if (string.Equals(row.Item.Category, "Ultra Bosses", StringComparison.OrdinalIgnoreCase)
            && UltraF2pTactician.MapProgressionIdToPresetId(row.Item.Id) is { } ultraPresetId
            && _presets.FirstOrDefault(p => string.Equals(p.Id, ultraPresetId, StringComparison.OrdinalIgnoreCase)) is { } matchedPreset)
        {
            LaunchUltraPresetWithHeroGate(matchedPreset, explicitRoles: null, autoFarmMissing: AutoFarmMissingHeroCheck?.IsChecked != false);
            return;
        }

        string fullPath = Path.Combine(ClientFileSources.SkuaScriptsDIR, row.Item.ScriptPath);
        if (!File.Exists(fullPath))
        {
            SetStatus($"Script belum tersedia: {row.Item.ScriptPath}");
            return;
        }

        List<int> targets = row.MissingPids;
        if (targets.Count == 0)
        {
            SetStatus($"Semua akun sudah menyelesaikan '{row.Name}'.");
            return;
        }

        bool isSingleRoomCategory = string.Equals(row.Item.Category, "Ultra Bosses", StringComparison.OrdinalIgnoreCase);
        ArmySharedConfig cfg = _coordinator.LoadConfig();
        cfg.StagedQueueActive = false;
        cfg.StagedQueueDispatchedIndex = -1;
        cfg.UltraClassQueueActive = false;
        cfg.UltraClassQueueDispatchedIndex = -1;
        if (!isSingleRoomCategory)
        {
            cfg.ActiveUltraSquadUsernames.Clear();
            cfg.ActiveUltraPresetId = string.Empty;
        }
        if (!isSingleRoomCategory && cfg.RoomGuardEnabled)
        {
            cfg.RoomGuardEnabled = false;
            SyncRoomGuardCheckboxUi(false);
            _coordinator.AppendActivityLog($"Room Guard dimatikan otomatis untuk script multi-map '{row.Name}'.");
        }

        List<ArmyMemberTelemetry> missingMembers = _latestMembers.Where(m => targets.Contains(m.Pid)).ToList();
        List<ArmyMemberTelemetry> helperMembers = _latestMembers.Where(m => m.Playing && !targets.Contains(m.Pid)).ToList();

        if (MatrixAutoCarryCheck?.IsChecked == true && helperMembers.Count > 0)
        {
            cfg.CarrySupportEnabled = true;
            cfg.CarryFocusOneTargetAtATime = CarryFocusOneCheck?.IsChecked != false;
            cfg.CarryTaskName = row.Name;
            cfg.CarryTargetUsernames = missingMembers.Select(m => m.Username).ToList();
            cfg.CarryActiveFocusUsername = cfg.CarryTargetUsernames.FirstOrDefault() ?? string.Empty;
            cfg.CarryGoalItemName = row.Item.CheckItemName;
            cfg.CarryGoalSlot = row.Item.CheckSlot;
            cfg.CarryGoalSlotValue = row.Item.CheckValue;
            _coordinator.AppendActivityLog($"Auto Carry aktif ({(cfg.CarryFocusOneTargetAtATime ? "Fokus 1 Target" : "Split")}) untuk '{row.Name}': {helperMembers.Count} akun bantu {cfg.CarryActiveFocusUsername} dulu.");
        }
        else
        {
            cfg.CarrySupportEnabled = false;
            cfg.CarryTargetUsernames.Clear();
            cfg.CarryActiveFocusUsername = string.Empty;
            cfg.CarryTaskName = string.Empty;
            cfg.CarryGoalItemName = string.Empty;
            cfg.CarryGoalSlot = 0;
            cfg.CarryGoalSlotValue = 0;
        }
        _coordinator.SaveConfig(cfg);

        foreach (int pid in targets)
            _coordinator.SendTargetedCommand(pid, "RunScript", new Dictionary<string, string> { ["path"] = fullPath });

        SetStatus(cfg.CarrySupportEnabled
            ? $"Menjalankan {row.Name} di {targets.Count} akun kurang • {helperMembers.Count} akun masuk Carry Support."
            : $"Menjalankan {row.Name} di {targets.Count} akun yang masih kurang.");
    }

    private void MatrixRunAll_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: ProgressionMatrixRow row })
            return;

        if (string.Equals(row.Item.Category, "Ultra Bosses", StringComparison.OrdinalIgnoreCase)
            && UltraF2pTactician.MapProgressionIdToPresetId(row.Item.Id) is { } ultraPresetId
            && _presets.FirstOrDefault(p => string.Equals(p.Id, ultraPresetId, StringComparison.OrdinalIgnoreCase)) is { } matchedPreset)
        {
            LaunchUltraPresetWithHeroGate(matchedPreset, explicitRoles: null, autoFarmMissing: AutoFarmMissingHeroCheck?.IsChecked != false);
            return;
        }

        if (row.HasChapters)
        {
            MatrixRunStaged_Click(sender, e);
            return;
        }

        string fullPath = Path.Combine(ClientFileSources.SkuaScriptsDIR, row.Item.ScriptPath);
        if (!File.Exists(fullPath))
        {
            SetStatus($"Script belum tersedia: {row.Item.ScriptPath}");
            return;
        }

        List<ArmyMemberTelemetry> playing = _latestMembers.Where(m => m.Playing).ToList();
        bool canAutoCarry = MatrixAutoCarryCheck?.IsChecked == true && !row.CanAlwaysRun;
        if (canAutoCarry && row.MissingPids.Count > 0 && row.MissingPids.Count < playing.Count)
        {
            MatrixRunMissing_Click(sender, e);
            return;
        }

        bool isSingleRoomCategory = string.Equals(row.Item.Category, "Ultra Bosses", StringComparison.OrdinalIgnoreCase);
        ArmySharedConfig cfg = _coordinator.LoadConfig();
        cfg.StagedQueueActive = false;
        cfg.StagedQueueDispatchedIndex = -1;
        cfg.UltraClassQueueActive = false;
        cfg.UltraClassQueueDispatchedIndex = -1;
        if (!isSingleRoomCategory)
        {
            cfg.ActiveUltraSquadUsernames.Clear();
            cfg.ActiveUltraPresetId = string.Empty;
        }
        if (canAutoCarry && playing.Count > 0)
        {
            cfg.CarrySupportEnabled = true;
            cfg.CarryFocusOneTargetAtATime = CarryFocusOneCheck?.IsChecked != false;
            cfg.CarryTaskName = row.Name;
            cfg.CarryTargetUsernames = playing
                .Where(m => row.MissingPids.Count == 0 || row.MissingPids.Contains(m.Pid))
                .Select(m => m.Username)
                .ToList();
            cfg.CarryActiveFocusUsername = cfg.CarryTargetUsernames.FirstOrDefault() ?? string.Empty;
            cfg.CarryGoalItemName = row.Item.CheckItemName;
            cfg.CarryGoalSlot = row.Item.CheckSlot;
            cfg.CarryGoalSlotValue = row.Item.CheckValue;
        }
        else
        {
            cfg.CarrySupportEnabled = false;
            cfg.CarryTargetUsernames.Clear();
            cfg.CarryActiveFocusUsername = string.Empty;
            cfg.CarryTaskName = string.Empty;
            cfg.CarryGoalItemName = string.Empty;
            cfg.CarryGoalSlot = 0;
            cfg.CarryGoalSlotValue = 0;
        }

        if (isSingleRoomCategory && MatrixAutoSyncRoomCheck.IsChecked == true && !string.IsNullOrWhiteSpace(row.Item.MapName))
        {
            int room = _coordinator.GeneratePrivateRoomNumber();
            cfg.RoomGuardEnabled = true;
            cfg.GuardMap = row.Item.MapName;
            cfg.GuardRoom = room;
            cfg.GuardCell = "Enter";
            cfg.GuardPad = "Spawn";
            SyncRoomGuardCheckboxUi(true);
        }
        else if (!isSingleRoomCategory && cfg.RoomGuardEnabled)
        {
            cfg.RoomGuardEnabled = false;
            SyncRoomGuardCheckboxUi(false);
            _coordinator.AppendActivityLog($"Room Guard dimatikan otomatis untuk script multi-map '{row.Name}'.");
        }
        _coordinator.SaveConfig(cfg);

        _coordinator.SendBroadcastCommand("RunScript", new Dictionary<string, string> { ["path"] = fullPath });
        SetStatus($"Menjalankan '{row.Name}' serentak di seluruh tab.");
    }

    private void SetStatus(string message)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (FooterStatusText != null)
                FooterStatusText.Text = message;
        });
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        try { _pollTimer?.Dispose(); } catch { }
        _pollTimer = null;
    }
}

public sealed class LiveMemberRow
{
    private static readonly IBrush _farmBrush = new SolidColorBrush(Color.Parse("#15803D"));
    private static readonly IBrush _supportBrush = new SolidColorBrush(Color.Parse("#0284C7"));
    private static readonly IBrush _pausedBrush = new SolidColorBrush(Color.Parse("#D97706"));
    private static readonly IBrush _stuckBrush = new SolidColorBrush(Color.Parse("#DC2626"));
    private static readonly IBrush _relogBrush = new SolidColorBrush(Color.Parse("#7C3AED"));
    private static readonly IBrush _syncBrush = new SolidColorBrush(Color.Parse("#0284C7"));
    private static readonly IBrush _idleBrush = new SolidColorBrush(Color.Parse("#475569"));
    private static readonly IBrush _mutedTextBrush = new SolidColorBrush(Color.Parse("#94A3B8"));
    private static readonly IBrush _warnServerBrush = new SolidColorBrush(Color.Parse("#F59E0B"));

    public int Pid { get; }
    public string AccountTitle { get; }
    public string ServerAndRam { get; }
    public IBrush ServerBrush { get; }
    public string Status { get; }
    public IBrush StatusBrush { get; }
    public string MapRoomText { get; }
    public string CellPadText { get; }
    public string HpText { get; }
    public string ReadyText { get; }
    public IBrush ReadyBrush { get; }
    public string ClassName { get; }
    public string RankText { get; }
    public string ActivityText { get; }
    public string ScriptAndStallText { get; }

    public LiveMemberRow(ArmyMemberTelemetry m, string leaderName, string leaderServer)
    {
        Pid = m.Pid;
        bool isLeader = !string.IsNullOrWhiteSpace(leaderName)
            && string.Equals(m.Username, leaderName, StringComparison.OrdinalIgnoreCase);
        AccountTitle = isLeader ? $"★ {m.Username}" : m.Username;
        string serverLabel = string.IsNullOrWhiteSpace(m.ServerName) ? "-" : m.ServerName;
        bool serverMismatch = !isLeader
            && m.Playing
            && !string.IsNullOrWhiteSpace(leaderServer)
            && !string.IsNullOrWhiteSpace(m.ServerName)
            && !string.Equals(m.ServerName, leaderServer, StringComparison.OrdinalIgnoreCase);
        ServerAndRam = serverMismatch
            ? $"{serverLabel} (Beda!) • {m.WorkingSetMb} MB"
            : $"{serverLabel} • {m.WorkingSetMb} MB";
        ServerBrush = serverMismatch ? _warnServerBrush : _mutedTextBrush;

        Status = m.Status.ToUpperInvariant();
        StatusBrush = m.Status switch
        {
            "Farming" => _farmBrush,
            "Supporting" => _supportBrush,
            "Syncing" => _syncBrush,
            "Paused" => _pausedBrush,
            "Stuck" or "Dead" or "Offline" => _stuckBrush,
            "Relogging" => _relogBrush,
            _ => _idleBrush
        };

        MapRoomText = string.IsNullOrWhiteSpace(m.FullMapName) ? "(No Map)" : $"/{m.FullMapName}";
        CellPadText = $"{m.Cell} / {m.Pad}";
        HpText = m.MaxHp > 0 ? $"{m.Hp}/{m.MaxHp}" : "-";
        ReadyText = m.ReadyCheckActive ? (m.IsReady ? "READY ✓" : m.ReadyNote) : $"Lv.{m.Level}";
        ReadyBrush = m.ReadyCheckActive && !m.IsReady ? _stuckBrush : _farmBrush;
        ClassName = string.IsNullOrWhiteSpace(m.ClassName) ? "-" : m.ClassName;
        RankText = m.ClassRank > 0 ? $"Rank {m.ClassRank}" : string.Empty;

        ActivityText = string.IsNullOrWhiteSpace(m.CurrentActivity)
            ? (m.IsBusy ? "Sedang berjalan..." : "Idle")
            : m.CurrentActivity;
        string scriptName = string.IsNullOrWhiteSpace(m.LoadedScriptName) ? "No Script" : m.LoadedScriptName;
        int pingAge = Math.Max(0, (int)(DateTime.UtcNow - m.LastHeartbeatUtc).TotalSeconds);
        ScriptAndStallText = $"{scriptName} • Stall: {m.StallSeconds}s • Ping: {pingAge}d";
    }
}

public sealed class CompRoleRow : INotifyPropertyChanged
{
    private static readonly IBrush _okBrush = new SolidColorBrush(Color.Parse("#15803D"));
    private static readonly IBrush _warnBrush = new SolidColorBrush(Color.Parse("#B91C1C"));
    private static readonly IBrush _neutralBrush = new SolidColorBrush(Color.Parse("#475569"));

    private string _accountUsername;
    private string _roleName;
    private string _className;
    private string _potionOrScroll;
    private string _minStockText;
    private string _preFlightStatus = "Menunggu akun...";
    private IBrush _preFlightBrush = _neutralBrush;
    private bool _canFarmHero;

    public int SlotIndex { get; }
    public string SlotLabel => $"#{SlotIndex}";
    public string WeaponName { get; }
    public string HelmName { get; }
    public string CapeName { get; }
    public string SkillMode { get; }

    public string AccountUsername
    {
        get => _accountUsername;
        set { _accountUsername = value; OnPropertyChanged(); }
    }

    public string RoleName
    {
        get => _roleName;
        set { _roleName = value; OnPropertyChanged(); }
    }

    public string ClassName
    {
        get => _className;
        set { _className = value; OnPropertyChanged(); }
    }

    public string PotionOrScroll
    {
        get => _potionOrScroll;
        set { _potionOrScroll = value; OnPropertyChanged(); }
    }

    public string MinStockText
    {
        get => _minStockText;
        set { _minStockText = value; OnPropertyChanged(); }
    }

    public string PreFlightStatus
    {
        get => _preFlightStatus;
        private set { _preFlightStatus = value; OnPropertyChanged(); }
    }

    public IBrush PreFlightBrush
    {
        get => _preFlightBrush;
        private set { _preFlightBrush = value; OnPropertyChanged(); }
    }

    public bool CanFarmHero
    {
        get => _canFarmHero;
        private set { _canFarmHero = value; OnPropertyChanged(); }
    }

    public CompRoleRow(ArmyRoleAssignment r)
    {
        SlotIndex = r.SlotIndex;
        _accountUsername = r.AccountUsername;
        _roleName = r.RoleName;
        _className = r.ClassName;
        _potionOrScroll = r.PotionOrScroll;
        _minStockText = r.MinConsumableStock.ToString();
        WeaponName = r.WeaponName;
        HelmName = r.HelmName;
        CapeName = r.CapeName;
        SkillMode = r.SkillMode;
    }

    public void EvaluateAgainst(ArmyMemberTelemetry? member)
    {
        if (member == null || !member.Playing)
        {
            PreFlightStatus = "Offline / belum dipetakan";
            PreFlightBrush = _neutralBrush;
            CanFarmHero = false;
            return;
        }

        List<string> missing = [];
        bool missingClass = false;
        if (!string.IsNullOrWhiteSpace(ClassName))
        {
            bool classMatched = UltraF2pTactician.MemberOwnsClass(member, ClassName);
            if (!classMatched)
            {
                missingClass = true;
                missing.Add($"Class: {ClassName}");
            }
        }

        CanFarmHero = missingClass && UltraF2pTactician.TryGetClassFarmScript(ClassName, out _);

        int.TryParse(MinStockText, out int minQty);
        if (!string.IsNullOrWhiteSpace(PotionOrScroll) && minQty > 0)
        {
            member.Consumables.TryGetValue(PotionOrScroll, out int haveQty);
            if (haveQty < minQty)
                missing.Add($"{PotionOrScroll} ({haveQty}/{minQty})");
        }

        if (missing.Count == 0)
        {
            PreFlightStatus = $"{member.Username}: SIAP ✓";
            PreFlightBrush = _okBrush;
        }
        else
        {
            PreFlightStatus = $"{member.Username} KURANG: {string.Join(", ", missing)}";
            PreFlightBrush = _warnBrush;
        }
    }

    public ArmyRoleAssignment ToAssignment()
    {
        int.TryParse(MinStockText, out int minQty);
        return new ArmyRoleAssignment
        {
            SlotIndex = SlotIndex,
            AccountUsername = AccountUsername.Trim(),
            RoleName = RoleName.Trim(),
            ClassName = ClassName.Trim(),
            PotionOrScroll = PotionOrScroll.Trim(),
            MinConsumableStock = Math.Max(0, minQty),
            WeaponName = WeaponName,
            HelmName = HelmName,
            CapeName = CapeName,
            SkillMode = SkillMode
        };
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public sealed class GoalMemberRow
{
    private static readonly IBrush _doneBrush = new SolidColorBrush(Color.Parse("#15803D"));
    private static readonly IBrush _supportBrush = new SolidColorBrush(Color.Parse("#0284C7"));
    private static readonly IBrush _farmBrush = new SolidColorBrush(Color.Parse("#B45309"));

    public string Header { get; }
    public string StateLabel { get; }
    public IBrush StateBrush { get; }
    public double Percent { get; }

    public GoalMemberRow(ArmyMemberTelemetry m, ArmySharedConfig cfg)
    {
        int target = Math.Max(1, cfg.GoalTargetQty);
        int have = cfg.SharedGoalEnabled ? m.GoalHave : 0;
        Percent = cfg.SharedGoalEnabled ? Math.Min(100.0, Math.Round(100.0 * have / target, 1)) : 0;
        Header = $"{m.Username}  ({have}/{target} {cfg.GoalItemName})";

        if (!cfg.SharedGoalEnabled)
        {
            StateLabel = "IDLE";
            StateBrush = _farmBrush;
        }
        else if (m.SupportModeActive)
        {
            StateLabel = "SUPPORTING TEAM ✓";
            StateBrush = _supportBrush;
        }
        else if (m.GoalReached)
        {
            StateLabel = "TARGET TERCAPAI ✓";
            StateBrush = _doneBrush;
        }
        else
        {
            StateLabel = $"KURANG {Math.Max(0, target - have)}";
            StateBrush = _farmBrush;
        }
    }
}

public sealed class ChapterMatrixRow
{
    private static readonly IBrush _doneBrush = new SolidColorBrush(Color.Parse("#15803D"));
    private static readonly IBrush _partialBrush = new SolidColorBrush(Color.Parse("#B45309"));
    private static readonly IBrush _infoBrush = new SolidColorBrush(Color.Parse("#475569"));

    public ArmyChapterEntry Entry { get; }
    public string Title { get; }
    public string Breakdown { get; }
    public string StateLabel { get; }
    public IBrush StateBrush { get; }
    public List<int> MissingPids { get; }

    public ChapterMatrixRow(ArmyChapterEntry entry, List<ArmyMemberTelemetry> playing)
    {
        Entry = entry;
        Title = $"{entry.Name}  ({Path.GetFileName(entry.RelativeScriptPath)})";
        MissingPids = [];

        if (playing.Count == 0)
        {
            StateLabel = "LOGIN";
            StateBrush = _infoBrush;
            Breakdown = entry.CheckSlot > 0 ? $"Slot {entry.CheckSlot} ≥ {entry.CheckValue}" : "Per-chapter script";
            return;
        }

        if (entry.CheckSlot <= 0 || entry.CheckValue <= 0)
        {
            StateLabel = $"SIAP ({playing.Count})";
            StateBrush = _infoBrush;
            Breakdown = "Klik Start (+Carry) untuk menjalankan chapter ini.";
            MissingPids.AddRange(playing.Select(p => p.Pid));
            return;
        }

        List<string> done = [];
        List<string> missing = [];
        foreach (ArmyMemberTelemetry m in playing)
        {
            bool ok = m.TrackedSlotValues.TryGetValue(entry.CheckSlot, out int v) && v >= entry.CheckValue;
            if (ok)
                done.Add(m.Username);
            else
            {
                missing.Add(m.Username);
                MissingPids.Add(m.Pid);
            }
        }

        if (missing.Count == 0)
        {
            StateLabel = $"SELESAI ({done.Count}/{playing.Count})";
            StateBrush = _doneBrush;
            Breakdown = $"Semua selesai: {string.Join(", ", done)}";
        }
        else
        {
            StateLabel = $"KURANG {missing.Count}/{playing.Count}";
            StateBrush = _partialBrush;
            string donePart = done.Count > 0 ? $"Selesai: {string.Join(", ", done)} • " : string.Empty;
            Breakdown = $"{donePart}Kurang: {string.Join(", ", missing)}";
        }
    }
}

public sealed class ProgressionMatrixRow
{
    private static readonly IBrush _doneBrush = new SolidColorBrush(Color.Parse("#15803D"));
    private static readonly IBrush _partialBrush = new SolidColorBrush(Color.Parse("#B45309"));
    private static readonly IBrush _infoBrush = new SolidColorBrush(Color.Parse("#475569"));

    public ArmyProgressionItem Item { get; }
    public string Name => Item.Name;
    public string Subtitle => Item.Subtitle;
    public string JoinLabel => $"/join {Item.MapName}";
    public string ArmyStatusText { get; }
    public IBrush StatusBrush { get; }
    public string AccountBreakdownText { get; }
    public List<int> MissingPids { get; }
    public bool CanRunMissing => MissingPids.Count > 0 && !HasChapters;
    public bool CanAlwaysRun => Item.CheckSlot <= 0 && string.IsNullOrWhiteSpace(Item.CheckItemName);

    public List<ChapterMatrixRow> Chapters { get; }
    public bool HasChapters => Chapters.Count > 0;
    public bool IsChaptersExpanded { get; }
    public string ChaptersButtonLabel => $"Chapters ({Chapters.Count})";
    public bool HasMissingChapter => Chapters.Any(c => c.MissingPids.Count > 0);

    public ProgressionMatrixRow(
        ArmyProgressionItem item,
        List<ArmyMemberTelemetry> playing,
        List<ArmyChapterEntry>? chapterEntries = null,
        bool isExpanded = false)
    {
        Item = item;
        MissingPids = [];
        IsChaptersExpanded = isExpanded;
        Chapters = chapterEntries != null
            ? chapterEntries.Select(e => new ChapterMatrixRow(e, playing)).ToList()
            : [];

        if (playing.Count == 0)
        {
            ArmyStatusText = "LOGIN AKUN";
            StatusBrush = _infoBrush;
            AccountBreakdownText = "Buka dan login tab akun untuk mengecek status army.";
            return;
        }

        if (HasChapters)
        {
            var trackable = Chapters.Where(c => c.Entry.CheckSlot > 0 && c.Entry.CheckValue > 0).ToList();
            if (trackable.Count > 0)
            {
                int doneChapters = trackable.Count(c => c.MissingPids.Count == 0);
                int missingChapters = trackable.Count - doneChapters;
                if (missingChapters == 0)
                {
                    ArmyStatusText = $"SELESAI ({doneChapters}/{trackable.Count} ch)";
                    StatusBrush = _doneBrush;
                    AccountBreakdownText = $"Semua {trackable.Count} chapter sudah selesai di seluruh {playing.Count} akun! ({Chapters.Count} script)";
                }
                else
                {
                    ArmyStatusText = $"KURANG {missingChapters}/{trackable.Count} ch";
                    StatusBrush = _partialBrush;
                    string preview = string.Join(", ", trackable.Where(c => c.MissingPids.Count > 0).Take(3).Select(c => c.Entry.Name));
                    AccountBreakdownText = $"Selesai: {doneChapters}/{trackable.Count} ch • Kurang: {preview} • Klik 'Run Bertahap (Party)' agar semua selesai bersama.";
                }
                return;
            }
        }

        if (CanAlwaysRun)
        {
            ArmyStatusText = $"SIAP ({playing.Count} AKUN)";
            StatusBrush = _infoBrush;
            AccountBreakdownText = "Gunakan 'Run Semua' untuk menjalankan script ini di seluruh akun army.";
            MissingPids.AddRange(playing.Select(p => p.Pid));
            return;
        }

        List<string> doneNames = [];
        List<string> missingNames = [];
        foreach (ArmyMemberTelemetry m in playing)
        {
            bool complete = false;
            if (item.CheckSlot > 0)
            {
                complete = m.TrackedSlotValues.TryGetValue(item.CheckSlot, out int val) && val >= item.CheckValue;
            }
            else if (!string.IsNullOrWhiteSpace(item.CheckItemName))
            {
                complete = string.Equals(m.ClassName, item.CheckItemName, StringComparison.OrdinalIgnoreCase)
                    || m.OwnedKeyItems.Contains(item.CheckItemName, StringComparer.OrdinalIgnoreCase);
            }

            if (complete)
                doneNames.Add(m.Username);
            else
            {
                missingNames.Add(m.Username);
                MissingPids.Add(m.Pid);
            }
        }

        if (missingNames.Count == 0)
        {
            ArmyStatusText = $"SELESAI ({doneNames.Count}/{playing.Count})";
            StatusBrush = _doneBrush;
            AccountBreakdownText = $"Semua akun sudah selesai: {string.Join(", ", doneNames)}";
        }
        else
        {
            ArmyStatusText = $"KURANG {missingNames.Count}/{playing.Count}";
            StatusBrush = _partialBrush;
            string donePart = doneNames.Count > 0 ? $"Selesai: {string.Join(", ", doneNames)}  •  " : string.Empty;
            AccountBreakdownText = $"{donePart}Kurang: {string.Join(", ", missingNames)}";
        }
    }
}
