using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Skua.Core.Interfaces;
using Skua.Core.Models;
using Skua.Manager.Avalonia.Services;
using Skua.Shared.Avalonia.ViewModels;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Skua.Manager.Avalonia.ViewModels;

public sealed partial class SelectableDailyQuestItem : ObservableObject
{
    public SelectableDailyQuestItem(AqwTrackedQuest quest, bool isSelected)
    {
        Quest = quest;
        _isSelected = isSelected;
    }

    public AqwTrackedQuest Quest { get; }
    public string Label => Quest.IsMemberOnly ? $"{Quest.Name} [Mem]" : Quest.Name;
    public string Category => Quest.Category;

    [ObservableProperty]
    private bool _isSelected;
}

public sealed class DailyAccountMatrixRow
{
    public string Username { get; set; } = string.Empty;
    public string MemberText { get; set; } = "Free";
    public string DailyProgressText { get; set; } = "0 / 0";
    public string WeeklyProgressText { get; set; } = "0 / 0";
    public string MissingSelectedText { get; set; } = string.Empty;
    public string CheckedAtText { get; set; } = "Never synced";
    public bool HasMissingSelected { get; set; }
}

public sealed partial class DailyMatrixViewModel : BotControlViewModelBase, IDisposable
{
    private const int WM_SKUA_ARMY_SCHEDULER = 0x0400 + 454;

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumChildWindows(IntPtr hWndParent, EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

    private static readonly HashSet<int> _defaultCheckedIds = [802, 2091, 803, 3827, 10047, 3596];

    private readonly ISettingsService _settingsService;
    private readonly ISchedulerService _schedulerService;
    private readonly IDialogService _dialogService;
    private readonly DispatcherTimer _clockTimer;
    private FileSystemWatcher? _watcher;
    private Timer? _debounceTimer;
    private readonly Dictionary<string, AccountDailySnapshot> _snapshots = new(StringComparer.OrdinalIgnoreCase);

    public DailyMatrixViewModel(
        ISettingsService settingsService,
        ISchedulerService schedulerService,
        IDialogService dialogService) : base("Dailies")
    {
        _settingsService = settingsService;
        _schedulerService = schedulerService;
        _dialogService = dialogService;

        foreach (AqwTrackedQuest q in AqwDailyCatalog.Quests)
        {
            SelectableDailyQuestItem item = new(q, _defaultCheckedIds.Contains(q.Id));
            item.PropertyChanged += (_, _) => RebuildMatrixRows();
            AllQuests.Add(item);
        }

        _clockTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _clockTimer.Tick += (_, _) => UpdateCountdowns();
        _clockTimer.Start();

        SetupWatcher();
        UpdateCountdowns();
        FilterVisibleQuests();
        ReloadSnapshots();
    }

    public string[] Categories { get; } =
    [
        "All",
        "Resources & Misc",
        "Classes & Factions",
        "Lord of Order",
        "Daily Ultras",
        "Weekly Ultras"
    ];

    public ObservableCollection<SelectableDailyQuestItem> AllQuests { get; } = new();
    public ObservableCollection<SelectableDailyQuestItem> VisibleQuests { get; } = new();
    public ObservableCollection<DailyAccountMatrixRow> AccountRows { get; } = new();

    [ObservableProperty]
    private int _selectedCategoryIndex = 0;

    [ObservableProperty]
    private string _dailyResetCountdown = "--:--:--";

    [ObservableProperty]
    private string _weeklyResetCountdown = "--d --h --m";

    [ObservableProperty]
    private string _summaryText = "0 accounts ready";

    partial void OnSelectedCategoryIndexChanged(int value) => FilterVisibleQuests();

    [RelayCommand]
    private void Refresh() => ReloadSnapshots();

    [RelayCommand]
    private void SelectAllVisible()
    {
        foreach (SelectableDailyQuestItem q in VisibleQuests)
            q.IsSelected = true;
        RebuildMatrixRows();
    }

    [RelayCommand]
    private void ClearAllSelections()
    {
        foreach (SelectableDailyQuestItem q in AllQuests)
            q.IsSelected = false;
        RebuildMatrixRows();
    }

    [RelayCommand]
    private async Task RunMissingDailiesAsync()
    {
        List<SelectableDailyQuestItem> selected = AllQuests.Where(q => q.IsSelected).ToList();
        if (selected.Count == 0)
        {
            _dialogService.ShowMessageBox("Select at least one Daily/Weekly quest checkbox first.", "Daily Matrix");
            return;
        }

        Dictionary<string, AccountData>? managed = _settingsService.Get<Dictionary<string, AccountData>>("ManagedAccounts");
        if (managed == null || managed.Count == 0)
        {
            _dialogService.ShowMessageBox("No accounts found in Managed Accounts.", "Daily Matrix");
            return;
        }

        DateTime utcNow = DateTime.UtcNow;
        Dictionary<string, int> activeTabPids = DiscoverActiveTabPids();
        List<(string Username, int Pid, List<string> Scripts)> openAccountRuns = new();
        List<string> offlineAccounts = new();
        HashSet<string> offlineScriptPaths = new(StringComparer.OrdinalIgnoreCase);

        foreach (string username in managed.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase))
        {
            _snapshots.TryGetValue(username, out AccountDailySnapshot? snap);
            bool isMember = snap?.IsMember ?? false;

            List<AqwTrackedQuest> missingForUser = selected
                .Select(s => s.Quest)
                .Where(q => (!q.IsMemberOnly || isMember) && !AqwDailyCatalog.IsQuestDoneNow(snap, q, utcNow))
                .ToList();

            if (missingForUser.Count == 0)
                continue;

            List<string> userScripts = new();
            foreach (AqwTrackedQuest q in missingForUser)
            {
                string? resolved = ResolveScriptPath(q.ScriptRelativePath);
                if (!string.IsNullOrEmpty(resolved) && !userScripts.Contains(resolved, StringComparer.OrdinalIgnoreCase))
                    userScripts.Add(resolved);
            }

            if (userScripts.Count == 0)
                continue;

            if (activeTabPids.TryGetValue(username, out int livePid))
            {
                openAccountRuns.Add((username, livePid, userScripts));
            }
            else
            {
                offlineAccounts.Add(username);
                foreach (string s in userScripts)
                    offlineScriptPaths.Add(s);
            }
        }

        if (openAccountRuns.Count == 0 && offlineAccounts.Count == 0)
        {
            _dialogService.ShowMessageBox($"All selected quests are already completed (or script files were not found in {ClientFileSources.SkuaScriptsDIR}).", "Daily Matrix");
            return;
        }

        int dispatchedOpenCount = 0;
        if (openAccountRuns.Count > 0 && OperatingSystem.IsWindows())
        {
            string tempPlaylistFile = Path.Combine(Path.GetTempPath(), "skua_global_playlist.json");
            foreach ((string username, int pid, List<string> scripts) in openAccountRuns)
            {
                try
                {
                    // Single missing daily: dispatch directly via reliable Army IPC (zero shared playlist file race)
                    if (scripts.Count == 1)
                    {
                        ArmyLiveIpcHelper.SendTargetedCommand(pid, "RunScript", new Dictionary<string, string>
                        {
                            ["path"] = scripts[0]
                        });
                        dispatchedOpenCount++;
                        continue;
                    }

                    var items = scripts.Select(p => new ScriptSchedulerViewModel.SavedScriptItem
                    {
                        Id = Guid.NewGuid(),
                        Name = Path.GetFileName(p),
                        Path = p
                    }).ToList();

                    File.WriteAllText(tempPlaylistFile, JsonSerializer.Serialize(items));
                    if (PostMessageToProcessWindows(pid, WM_SKUA_ARMY_SCHEDULER))
                    {
                        dispatchedOpenCount++;
                        await Task.Delay(1800);
                    }
                    else
                    {
                        offlineAccounts.Add(username);
                        foreach (string s in scripts)
                            offlineScriptPaths.Add(s);
                    }
                }
                catch
                {
                    offlineAccounts.Add(username);
                    foreach (string s in scripts)
                        offlineScriptPaths.Add(s);
                }
            }
        }

        ScheduledJob? queuedJob = null;
        if (offlineAccounts.Count > 0 && offlineScriptPaths.Count > 0)
        {
            queuedJob = new ScheduledJob
            {
                Name = $"Missing Dailies ({DateTime.Now:HH:mm})",
                Description = $"Auto-queued by Daily Matrix for {offlineAccounts.Count} account(s).",
                IsEnabled = false,
                Trigger = new ScheduleTriggerConfig
                {
                    TriggerType = ScheduleTriggerType.Once,
                    SpecificDateTime = DateTimeOffset.Now
                },
                Target = new ScheduleTargetConfig
                {
                    TargetType = ScheduleTargetType.MultipleAccounts,
                    TargetAccounts = offlineAccounts
                },
                Pipeline = new SchedulePipelineConfig
                {
                    PipelineMode = SchedulePipelineMode.CustomSteps,
                    Steps = offlineScriptPaths.Select(p => new ScheduleScriptStep
                    {
                        ScriptPath = p,
                        Name = Path.GetFileName(p)
                    }).ToList(),
                    RestartClientBetweenScripts = false
                },
                PostRun = new SchedulePostRunConfig
                {
                    ExitClientOnFinish = true,
                    NotifyOnStart = true,
                    NotifyOnFinish = true,
                    NotifyOnError = true
                }
            };

            ScheduledJobViewModel jobVm = _schedulerService.AddJob(queuedJob);
            _ = _schedulerService.RunJobNowAsync(jobVm);
        }

        List<string> summaryParts = new();
        if (dispatchedOpenCount > 0)
            summaryParts.Add($"Started missing dailies directly on {dispatchedOpenCount} already-open KannaKiwek tab(s).");
        if (queuedJob != null)
            summaryParts.Add($"Queued '{queuedJob.Name}' in Task Scheduler for {offlineAccounts.Count} offline account(s) across {offlineScriptPaths.Count} script(s).");

        _dialogService.ShowMessageBox(string.Join("\n\n", summaryParts), "Missing Dailies Dispatched");
    }

