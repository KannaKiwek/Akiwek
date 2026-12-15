using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Newtonsoft.Json;
using Skua.Core.Interfaces;
using Skua.Core.Interfaces.ViewModels;
using Skua.Core.Messaging;
using Skua.Core.Models;
using Skua.Core.Models.GitHub;
using Skua.Core.Utils;
using Skua.Manager.Avalonia.Services;
using Skua.Shared.Avalonia.ViewModels;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Skua.Manager.Avalonia.ViewModels;

public sealed class SeasonalEventOption
{
    public string Id { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public int[] ActiveMonths { get; init; } = [];
    public string Folder { get; init; } = string.Empty;
    public string Highlights { get; init; } = string.Empty;
    public bool IsFriday13th { get; init; }
    public bool IsActiveNow { get; set; }
    public int ScriptCount { get; set; }
    public int UpdateCount { get; set; }

    public string DisplayLabel
    {
        get
        {
            string tag = IsActiveNow ? "[AKTIF]" : "[SEASON]";
            string upd = UpdateCount > 0 ? $" • {UpdateCount} baru/upd" : string.Empty;
            return $"{tag} {Name} ({ScriptCount} script{upd})";
        }
    }

    public override string ToString() => DisplayLabel;
}

public sealed partial class QuickScriptRowViewModel : ObservableObject
{
    public string Name { get; init; } = string.Empty;
    public string FileName { get; init; } = string.Empty;
    public string RelativePath { get; init; } = string.Empty;
    public string LocalFile { get; init; } = string.Empty;
    public string CategoryLabel { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public bool IsCoreLibrary { get; init; }
    public bool IsRunnable => !IsCoreLibrary;
    public ScriptInfo? RemoteInfo { get; init; }
    public int SortPriority { get; init; }

    [ObservableProperty]
    private string _badgeText = "SCRIPT";

    [ObservableProperty]
    private string _badgeBackground = "#263238";

    [ObservableProperty]
    private string _badgeForeground = "#CFD8DC";

    [ObservableProperty]
    private bool _needsSync;

    [ObservableProperty]
    private bool _isNew;

    [ObservableProperty]
    private bool _isOutdated;
}

internal sealed class RecentScriptUpdatesCache
{
    public DateTime CheckedUtc { get; set; } = DateTime.MinValue;
    public string LatestSha { get; set; } = string.Empty;
    public List<string> AddedPaths { get; set; } = [];
    public List<string> ModifiedPaths { get; set; } = [];
    public List<string> RecentCommits { get; set; } = [];
}

public partial class ScriptUpdaterViewModel : BotControlViewModelBase
{
    private static readonly Regex _csIncludeRegex = new(
        @"^\s*//\s*cs_include\s+([^\r\n]+)",
        RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.Compiled);

    private static readonly string _recentCachePath = Path.Combine(ClientFileSources.SkuaDIR, "recent_script_updates.json");

    private readonly IGetScriptsService _scriptsService;
    private readonly AccountManagerViewModel _accountManager;
    private readonly ArmyOperationsViewModel _armyOps;
    private readonly ArmyQueueViewModel _armyQueue;
    private readonly ISettingsService _settingsService;
    private readonly IDialogService _dialogService;
    private readonly IProgress<string> _progress;

    private readonly List<SeasonalEventOption> _allSeasonalEvents;
    private readonly List<QuickScriptRowViewModel> _allSeasonalScripts = [];
    private readonly List<QuickScriptRowViewModel> _allLatestScripts = [];
    private RecentScriptUpdatesCache _recentCache = new();
    private bool _initialLoaded;

    public ScriptUpdaterViewModel(
        IGetScriptsService scriptsService,
        AccountManagerViewModel accountManager,
        ArmyOperationsViewModel armyOps,
        ArmyQueueViewModel armyQueue,
        ISettingsService settingsService,
        IDialogService dialogService)
        : base("Seasons & Scripts")
    {
        _scriptsService = scriptsService;
        _accountManager = accountManager;
        _armyOps = armyOps;
        _armyQueue = armyQueue;
        _settingsService = settingsService;
        _dialogService = dialogService;
        _progress = new Progress<string>(p => Dispatcher.UIThread.Post(() => ProgressStatus = p));

        _allSeasonalEvents = BuildSeasonalCatalog();
        _selectedServer = _settingsService.Get("LastServer", "Artix");
        if (string.IsNullOrWhiteSpace(_selectedServer))
            _selectedServer = "Artix";

        LoadRecentCacheFromDisk();
        RefreshTargetSources();
        RebuildSeasonalEventDropdown();

        _armyOps.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ArmyOperationsViewModel.SelectedLeaderOption))
                OnPropertyChanged(nameof(SelectedLeaderOption));
        };