    private static string? ResolveScriptPath(string relativePath)
    {
        string primary = Path.Combine(ClientFileSources.SkuaScriptsDIR, relativePath);
        if (File.Exists(primary))
            return primary;

        string fallback = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            "Skua",
            "Scripts",
            relativePath);
        return File.Exists(fallback) ? fallback : null;
    }

    private static Dictionary<string, int> DiscoverActiveTabPids()
    {
        Dictionary<string, int> map = new(StringComparer.OrdinalIgnoreCase);

        // 1. Live Army IPC telemetry (covers embedded TabbedHost children + standalone clients)
        try
        {
            foreach (ArmyMemberTelemetry m in ArmyLiveIpcHelper.ReadLiveMembers())
            {
                if (m.Playing && m.Pid > 0 && !string.IsNullOrWhiteSpace(m.Username))
                    map.TryAdd(m.Username.Trim(), m.Pid);
            }
        }
        catch { }

        // 2. Fallback: %TEMP%\VibeSkuaTabs\{pid}.txt
        try
        {
            string tabsDir = Path.Combine(Path.GetTempPath(), "VibeSkuaTabs");
            if (!Directory.Exists(tabsDir))
                return map;

            foreach (string file in Directory.GetFiles(tabsDir, "*.txt"))
            {
                string fileName = Path.GetFileNameWithoutExtension(file);
                if (!int.TryParse(fileName, out int pid))
                    continue;

                try
                {
                    using Process proc = Process.GetProcessById(pid);
                    if (proc.HasExited)
                        continue;

                    string username = File.ReadAllText(file).Trim();
                    if (!string.IsNullOrWhiteSpace(username))
                        map.TryAdd(username, pid);
                }
                catch
                {
                }
            }
        }
        catch
        {
        }

        return map;
    }

    private static bool PostMessageToProcessWindows(int targetPid, uint msg)
    {
        if (!OperatingSystem.IsWindows())
            return false;

        HashSet<IntPtr> targets = new();
        EnumWindows((topHwnd, _) =>
        {
            GetWindowThreadProcessId(topHwnd, out uint topPid);
            if (topPid == (uint)targetPid)
                targets.Add(topHwnd);

            EnumChildWindows(topHwnd, (childHwnd, _) =>
            {
                GetWindowThreadProcessId(childHwnd, out uint childPid);
                if (childPid == (uint)targetPid)
                    targets.Add(childHwnd);
                return true;
            }, IntPtr.Zero);

            return true;
        }, IntPtr.Zero);

        if (targets.Count == 0)
            return false;

        foreach (IntPtr hwnd in targets)
            PostMessage(hwnd, msg, IntPtr.Zero, IntPtr.Zero);
        return true;
    }

    private void UpdateCountdowns()
    {
        DateTime now = DateTime.UtcNow;
        TimeSpan toDaily = AqwDailyCatalog.GetNextDailyResetUtc(now) - now;
        if (toDaily < TimeSpan.Zero) toDaily = TimeSpan.Zero;
        DailyResetCountdown = $"{(int)toDaily.TotalHours:00}:{toDaily.Minutes:00}:{toDaily.Seconds:00}";

        TimeSpan toWeekly = AqwDailyCatalog.GetNextWeeklyResetUtc(now) - now;
        if (toWeekly < TimeSpan.Zero) toWeekly = TimeSpan.Zero;
        WeeklyResetCountdown = $"{(int)toWeekly.TotalDays}d {toWeekly.Hours:00}h {toWeekly.Minutes:00}m";
    }

    private void FilterVisibleQuests()
    {
        VisibleQuests.Clear();
        string cat = Categories[Math.Clamp(SelectedCategoryIndex, 0, Categories.Length - 1)];
        foreach (SelectableDailyQuestItem item in AllQuests)
        {
            if (cat == "All" || string.Equals(item.Category, cat, StringComparison.Ordinal))
                VisibleQuests.Add(item);
        }
    }

    private void SetupWatcher()
    {
        try
        {
            string dir = Path.Combine(ClientFileSources.SkuaDIR, "daily_snapshots");
            Directory.CreateDirectory(dir);
            _watcher = new FileSystemWatcher(dir, "*.json")
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.CreationTime,
                EnableRaisingEvents = true
            };
            _watcher.Changed += (_, _) => DebounceReload();
            _watcher.Created += (_, _) => DebounceReload();
        }
        catch
        {
        }
    }

    private void DebounceReload()
    {
        _debounceTimer?.Dispose();
        _debounceTimer = new Timer(_ => Dispatcher.UIThread.Post(ReloadSnapshots), null, 500, Timeout.Infinite);
    }

    private void ReloadSnapshots()
    {
        _snapshots.Clear();
        string dir = Path.Combine(ClientFileSources.SkuaDIR, "daily_snapshots");
        if (Directory.Exists(dir))
        {
            foreach (string file in Directory.GetFiles(dir, "*.json"))
            {
                try
                {
                    using FileStream fs = new(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    AccountDailySnapshot? snap = JsonSerializer.Deserialize<AccountDailySnapshot>(fs);
                    if (snap != null && !string.IsNullOrWhiteSpace(snap.Username))
                        _snapshots[snap.Username] = snap;
                }
                catch
                {
                }
            }
        }

        RebuildMatrixRows();
    }

    private void RebuildMatrixRows()
    {
        AccountRows.Clear();
        Dictionary<string, AccountData>? managed = _settingsService.Get<Dictionary<string, AccountData>>("ManagedAccounts");
        IEnumerable<string> usernames = (managed?.Keys ?? Enumerable.Empty<string>())
            .Union(_snapshots.Keys, StringComparer.OrdinalIgnoreCase)
            .OrderBy(u => u, StringComparer.OrdinalIgnoreCase);

        DateTime utcNow = DateTime.UtcNow;
        List<AqwTrackedQuest> selectedQuests = AllQuests.Where(q => q.IsSelected).Select(q => q.Quest).ToList();
        int totalDaily = AqwDailyCatalog.Quests.Count(q => !q.IsWeekly && !q.IsMemberOnly);
        int totalWeekly = AqwDailyCatalog.Quests.Count(q => q.IsWeekly);
        int accountsNeedingRun = 0;

        foreach (string username in usernames)
        {
            _snapshots.TryGetValue(username, out AccountDailySnapshot? snap);
            bool isMember = snap?.IsMember ?? false;

            int doneDaily = AqwDailyCatalog.Quests.Count(q => !q.IsWeekly && (!q.IsMemberOnly || isMember) && AqwDailyCatalog.IsQuestDoneNow(snap, q, utcNow));
            int userTotalDaily = AqwDailyCatalog.Quests.Count(q => !q.IsWeekly && (!q.IsMemberOnly || isMember));
            int doneWeekly = AqwDailyCatalog.Quests.Count(q => q.IsWeekly && AqwDailyCatalog.IsQuestDoneNow(snap, q, utcNow));

            List<string> missingNames = selectedQuests
                .Where(q => (!q.IsMemberOnly || isMember) && !AqwDailyCatalog.IsQuestDoneNow(snap, q, utcNow))
                .Select(q => q.Name)
                .ToList();

            if (missingNames.Count > 0)
                accountsNeedingRun++;

            AccountRows.Add(new DailyAccountMatrixRow
            {
                Username = username,
                MemberText = snap == null ? "?" : (isMember ? "Member" : "Free"),
                DailyProgressText = snap == null ? $"-- / {totalDaily}" : $"{doneDaily} / {userTotalDaily}",
                WeeklyProgressText = snap == null ? $"-- / {totalWeekly}" : $"{doneWeekly} / {totalWeekly}",
                MissingSelectedText = snap == null
                    ? "Not synced yet (queued as missing)"
                    : (missingNames.Count == 0 ? "All selected done" : string.Join(", ", missingNames)),
                CheckedAtText = snap == null ? "Never" : snap.CheckedAtUtc.ToLocalTime().ToString("MM-dd HH:mm"),
                HasMissingSelected = missingNames.Count > 0
            });
        }

        SummaryText = $"{accountsNeedingRun} of {AccountRows.Count} accounts have missing selected quests";
    }

    public void Dispose()
    {
        _clockTimer.Stop();
        _debounceTimer?.Dispose();
        _watcher?.Dispose();
    }
}