        StrongReferenceMessenger.Default.Register<ScriptUpdaterViewModel, UpdateScriptsMessage>(this, ReceiveUpdateScriptsMessage);
    }

    public string[] AvailableServers { get; } =
    [
        "Artix", "Yokai (SEA)", "Yorumi", "Gravelyn", "Twilly", "Twig", "Galanoth", "Alteon", "Safiria", "Swordhaven", "Sepulchure", "Espada", "Sir Ver"
    ];

    public string[] LatestCategories { get; } =
    [
        "Semua", "Seasonal", "Story", "Classes & Farm", "Ultras & Dailies", "Army", "Core Library"
    ];

    public ObservableCollection<string> TargetSources { get; } = [];
    public ObservableCollection<string> LeaderOptions => _armyOps.LeaderOptions;
    public ObservableCollection<SeasonalEventOption> FilteredSeasonalEvents { get; } = [];
    public ObservableCollection<QuickScriptRowViewModel> FilteredSeasonalScripts { get; } = [];
    public ObservableCollection<QuickScriptRowViewModel> FilteredLatestScripts { get; } = [];

    [ObservableProperty]
    private string _status = "Siap cek & mainkan script terbaru.";

    [ObservableProperty]
    private string? _progressStatus;

    [ObservableProperty]
    private string _updateSummaryBadge = "Memuat daftar script...";

    [ObservableProperty]
    private string _actionStatusText = "Pilih script Season / Update di bawah lalu klik Play (otomatis sync jika belum ada).";

    [ObservableProperty]
    private string _recentCommitSummary = "Memuat info commit terbaru auqw/Scripts...";

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private int _selectedSubTabIndex;

    [ObservableProperty]
    private string _selectedTargetSource = "Checked Accounts (Tab Accounts)";

    [ObservableProperty]
    private string _selectedServer = "Artix";

    [ObservableProperty]
    private bool _useTabbedHost = true;

    [ObservableProperty]
    private bool _autoPartyAndCarry = true;

    [ObservableProperty]
    private bool _onlyActiveMonthSeasons = true;

    [ObservableProperty]
    private SeasonalEventOption? _selectedSeasonalEvent;

    [ObservableProperty]
    private string _seasonalSearchText = string.Empty;

    [ObservableProperty]
    private string _latestCategoryFilter = "Semua";

    [ObservableProperty]
    private string _latestSearchText = string.Empty;

    public string SelectedEventHighlights => SelectedSeasonalEvent?.Highlights ?? string.Empty;

    public string SelectedLeaderOption
    {
        get => _armyOps.SelectedLeaderOption;
        set
        {
            if (!string.Equals(_armyOps.SelectedLeaderOption, value, StringComparison.Ordinal))
            {
                _armyOps.SelectedLeaderOption = value;
                OnPropertyChanged();
                ActionStatusText = _armyOps.MissionStatusText;
            }
        }
    }

    public bool PrivatePartyRoomEnabled
    {
        get => _armyOps.PrivatePartyRoomEnabled;
        set
        {
            if (_armyOps.PrivatePartyRoomEnabled != value)
            {
                _armyOps.PrivatePartyRoomEnabled = value;
                OnPropertyChanged();
            }
        }
    }

    public int PrivatePartyRoomNumber
    {
        get => _armyOps.PrivatePartyRoomNumber;
        set
        {
            if (_armyOps.PrivatePartyRoomNumber != value)
            {
                _armyOps.PrivatePartyRoomNumber = value;
                OnPropertyChanged();
            }
        }
    }

    public bool AutoClassEnhanceBeforeQuest
    {
        get => _armyOps.AutoClassEnhanceBeforeQuest;
        set
        {
            if (_armyOps.AutoClassEnhanceBeforeQuest != value)
            {
                _armyOps.AutoClassEnhanceBeforeQuest = value;
                OnPropertyChanged();
            }
        }
    }

    public bool PartySynergyClassesEnabled
    {
        get => _armyOps.PartySynergyClassesEnabled;
        set
        {
            if (_armyOps.PartySynergyClassesEnabled != value)
            {
                _armyOps.PartySynergyClassesEnabled = value;
                OnPropertyChanged();
            }
        }
    }

    public bool FollowLeaderWhenIdle
    {
        get => _armyOps.FollowLeaderWhenIdle;
        set
        {
            if (_armyOps.FollowLeaderWhenIdle != value)
            {
                _armyOps.FollowLeaderWhenIdle = value;
                OnPropertyChanged();
            }
        }
    }

    public bool PartyAntiLagEnabled
    {
        get => _armyOps.PartyAntiLagEnabled;
        set
        {
            if (_armyOps.PartyAntiLagEnabled != value)
            {
                _armyOps.PartyAntiLagEnabled = value;
                OnPropertyChanged();
            }
        }
    }

    public bool PartyAutoBoostsEnabled
    {
        get => _armyOps.PartyAutoBoostsEnabled;
        set
        {
            if (_armyOps.PartyAutoBoostsEnabled != value)
            {
                _armyOps.PartyAutoBoostsEnabled = value;
                OnPropertyChanged();
            }
        }
    }

    [RelayCommand]
    private void RandomizePartyRoom()
    {
        _armyOps.RandomizePartyRoom();
        OnPropertyChanged(nameof(PrivatePartyRoomNumber));
        ActionStatusText = $"Private Party Room diganti ke #{PrivatePartyRoomNumber}.";
    }

    [RelayCommand]
    private void InvitePartyNow() { _armyOps.InviteAllPartyNow(); ActionStatusText = _armyOps.MissionStatusText; }

    [RelayCommand]
    private void GatherLeaderNow() { _armyOps.GatherToLeaderNow(); ActionStatusText = _armyOps.MissionStatusText; }

    [RelayCommand]
    private void EnhancePartyNow() { _armyOps.SmartEnhanceAllNow(); ActionStatusText = _armyOps.MissionStatusText; }

    [RelayCommand]
    private void ParkSafeRoomNow() { _armyOps.ParkYulgarPrivateNow(); ActionStatusText = _armyOps.MissionStatusText; }

    partial void OnOnlyActiveMonthSeasonsChanged(bool value) => RebuildSeasonalEventDropdown();

    partial void OnSelectedSeasonalEventChanged(SeasonalEventOption? value)
    {
        OnPropertyChanged(nameof(SelectedEventHighlights));
        RebuildSeasonalScriptsList();
    }

    partial void OnSeasonalSearchTextChanged(string value) => ApplySeasonalFilter();
    partial void OnLatestCategoryFilterChanged(string value) => ApplyLatestFilter();
    partial void OnLatestSearchTextChanged(string value) => ApplyLatestFilter();

    protected override void OnActivated()
    {
        base.OnActivated();
        RefreshTargetSources();
        OnPropertyChanged(nameof(SelectedLeaderOption));
        OnPropertyChanged(nameof(PrivatePartyRoomEnabled));
        OnPropertyChanged(nameof(PrivatePartyRoomNumber));
        OnPropertyChanged(nameof(AutoClassEnhanceBeforeQuest));
        OnPropertyChanged(nameof(PartySynergyClassesEnabled));
        OnPropertyChanged(nameof(FollowLeaderWhenIdle));
        OnPropertyChanged(nameof(PartyAntiLagEnabled));
        OnPropertyChanged(nameof(PartyAutoBoostsEnabled));
        if (!_initialLoaded)
        {
            _initialLoaded = true;
            _ = LoadHubDataAsync(forceRemoteRefresh: false, CancellationToken.None);
        }
    }

    // Keep UpdateScriptsMessage registered even when user switches tabs (Tray menu relies on it).
    protected override void OnDeactivated()
    {
        base.OnDeactivated();
    }

    private async void ReceiveUpdateScriptsMessage(ScriptUpdaterViewModel recipient, UpdateScriptsMessage message)
    {
        if (message.Reset)
        {
            await recipient.ResetScripts(default);
            return;
        }

        await recipient.UpdateScripts(default);
    }

    [RelayCommand]
    public void RefreshTargetSources()
    {
        string prev = SelectedTargetSource;
        TargetSources.Clear();
        TargetSources.Add("Checked Accounts (Tab Accounts)");
        TargetSources.Add("Live In-Game Tabs");
        TargetSources.Add("All Managed Accounts");

        foreach (IGroupItemViewModel g in _accountManager.Groups)
        {
            if (!string.IsNullOrWhiteSpace(g.Name))
                TargetSources.Add($"Group: {g.Name}");
        }

        foreach (IAccountItemViewModel acc in _accountManager.Accounts)
        {
            if (!string.IsNullOrWhiteSpace(acc.Username))
                TargetSources.Add($"Solo: {acc.Username}");
        }

        SelectedTargetSource = TargetSources.Contains(prev) ? prev : TargetSources[0];
        _armyOps.RefreshLeaderOptions();
        OnPropertyChanged(nameof(SelectedLeaderOption));
    }

    [RelayCommand]
    public async Task CheckUpdates(CancellationToken token)
    {
        if (IsBusy) return;
        await LoadHubDataAsync(forceRemoteRefresh: true, token);
    }

    [RelayCommand]
    public async Task ResetScripts(CancellationToken token)
    {
        if (IsBusy) return;
        IsBusy = true;
        Status = "Mereset folder Scripts...";
        try
        {
            string skuaPath = ClientFileSources.SkuaScriptsDIR;

            int retries = 5;
            while (retries > 0)
            {
                try
                {
                    if (Directory.Exists(skuaPath))
                        Directory.Delete(skuaPath, true);
                    break;
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    retries--;
                    if (retries == 0) throw;

                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                    await Task.Delay(300, token);
                }
            }

            if (!Directory.Exists(skuaPath))
                Directory.CreateDirectory(skuaPath);

            if (File.Exists(ClientFileSources.SkuaScriptsCommitFile))
                File.Delete(ClientFileSources.SkuaScriptsCommitFile);

            await UpdateScriptsCore(token);
        }
        catch (Exception ex)
        {
            Status = $"Error reset scripts: {ex.Message}";
            IsBusy = false;
        }
    }

    [RelayCommand]
    public async Task UpdateScripts(CancellationToken token)
    {
        if (IsBusy) return;
        IsBusy = true;
        Status = "Mengunduh update script & QuestData...";
        try
        {
            await UpdateScriptsCore(token);
        }
        catch (Exception ex)
        {
            Status = $"Error update scripts: {ex.Message}";
            IsBusy = false;
        }
    }

    private async Task UpdateScriptsCore(CancellationToken token)
    {
        try
        {
            await _scriptsService.RefreshScriptsAsync(_progress, token);
            await RefreshRecentGitHubCommitsAsync(force: true, token);

            // Snapshot newly added & outdated scripts before downloading so they remain highlighted in the UI
            List<ScriptInfo> snapshot = _scriptsService.Scripts.ToList();
            MergeLocalDiffIntoRecentCache(snapshot);
            SaveRecentCacheToDisk();

            int count = await Task.Run(async () =>
                await _scriptsService.DownloadAllWhereAsync(s => !s.Downloaded || s.Outdated, _progress, token), token);

            ProgressStatus = "Memperbarui QuestData.json & AdvancedSkills.json...";
            await _scriptsService.UpdateQuestDataFile();
            await _scriptsService.UpdateSkillSetsFile();
            await _scriptsService.UpdateJunkItemsFile();

            if (!string.IsNullOrWhiteSpace(_recentCache.LatestSha))
            {
                try
                {
                    Directory.CreateDirectory(ClientFileSources.SkuaDIR);
                    await File.WriteAllTextAsync(ClientFileSources.SkuaScriptsCommitFile, _recentCache.LatestSha, token);
                }
                catch { }
            }

            ProgressStatus = $"Selesai! {count} script diunduh + data diperbarui.";
            Status = count > 0
                ? $"Update selesai ({count} script diperbarui + QuestData/Skills sinkron)."
                : "Semua script sudah paling baru (up to date).";
            ActionStatusText = Status;

            RebuildAllListsFromCatalog();
        }
        catch (OperationCanceledException)
        {
            ProgressStatus = "Update dibatalkan.";
            Status = "Update dibatalkan.";
        }
        catch (Exception ex)
        {
            ProgressStatus = "Terjadi error.";
            Status = $"Error: {ex.Message}";
        }
        finally
        {
            await Task.Delay(700);
            IsBusy = false;
            ProgressStatus = null;
        }
    }

    [RelayCommand]
    public async Task PlaySeasonalParty(CancellationToken token)
    {
        if (SelectedSeasonalEvent == null)
        {
            ActionStatusText = "Pilih event seasonal terlebih dahulu.";
            return;
        }

        if (IsBusy)
            return;

        IsBusy = true;
        try
        {
            SeasonalEventOption ev = SelectedSeasonalEvent;
            ActionStatusText = $"Menyiapkan script terbaru untuk {ev.Name}...";
            ProgressStatus = $"Sync script {ev.Name} & Core library...";

            await EnsureFolderAndCoreReadyAsync(ev.Folder, token);
            RebuildAllListsFromCatalog();

            bool liveOnly = string.Equals(SelectedTargetSource, "Live In-Game Tabs", StringComparison.Ordinal);
            List<IAccountItemViewModel> accounts = liveOnly ? [] : ResolveSelectedAccounts();

            ProgressStatus = $"Menjalankan Party Bertahap {ev.Name}...";
            string result = await _armyOps.LaunchFromScriptsHubAsync(
                title: $"Season {ev.Name}",
                fullScriptPath: null,
                seasonalFolderPath: ev.Folder,
                targetAccounts: accounts,
                targetLiveTabsOnly: liveOnly,
                server: SelectedServer,
                useTabbedHost: UseTabbedHost,
                autoPartyAndCarry: AutoPartyAndCarry,
                ct: token);

            ActionStatusText = result;
        }
        catch (Exception ex)
        {
            ActionStatusText = $"Gagal menjalankan seasonal party: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
            ProgressStatus = null;
        }
    }

    [RelayCommand]
    public async Task PlayScript(QuickScriptRowViewModel? row)
    {
        if (row == null || !row.IsRunnable || IsBusy)
            return;

        IsBusy = true;
        try
        {
            ActionStatusText = $"Menyiapkan {row.Name} (auto-sync dependensi)...";
            ProgressStatus = $"Sync {row.FileName} & Core dependencies...";

            await EnsureScriptAndDependenciesReadyAsync(row, CancellationToken.None);
            RebuildAllListsFromCatalog();

            if (!File.Exists(row.LocalFile))
            {
                ActionStatusText = $"Gagal mengunduh file script: {row.RelativePath}";
                return;
            }

            bool liveOnly = string.Equals(SelectedTargetSource, "Live In-Game Tabs", StringComparison.Ordinal);
            List<IAccountItemViewModel> accounts = liveOnly ? [] : ResolveSelectedAccounts();

            ProgressStatus = $"Menjalankan {row.Name}...";
            string result = await _armyOps.LaunchFromScriptsHubAsync(
                title: row.Name,
                fullScriptPath: row.LocalFile,
                seasonalFolderPath: null,
                targetAccounts: accounts,
                targetLiveTabsOnly: liveOnly,
                server: SelectedServer,
                useTabbedHost: UseTabbedHost,
                autoPartyAndCarry: AutoPartyAndCarry,
                ct: CancellationToken.None);

            ActionStatusText = result;
        }
        catch (Exception ex)
        {
            ActionStatusText = $"Gagal menjalankan {row.Name}: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
            ProgressStatus = null;
        }
    }

    [RelayCommand]
    public async Task QueueScript(QuickScriptRowViewModel? row)
    {
        if (row == null || !row.IsRunnable || IsBusy)
            return;

        IsBusy = true;
        try
        {
            ProgressStatus = $"Menyiapkan {row.FileName} untuk Army Queue...";
            await EnsureScriptAndDependenciesReadyAsync(row, CancellationToken.None);
            RebuildAllListsFromCatalog();

            if (!File.Exists(row.LocalFile))
            {
                ActionStatusText = $"File tidak ditemukan setelah sync: {row.RelativePath}";
                return;
            }

            if (_armyQueue.HasPendingScriptTarget)
            {
                StrongReferenceMessenger.Default.Send(new LoadScriptMessage(row.LocalFile), (int)MessageChannels.ScriptStatus);
                ActionStatusText = $"'{row.FileName}' dipasang ke target Army Queue!";
                return;
            }

            ArmyQueueStepViewModel? step = _armyQueue.SelectedStep;
            if (step == null || step.HasStepScript)
            {
                _armyQueue.AddStepDirect(row.Name);
                step = _armyQueue.SelectedStep;
            }

            if (step != null)
            {
                step.StepScriptPath = row.LocalFile;
                if (step.Members.Count == 0)
                {
                    foreach (IAccountItemViewModel acc in ResolveSelectedAccounts())
                    {
                        step.Members.Add(new ArmyQueueMemberViewModel(acc.Username, acc.DisplayOrUsername));
                    }
                }
                ActionStatusText = $"'{row.FileName}' ditambahkan ke Army Queue ({step.Name}, {step.Members.Count} akun)!";
            }
        }
        catch (Exception ex)
        {
            ActionStatusText = $"Gagal tambah ke Army Queue: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
            ProgressStatus = null;
        }
    }

    [RelayCommand]
    public async Task SyncSingleScript(QuickScriptRowViewModel? row)
    {
        if (row == null || row.RemoteInfo == null || IsBusy)
            return;

        IsBusy = true;
        try
        {
            ProgressStatus = $"Mengunduh {row.FileName}...";
            await _scriptsService.DownloadScriptAsync(row.RemoteInfo, CancellationToken.None);
            ActionStatusText = $"'{row.FileName}' berhasil disinkronkan.";
            RebuildAllListsFromCatalog();
        }
        catch (Exception ex)
        {
            ActionStatusText = $"Gagal sync {row.FileName}: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
            ProgressStatus = null;
        }
    }

    [RelayCommand]
    public async Task SetAsAccountScript(QuickScriptRowViewModel? row)
    {
        if (row == null || !row.IsRunnable || IsBusy)
            return;

        IsBusy = true;
        try
        {
            await EnsureScriptAndDependenciesReadyAsync(row, CancellationToken.None);
            RebuildAllListsFromCatalog();
            if (File.Exists(row.LocalFile))
            {
                _accountManager.ScriptPath = row.LocalFile;
                _accountManager.StartWithScript = true;
                ActionStatusText = $"'{row.FileName}' dipasang sebagai Auto-Start Script di tab Accounts!";
            }
        }
        catch (Exception ex)
        {
            ActionStatusText = $"Gagal set script: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
            ProgressStatus = null;
        }
    }

    [RelayCommand]
    private void StopActiveScripts()
    {
        ArmyLiveIpcHelper.SendBroadcastCommand("StopScript");
        ActionStatusText = "Perintah StopScript dikirim ke semua tab aktif.";
    }

    private async Task LoadHubDataAsync(bool forceRemoteRefresh, CancellationToken token)
    {
        IsBusy = true;
        try
        {
            Status = forceRemoteRefresh ? "Mengecek update dari auqw/Scripts..." : "Memuat katalog Season & Script...";
            if (forceRemoteRefresh)
                await _scriptsService.RefreshScriptsAsync(_progress, token);
            else
                await _scriptsService.GetScriptsAsync(_progress, token);

            await RefreshRecentGitHubCommitsAsync(force: forceRemoteRefresh, token);

            List<ScriptInfo> all = _scriptsService.Scripts.ToList();
            int missing = all.Count(s => !s.Downloaded);
            int outdated = all.Count(s => s.Outdated);
            int totalUpdates = missing + outdated;

            if (totalUpdates > 0)
            {
                Status = $"{totalUpdates} update script tersedia ({missing} baru, {outdated} diperbarui).";
                UpdateSummaryBadge = $"{missing} Baru • {outdated} Update";
            }
            else
            {
                Status = $"Semua {all.Count} script sudah terbaru (up to date).";
                UpdateSummaryBadge = "Up to Date";
            }

            RebuildAllListsFromCatalog();
        }
        catch (Exception ex)
        {
            Status = $"Gagal memuat katalog script: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
            ProgressStatus = null;
        }
    }

    private async Task RefreshRecentGitHubCommitsAsync(bool force, CancellationToken token)
    {
        if (!force && (DateTime.UtcNow - _recentCache.CheckedUtc) < TimeSpan.FromMinutes(20) &&
            (_recentCache.AddedPaths.Count > 0 || _recentCache.ModifiedPaths.Count > 0))
        {
            UpdateRecentCommitSummaryText();
            return;
        }

        try
        {
            string commitsUrl = "https://api.github.com/repos/auqw/Scripts/commits?sha=Skua&per_page=15";
            using HttpResponseMessage commitsResp = await HttpClients.MakeGitHubApiRequestAsync(commitsUrl);
            if (!commitsResp.IsSuccessStatusCode)
            {
                UpdateRecentCommitSummaryText();
                return;
            }

            string commitsJson = await commitsResp.Content.ReadAsStringAsync(token);
            List<GitHubCommitEntry>? commits = JsonConvert.DeserializeObject<List<GitHubCommitEntry>>(commitsJson);
            if (commits == null || commits.Count == 0)
                return;

            string headSha = commits[0].Sha ?? string.Empty;
            string baseSha = commits[^1].Sha ?? string.Empty;

            _recentCache.LatestSha = headSha;
            _recentCache.CheckedUtc = DateTime.UtcNow;
            _recentCache.RecentCommits = commits
                .Where(c => !string.IsNullOrWhiteSpace(c.Commit?.Message) &&
                            !c.Commit!.Message!.StartsWith("Automatic commit", StringComparison.OrdinalIgnoreCase))
                .Take(5)
                .Select(c =>
                {
                    string firstLine = (c.Commit?.Message ?? string.Empty).Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? string.Empty;
                    string dateStr = c.Commit?.Committer?.Date?.ToLocalTime().ToString("dd MMM") ?? "";
                    return string.IsNullOrEmpty(dateStr) ? firstLine : $"[{dateStr}] {firstLine}";
                })
                .ToList();

            if (!string.IsNullOrWhiteSpace(baseSha) && !string.IsNullOrWhiteSpace(headSha) &&
                !string.Equals(baseSha, headSha, StringComparison.OrdinalIgnoreCase))
            {
                string compareUrl = $"https://api.github.com/repos/auqw/Scripts/compare/{baseSha}...{headSha}";
                using HttpResponseMessage cmpResp = await HttpClients.MakeGitHubApiRequestAsync(compareUrl);
                if (cmpResp.IsSuccessStatusCode)
                {
                    string cmpJson = await cmpResp.Content.ReadAsStringAsync(token);
                    GitHubCompare? cmp = JsonConvert.DeserializeObject<GitHubCompare>(cmpJson);
                    if (cmp?.Files != null)
                    {
                        HashSet<string> added = new(_recentCache.AddedPaths, StringComparer.OrdinalIgnoreCase);
                        HashSet<string> modified = new(_recentCache.ModifiedPaths, StringComparer.OrdinalIgnoreCase);
                        foreach (GitHubFile f in cmp.Files)
                        {
                            if (string.IsNullOrWhiteSpace(f.FileName) || !f.FileName.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
                                continue;
                            string norm = NormalizeRelPath(f.FileName);
                            if (string.Equals(f.Status, "added", StringComparison.OrdinalIgnoreCase))
                                added.Add(norm);
                            else if (!string.Equals(f.Status, "removed", StringComparison.OrdinalIgnoreCase))
                                modified.Add(norm);
                        }
                        _recentCache.AddedPaths = added.Take(60).ToList();
                        _recentCache.ModifiedPaths = modified.Take(60).ToList();
                    }
                }
            }

            SaveRecentCacheToDisk();
            UpdateRecentCommitSummaryText();
        }
        catch
        {
            UpdateRecentCommitSummaryText();
        }
    }

    private void UpdateRecentCommitSummaryText()
    {
        if (_recentCache.RecentCommits.Count > 0)
        {
            RecentCommitSummary = "Rilis terakhir: " + string.Join("  •  ", _recentCache.RecentCommits.Take(3));
        }
        else
        {
            RecentCommitSummary = "Menampilkan script baru & update berdasarkan katalog lokal/remote.";
        }
    }

    private void MergeLocalDiffIntoRecentCache(List<ScriptInfo> scripts)
    {
        HashSet<string> added = new(_recentCache.AddedPaths, StringComparer.OrdinalIgnoreCase);
        HashSet<string> modified = new(_recentCache.ModifiedPaths, StringComparer.OrdinalIgnoreCase);

        foreach (ScriptInfo s in scripts)
        {
            string norm = NormalizeRelPath(s.FilePath);
            if (!s.Downloaded)
                added.Add(norm);
            else if (s.Outdated)
                modified.Add(norm);
        }

        _recentCache.AddedPaths = added.Take(80).ToList();
        _recentCache.ModifiedPaths = modified.Take(80).ToList();
    }

    private async Task EnsureFolderAndCoreReadyAsync(string relativeFolder, CancellationToken token)
    {
        if (_scriptsService.Scripts.Count == 0)
            await _scriptsService.GetScriptsAsync(_progress, token);

        string folderPrefix = NormalizeRelPath(relativeFolder).TrimEnd('/') + "/";
        List<ScriptInfo> needed = _scriptsService.Scripts
            .Where(s =>
            {
                string norm = NormalizeRelPath(s.FilePath);
                bool inFolder = norm.StartsWith(folderPrefix, StringComparison.OrdinalIgnoreCase);
                bool isCore = Path.GetFileName(norm).StartsWith("Core", StringComparison.OrdinalIgnoreCase);
                return (inFolder || isCore) && (!s.Downloaded || s.Outdated);
            })
            .ToList();

        foreach (ScriptInfo s in needed)
        {
            token.ThrowIfCancellationRequested();
            ProgressStatus = $"Sync {s.FileName}...";
            await _scriptsService.DownloadScriptAsync(s, token);
        }

        if (!File.Exists(ClientFileSources.SkuaQuestsFile))
            await _scriptsService.UpdateQuestDataFile();
    }

    private async Task EnsureScriptAndDependenciesReadyAsync(QuickScriptRowViewModel row, CancellationToken token)
    {
        if (_scriptsService.Scripts.Count == 0)
            await _scriptsService.GetScriptsAsync(_progress, token);

        // 1. Download target script itself if missing or outdated
        if (row.RemoteInfo != null && (!row.RemoteInfo.Downloaded || row.RemoteInfo.Outdated))
        {
            ProgressStatus = $"Mengunduh {row.FileName}...";
            await _scriptsService.DownloadScriptAsync(row.RemoteInfo, token);
        }

        // 2. Sync any outdated Core*.cs files (CoreBots.cs, CoreStory.cs, CoreFrostvale.cs, etc.)
        List<ScriptInfo> outdatedCores = _scriptsService.Scripts
            .Where(s => (!s.Downloaded || s.Outdated) &&
                        Path.GetFileName(s.FilePath).StartsWith("Core", StringComparison.OrdinalIgnoreCase))
            .ToList();

        foreach (ScriptInfo core in outdatedCores)
        {
            token.ThrowIfCancellationRequested();
            ProgressStatus = $"Sync core library {core.FileName}...";
            await _scriptsService.DownloadScriptAsync(core, token);
        }

        // 3. Follow //cs_include directives recursively up to depth 3 so zero compile errors happen
        if (File.Exists(row.LocalFile))
        {
            Dictionary<string, ScriptInfo> byPath = _scriptsService.Scripts
                .GroupBy(s => NormalizeRelPath(s.FilePath), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

            HashSet<string> visited = new(StringComparer.OrdinalIgnoreCase) { NormalizeRelPath(row.RelativePath) };
            Queue<(string LocalPath, int Depth)> queue = new();
            queue.Enqueue((row.LocalFile, 0));

            while (queue.Count > 0)
            {
                var (currentFile, depth) = queue.Dequeue();
                if (depth >= 3 || !File.Exists(currentFile))
                    continue;

                string content;
                try { content = await File.ReadAllTextAsync(currentFile, token); }
                catch { continue; }

                foreach (Match m in _csIncludeRegex.Matches(content))
                {
                    string rawInc = m.Groups[1].Value.Trim().Replace('\\', '/');
                    if (rawInc.StartsWith("Scripts/", StringComparison.OrdinalIgnoreCase))
                        rawInc = rawInc["Scripts/".Length..];
                    rawInc = rawInc.TrimStart('/');

                    if (!visited.Add(rawInc))
                        continue;

                    if (byPath.TryGetValue(rawInc, out ScriptInfo? incInfo))
                    {
                        if (!incInfo.Downloaded || incInfo.Outdated)
                        {
                            ProgressStatus = $"Sync dependensi {incInfo.FileName}...";
                            await _scriptsService.DownloadScriptAsync(incInfo, token);
                        }
                        if (File.Exists(incInfo.LocalFile))
                            queue.Enqueue((incInfo.LocalFile, depth + 1));
                    }
                }
            }
        }

        // 4. Ensure QuestData.json exists
        if (!File.Exists(ClientFileSources.SkuaQuestsFile))
        {
            ProgressStatus = "Mengunduh QuestData.json...";
            await _scriptsService.UpdateQuestDataFile();
        }
    }

    private void RebuildAllListsFromCatalog()
    {
        List<ScriptInfo> allRemote = _scriptsService.Scripts.ToList();
        HashSet<string> recentAdded = new(_recentCache.AddedPaths, StringComparer.OrdinalIgnoreCase);
        HashSet<string> recentModified = new(_recentCache.ModifiedPaths, StringComparer.OrdinalIgnoreCase);

        int missing = allRemote.Count(s => !s.Downloaded);
        int outdated = allRemote.Count(s => s.Outdated);
        UpdateSummaryBadge = (missing + outdated) > 0
            ? $"{missing} Baru • {outdated} Update"
            : "Up to Date";

        // Update counts on each seasonal event
        foreach (SeasonalEventOption ev in _allSeasonalEvents)
        {
            string prefix = NormalizeRelPath(ev.Folder).TrimEnd('/') + "/";
            var matches = allRemote.Where(s => NormalizeRelPath(s.FilePath).StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToList();
            ev.ScriptCount = matches.Count(s => !IsCoreLibraryFile(s.FileName));
            ev.UpdateCount = matches.Count(s =>
                !s.Downloaded || s.Outdated ||
                recentAdded.Contains(NormalizeRelPath(s.FilePath)) ||
                recentModified.Contains(NormalizeRelPath(s.FilePath)));
        }

        // Rebuild latest updates list
        _allLatestScripts.Clear();
        DateTime recentCutoff = DateTime.UtcNow.AddDays(-21);

        foreach (ScriptInfo s in allRemote)
        {
            string norm = NormalizeRelPath(s.FilePath);
            bool isNotDownloaded = !s.Downloaded;
            bool isOutdated = s.Outdated;
            bool isRecentAdd = recentAdded.Contains(norm);
            bool isRecentMod = recentModified.Contains(norm);
            bool isRecentDate = s.CreationDate.HasValue && s.CreationDate.Value.ToUniversalTime() >= recentCutoff;

            if (!isNotDownloaded && !isOutdated && !isRecentAdd && !isRecentMod && !isRecentDate)
                continue;

            _allLatestScripts.Add(BuildRow(s, isNotDownloaded || isRecentAdd || isRecentDate, isOutdated || isRecentMod, isNotDownloaded || isOutdated));
        }

        // If nothing detected at all (e.g. brand new install offline), show newest by CreationDate
        if (_allLatestScripts.Count == 0 && allRemote.Count > 0)
        {
            foreach (ScriptInfo s in allRemote
                         .Where(x => !IsCoreLibraryFile(x.FileName))
                         .OrderByDescending(x => x.CreationDate ?? DateTime.MinValue)
                         .Take(30))
            {
                _allLatestScripts.Add(BuildRow(s, isNew: false, isOutdated: false, needsSync: !s.Downloaded || s.Outdated));
            }
        }

        Dispatcher.UIThread.Post(() =>
        {
            RebuildSeasonalEventDropdown();
            RebuildSeasonalScriptsList();
            ApplyLatestFilter();
        });
    }

    private void RebuildSeasonalEventDropdown()
    {
        DateTime aqwNow = GetAqwServerNow();
        bool hasFri13 = Enumerable.Range(1, DateTime.DaysInMonth(aqwNow.Year, aqwNow.Month))
            .Any(d => d == 13 && new DateTime(aqwNow.Year, aqwNow.Month, d).DayOfWeek == DayOfWeek.Friday);

        foreach (SeasonalEventOption ev in _allSeasonalEvents)
        {
            ev.IsActiveNow = ev.IsFriday13th
                ? hasFri13
                : ev.ActiveMonths.Contains(aqwNow.Month);
        }

        string? prevId = SelectedSeasonalEvent?.Id;
        FilteredSeasonalEvents.Clear();

        IEnumerable<SeasonalEventOption> source = OnlyActiveMonthSeasons
            ? _allSeasonalEvents.Where(e => e.IsActiveNow)
            : _allSeasonalEvents;

        List<SeasonalEventOption> ordered = source
            .OrderByDescending(e => e.IsActiveNow)
            .ThenByDescending(e => e.UpdateCount)
            .ThenBy(e => e.Name)
            .ToList();

        foreach (SeasonalEventOption ev in ordered)
            FilteredSeasonalEvents.Add(ev);

        SelectedSeasonalEvent = FilteredSeasonalEvents.FirstOrDefault(e => e.Id == prevId)
                                ?? FilteredSeasonalEvents.FirstOrDefault();
    }

    private void RebuildSeasonalScriptsList()
    {
        _allSeasonalScripts.Clear();
        if (SelectedSeasonalEvent == null)
        {
            FilteredSeasonalScripts.Clear();
            return;
        }

        string prefix = NormalizeRelPath(SelectedSeasonalEvent.Folder).TrimEnd('/') + "/";
        HashSet<string> recentAdded = new(_recentCache.AddedPaths, StringComparer.OrdinalIgnoreCase);
        HashSet<string> recentModified = new(_recentCache.ModifiedPaths, StringComparer.OrdinalIgnoreCase);
        DateTime recentCutoff = DateTime.UtcNow.AddDays(-21);

        List<ScriptInfo> matching = _scriptsService.Scripts
            .Where(s => NormalizeRelPath(s.FilePath).StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            .ToList();

        HashSet<string> seenPaths = new(StringComparer.OrdinalIgnoreCase);
        foreach (ScriptInfo s in matching)
        {
            string norm = NormalizeRelPath(s.FilePath);
            seenPaths.Add(norm);
            bool isNew = !s.Downloaded || recentAdded.Contains(norm) || (s.CreationDate.HasValue && s.CreationDate.Value.ToUniversalTime() >= recentCutoff);
            bool isUpd = s.Outdated || recentModified.Contains(norm);
            _allSeasonalScripts.Add(BuildRow(s, isNew, isUpd, !s.Downloaded || s.Outdated));
        }

        // Also include any local .cs files in that seasonal folder not yet in scripts.json
        string localDir = Path.Combine(ClientFileSources.SkuaScriptsDIR, SelectedSeasonalEvent.Folder);
        if (Directory.Exists(localDir))
        {
            foreach (string file in Directory.EnumerateFiles(localDir, "*.cs", SearchOption.AllDirectories))
            {
                string rel = NormalizeRelPath(Path.GetRelativePath(ClientFileSources.SkuaScriptsDIR, file));
                if (!seenPaths.Add(rel))
                    continue;
                string fn = Path.GetFileName(file);
                bool isCore = IsCoreLibraryFile(fn);
                _allSeasonalScripts.Add(new QuickScriptRowViewModel
                {
                    Name = Path.GetFileNameWithoutExtension(fn),
                    FileName = fn,
                    RelativePath = rel,
                    LocalFile = file,
                    CategoryLabel = "Seasonal",
                    Description = rel,
                    IsCoreLibrary = isCore,
                    BadgeText = isCore ? "CORE LIB" : (rel.Contains("/Story/", StringComparison.OrdinalIgnoreCase) ? "STORY" : "SEASON"),
                    BadgeBackground = isCore ? "#37474F" : "#1E3A5F",
                    BadgeForeground = isCore ? "#B0BEC5" : "#90CAF9",
                    SortPriority = isCore ? 90 : 40
                });
            }
        }

        ApplySeasonalFilter();
    }

    private void ApplySeasonalFilter()
    {
        string q = (SeasonalSearchText ?? string.Empty).Trim();
        IEnumerable<QuickScriptRowViewModel> rows = _allSeasonalScripts
            .Where(r => !r.IsCoreLibrary || !string.IsNullOrEmpty(q));

        if (!string.IsNullOrWhiteSpace(q))
        {
            rows = rows.Where(r =>
                r.Name.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                r.RelativePath.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                r.Description.Contains(q, StringComparison.OrdinalIgnoreCase));
        }

        FilteredSeasonalScripts.Clear();
        foreach (QuickScriptRowViewModel r in rows.OrderBy(r => r.SortPriority).ThenBy(r => r.RelativePath, StringComparer.OrdinalIgnoreCase))
            FilteredSeasonalScripts.Add(r);
    }

    private void ApplyLatestFilter()
    {
        string cat = LatestCategoryFilter ?? "Semua";
        string q = (LatestSearchText ?? string.Empty).Trim();

        IEnumerable<QuickScriptRowViewModel> rows = _allLatestScripts;
        if (!string.Equals(cat, "Semua", StringComparison.OrdinalIgnoreCase))
        {
            rows = rows.Where(r => string.Equals(r.CategoryLabel, cat, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(q))
        {
            rows = rows.Where(r =>
                r.Name.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                r.RelativePath.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                r.Description.Contains(q, StringComparison.OrdinalIgnoreCase));
        }

        FilteredLatestScripts.Clear();
        foreach (QuickScriptRowViewModel r in rows
                     .OrderBy(r => r.SortPriority)
                     .ThenBy(r => r.IsCoreLibrary)
                     .ThenBy(r => r.RelativePath, StringComparer.OrdinalIgnoreCase))
        {
            FilteredLatestScripts.Add(r);
        }
    }

    private static QuickScriptRowViewModel BuildRow(ScriptInfo s, bool isNew, bool isOutdated, bool needsSync)
    {
        string norm = NormalizeRelPath(s.FilePath);
        bool isCore = IsCoreLibraryFile(s.FileName);
        string category = ClassifyCategory(norm, isCore);

        string badge;
        string bg;
        string fg;
        int priority;

        if (isCore)
        {
            badge = needsSync ? "CORE UPD" : "CORE LIB";
            bg = needsSync ? "#4E342E" : "#263238";
            fg = needsSync ? "#FFCC80" : "#B0BEC5";
            priority = needsSync ? 55 : 95;
        }
        else if (isNew)
        {
            badge = !s.Downloaded ? "BARU • SYNC" : "BARU";
            bg = "#1B5E20";
            fg = "#A5D6A7";
            priority = 1;
        }
        else if (isOutdated)
        {
            badge = s.Outdated ? "UPDATE" : "BARU DIUPD";
            bg = "#5D4037";
            fg = "#FFE082";
            priority = 2;
        }
        else if (norm.Contains("/Story/", StringComparison.OrdinalIgnoreCase) || norm.Contains("DoAll", StringComparison.OrdinalIgnoreCase))
        {
            badge = "STORY";
            bg = "#1A237E";
            fg = "#9FA8DA";
            priority = 20;
        }
        else
        {
            badge = "SHOP/FARM";
            bg = "#311B92";
            fg = "#CE93D8";
            priority = 30;
        }

        return new QuickScriptRowViewModel
        {
            Name = s.Name,
            FileName = s.FileName,
            RelativePath = norm,
            LocalFile = s.LocalFile,
            CategoryLabel = category,
            Description = string.IsNullOrWhiteSpace(s.Description) ? norm : s.Description,
            IsCoreLibrary = isCore,
            RemoteInfo = s,
            SortPriority = priority,
            BadgeText = badge,
            BadgeBackground = bg,
            BadgeForeground = fg,
            NeedsSync = needsSync,
            IsNew = isNew,
            IsOutdated = isOutdated
        };
    }

    private List<IAccountItemViewModel> ResolveSelectedAccounts()
    {
        if (SelectedTargetSource.StartsWith("Solo: ", StringComparison.Ordinal))
        {
            string user = SelectedTargetSource["Solo: ".Length..];
            IAccountItemViewModel? acc = _accountManager.Accounts.FirstOrDefault(a =>
                string.Equals(a.Username, user, StringComparison.OrdinalIgnoreCase));
            return acc != null ? [acc] : [];
        }

        if (SelectedTargetSource.StartsWith("Group: ", StringComparison.Ordinal))
        {
            string gName = SelectedTargetSource["Group: ".Length..];
            IGroupItemViewModel? grp = _accountManager.Groups.FirstOrDefault(g =>
                string.Equals(g.Name, gName, StringComparison.OrdinalIgnoreCase));
            if (grp != null && grp.Accounts.Count > 0)
                return grp.Accounts.ToList();
        }

        if (string.Equals(SelectedTargetSource, "Checked Accounts (Tab Accounts)", StringComparison.Ordinal))
        {
            List<IAccountItemViewModel> checkedAccs = _accountManager.Accounts.Where(a => a.UseCheck).ToList();
            if (checkedAccs.Count > 0)
                return checkedAccs;
        }

        return _accountManager.Accounts.ToList();
    }

    private static bool IsCoreLibraryFile(string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
            return true;
        return fileName.StartsWith("Core", StringComparison.OrdinalIgnoreCase)
               || fileName.EndsWith("Template.cs", StringComparison.OrdinalIgnoreCase);
    }

    private static string ClassifyCategory(string normPath, bool isCore)
    {
        if (isCore) return "Core Library";
        if (normPath.StartsWith("Seasonal/", StringComparison.OrdinalIgnoreCase)) return "Seasonal";
        if (normPath.StartsWith("Story/", StringComparison.OrdinalIgnoreCase)) return "Story";
        if (normPath.StartsWith("Army/", StringComparison.OrdinalIgnoreCase)) return "Army";
        if (normPath.StartsWith("Ultras", StringComparison.OrdinalIgnoreCase) ||
            normPath.StartsWith("Dailies/", StringComparison.OrdinalIgnoreCase)) return "Ultras & Dailies";
        return "Classes & Farm";
    }

    private static string NormalizeRelPath(string path) =>
        (path ?? string.Empty).Replace('\\', '/').TrimStart('/');

    private static DateTime GetAqwServerNow()
    {
        try
        {
            TimeZoneInfo tz = TimeZoneInfo.FindSystemTimeZoneById("Eastern Standard Time");
            return TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, tz);
        }
        catch
        {
            return DateTime.UtcNow.AddHours(-5);
        }
    }

    private void LoadRecentCacheFromDisk()
    {
        try
        {
            if (File.Exists(_recentCachePath))
            {
                string json = File.ReadAllText(_recentCachePath);
                RecentScriptUpdatesCache? loaded = JsonConvert.DeserializeObject<RecentScriptUpdatesCache>(json);
                if (loaded != null)
                    _recentCache = loaded;
            }
        }
        catch { }
    }

    private void SaveRecentCacheToDisk()
    {
        try
        {
            Directory.CreateDirectory(ClientFileSources.SkuaDIR);
            File.WriteAllText(_recentCachePath, JsonConvert.SerializeObject(_recentCache, Formatting.Indented));
        }
        catch { }
    }

    private static List<SeasonalEventOption> BuildSeasonalCatalog() =>
    [
        new() { Id = "frostvale", Name = "Frostvale", ActiveMonths = [12, 1], Folder = @"Seasonal\Frostvale", Highlights = "Frostvale Stories, Dragon Frostval, Celestimas Market & Generosity Coins" },
        new() { Id = "newyear", Name = "New Year", ActiveMonths = [12, 1], Folder = @"Seasonal\NewYear", Highlights = "New Year Story, Year Ball & Seasonal Merges" },
        new() { Id = "harvest_day", Name = "Harvest Day", ActiveMonths = [11, 12], Folder = @"Seasonal\HarvestDay", Highlights = "Harvest Story, Turdraken & Harvest Merges" },
        new() { Id = "black_friday", Name = "Black Friday", ActiveMonths = [11, 12], Folder = @"Seasonal\BlackFriday", Highlights = "Shadow of Doom, Shadow Dragon Shinobi & Ebil Mega Mall" },
        new() { Id = "friday13th", Name = "Friday the 13th", ActiveMonths = [], Folder = @"Seasonal\Friday13th", Highlights = "Friday 13th Stories & Merges", IsFriday13th = true },
        new() { Id = "nulgath_bday", Name = "Nulgath's Birthday", ActiveMonths = [1], Folder = @"Seasonal\StaffBirthdays\Nulgath", Highlights = "Nulgath Birthday Quests & Merges" },
        new() { Id = "akiba_ny", Name = "Akiba New Year (Lunar)", ActiveMonths = [1, 2], Folder = @"Seasonal\AkibaNewYear", Highlights = "Akiba CNY Story & Seasonal Merges" },
        new() { Id = "heros_heart", Name = "Hero's Heart Day", ActiveMonths = [2], Folder = @"Seasonal\HerosHeartDay", Highlights = "Fezzini, Love Spell & Wheel of Love" },
        new() { Id = "carnaval", Name = "Carnaval", ActiveMonths = [2, 3], Folder = @"Seasonal\Carnaval", Highlights = "Carnaval Story & Seasonal Drops" },
        new() { Id = "dage_bday", Name = "Dage the Evil's Birthday", ActiveMonths = [3], Folder = @"Seasonal\StaffBirthdays\DageTheEvil", Highlights = "Legion Birthday Story, Paragon & Merges" },
        new() { Id = "lucky_day", Name = "Lucky Day", ActiveMonths = [3], Folder = @"Seasonal\LuckyDay", Highlights = "Pooka Story, Golden Clover & Lucky Merges" },
        new() { Id = "grenwog", Name = "Grenwog (Easter)", ActiveMonths = [3, 4], Folder = @"Seasonal\Grenwog(Easter)", Highlights = "Grenwog Story, Egg Hunts & Merge" },
        new() { Id = "april_fools", Name = "April Fools", ActiveMonths = [4], Folder = @"Seasonal\AprilFools", Highlights = "DERP! Badge, Meateor Hunt & Super SLAYIN" },
        new() { Id = "earth_day", Name = "Earth Day", ActiveMonths = [4], Folder = @"Seasonal\EarthDay", Highlights = "Earth Day Seasonal Quests" },
        new() { Id = "solar_ny", Name = "Solar New Year (Songkran)", ActiveMonths = [4], Folder = @"Seasonal\SolarNewYear", Highlights = "Solar New Year Seasonal Farming" },
        new() { Id = "may_4th", Name = "May the 4th", ActiveMonths = [5], Folder = @"Seasonal\MayThe4th", Highlights = "Dark Lord Class, Murder Moon Story & Merge" },
        new() { Id = "summer_break", Name = "Summer Break", ActiveMonths = [6, 7, 8], Folder = @"Seasonal\SummerBreak", Highlights = "Blazing Beach, Burning Beach & Luna Cove" },
        new() { Id = "frostval_july", Name = "Frostval in July", ActiveMonths = [7], Folder = @"Seasonal\FrostvalInJuly", Highlights = "Mid-Year Frostval Event & Drops" },
        new() { Id = "star_festival", Name = "Star Festival (Tanabata)", ActiveMonths = [7], Folder = @"Seasonal\StarFestival", Highlights = "Star Festival Story & Gifts" },
        new() { Id = "indonesian_day", Name = "Indonesian Independence Day", ActiveMonths = [8], Folder = @"Seasonal\IndonesianDay", Highlights = "Wentira, Kala & Royal Wentira Merge" },
        new() { Id = "back_to_school", Name = "Back to School", ActiveMonths = [8, 9], Folder = @"Seasonal\BackToSchool", Highlights = "Back to School Seasonal Quests" },
        new() { Id = "tlapd", Name = "Talk Like a Pirate Day (TLAPD)", ActiveMonths = [9, 10], Folder = @"Seasonal\TalkLikeaPirateDay", Highlights = "Polly Roger, Kaiju War, Pirate Stories & Merges" },
        new() { Id = "obrigado_brasil", Name = "Obrigado Brasil", ActiveMonths = [9], Folder = @"Seasonal\ObrigadoBrasil", Highlights = "Iara Story & Brazil Seasonal Drops" },
        new() { Id = "mogloween", Name = "Mogloween", ActiveMonths = [10, 11], Folder = @"Seasonal\Mogloween", Highlights = "Mogloween Stories, Vampire Lord Class & Merges" },
        new() { Id = "aqw_birthday", Name = "AQW Birthday", ActiveMonths = [10, 11], Folder = @"Seasonal\AqwBirthday", Highlights = "AQW Anniversary Story & Shops" }
    ];

    private sealed class GitHubCommitEntry
    {
        [JsonProperty("sha")]
        public string? Sha { get; set; }

        [JsonProperty("commit")]
        public GitHubCommitInner? Commit { get; set; }
    }

    private sealed class GitHubCommitInner
    {
        [JsonProperty("message")]
        public string? Message { get; set; }

        [JsonProperty("committer")]
        public GitHubCommitter? Committer { get; set; }
    }

    private sealed class GitHubCommitter
    {
        [JsonProperty("date")]
        public DateTime? Date { get; set; }
    }
}
