using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Messaging;
using Skua.Core.Interfaces;
using Skua.Core.Messaging;
using Skua.Core.Models;
using Skua.Core.Models.GitHub;

namespace Skua.Plugin.EventTracker;

public partial class EventTrackerWindow : Window
{
    private enum FilterMode
    {
        ThisMonth,
        RecentlyUpdated,
        NextMonth,
        AllMonths,
        SpecificMonth
    }

    private static readonly HttpClient _httpClient = new() { Timeout = TimeSpan.FromSeconds(8) };

    private readonly IScriptInterface _bot;
    private readonly IGetScriptsService? _getScripts;
    private readonly SemaphoreSlim _liveProbeLock = new(1, 1);
    private readonly SemaphoreSlim _progressLock = new(1, 1);
    private readonly CancellationTokenSource _cts = new();

    private CancellationTokenSource? _liveBatchCts;
    private IReadOnlyDictionary<int, QuestLookupEntry> _questLookup = new Dictionary<int, QuestLookupEntry>();
    private List<EventCardItem> _allCards = [];
    private FilterMode _filterMode = FilterMode.ThisMonth;
    private int _selectedMonth;
    private bool _onlyIncomplete;
    private bool _suppressFilterEvents;
    private bool _isRefreshing;
    private bool _isBatchLiveChecking;
    private string _allSeasonalScriptPath = string.Empty;
    private int _progressDebouncePending;
    private DateTime _serverNow;

    public EventTrackerWindow() : this(null!, null)
    {
    }

    public EventTrackerWindow(IScriptInterface bot, IGetScriptsService? getScripts = null)
    {
        InitializeComponent();
        _bot = bot;
        _getScripts = getScripts;
        Skua.Shared.Avalonia.Services.WindowPlacementHelper.CenterOnActiveScreen(this);

        InitializeMonthPicker();
        Loaded += OnLoaded;
        Closed += OnClosed;
    }

    private void InitializeMonthPicker()
    {
        _suppressFilterEvents = true;
        try
        {
            List<string> items = ["Auto"];
            for (int m = 1; m <= 12; m++)
                items.Add($"{m:00} - {CultureInfo.InvariantCulture.DateTimeFormat.GetMonthName(m)}");
            MonthPickerCombo.ItemsSource = items;
            MonthPickerCombo.SelectedIndex = 0;
        }
        finally
        {
            _suppressFilterEvents = false;
        }
    }

    private async void OnLoaded(object? sender, RoutedEventArgs e)
    {
        RegisterMessages();
        UpdateStopScriptButton();
        await RefreshAllAsync();
    }

    private void RegisterMessages()
    {
        if (_bot == null)
            return;

        StrongReferenceMessenger.Default.Register<EventTrackerWindow, ScriptStartedMessage, int>(
            this, (int)MessageChannels.ScriptStatus, (r, _) => Dispatcher.UIThread.Post(r.UpdateStopScriptButton));
        StrongReferenceMessenger.Default.Register<EventTrackerWindow, ScriptStoppedMessage, int>(
            this, (int)MessageChannels.ScriptStatus, (r, _) =>
            {
                Dispatcher.UIThread.Post(r.UpdateStopScriptButton);
                r.ScheduleProgressRefresh();
            });
        StrongReferenceMessenger.Default.Register<EventTrackerWindow, QuestTurninMessage, int>(
            this, (int)MessageChannels.GameEvents, (r, _) => r.ScheduleProgressRefresh());
    }

    private void ScheduleProgressRefresh()
    {
        if (Interlocked.Exchange(ref _progressDebouncePending, 1) == 1)
            return;

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(800, _cts.Token);
            }
            catch
            {
                Interlocked.Exchange(ref _progressDebouncePending, 0);
                return;
            }

            Interlocked.Exchange(ref _progressDebouncePending, 0);
            if (!_cts.IsCancellationRequested)
                await RefreshProgressOnlyAsync();
        });
    }

    private void UpdateStopScriptButton()
    {
        if (StopScriptBtn == null)
            return;

        bool running = _bot?.Manager?.ScriptRunning ?? false;
        StopScriptBtn.IsVisible = running;
    }

    private async Task RefreshAllAsync()
    {
        if (_isRefreshing)
            return;

        _isRefreshing = true;
        RefreshBtn.IsEnabled = false;
        RefreshText.Text = "Checking...";

        try
        {
            _serverNow = AqwEventCatalog.GetAqwServerNow();
            int curMonth = _serverNow.Month;
            int nextMonth = curMonth == 12 ? 1 : curMonth + 1;
            int nextYear = curMonth == 12 ? _serverNow.Year + 1 : _serverNow.Year;

            (IReadOnlyDictionary<int, QuestLookupEntry> lookup, List<EventCardItem> built, string allSeasonalPath) = await Task.Run(() =>
            {
                IReadOnlyDictionary<int, QuestLookupEntry> loadedLookup = EventProgressService.LoadQuestLookup(_bot);
                Dictionary<int, int> slotCache = new();
                List<EventCardItem> list = [];

                string rootDir = Path.GetFullPath(ClientFileSources.SkuaScriptsDIR);
                string detectedAllSeasonal = DetectAllSeasonalScript(rootDir);

                foreach (AqwEventDefinition def in AqwEventCatalog.Events)
                {
                    bool activeNow = AqwEventCatalog.IsActiveInMonth(def, _serverNow.Year, curMonth);
                    bool carryOver = def.IsFriday13th && AqwEventCatalog.IsFriday13thCarryOver(_serverNow.Year, curMonth);
                    bool activeNext = !activeNow && AqwEventCatalog.IsActiveInMonth(def, nextYear, nextMonth);

                    (List<EventScriptItem> scripts, DateTime latestWrite, string latestFile) = DiscoverScripts(def);
                    string primaryFullPath = ResolvePrimaryScriptPath(def, scripts);
                    List<TrackedChapterDefinition> chapters = EventProgressService.DiscoverChapters(def, loadedLookup, primaryFullPath);
                    EventProgressSnapshot snapshot = EventProgressService.EvaluateProgress(_bot, chapters, slotCache);

                    string folderFullPath = Path.GetFullPath(Path.Combine(rootDir, def.ScriptFolder));
                    EventCardItem card = new(
                        def,
                        _serverNow.Year,
                        activeNow,
                        carryOver,
                        activeNext,
                        folderFullPath,
                        scripts,
                        latestWrite,
                        latestFile,
                        chapters);
                    card.ApplyProgress(snapshot);
                    list.Add(card);
                }

                return (loadedLookup, list, detectedAllSeasonal);
            }, _cts.Token);

            _questLookup = lookup;
            _allCards = built;
            _allSeasonalScriptPath = allSeasonalPath;
            if (RunAllSeasonalBtn != null)
                RunAllSeasonalBtn.IsVisible = !string.IsNullOrEmpty(_allSeasonalScriptPath);

            UpdateHeaderSummary();
            ApplyFilter();

            await Task.WhenAll(RefreshLiveBannerAsync(), RefreshUpstreamScriptHintsAsync());
            SetStatus("Daftar event, progress quest & script diperbarui.");
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            SetStatus($"Gagal memuat event: {ex.Message}");
        }
        finally
        {
            RefreshText.Text = "Refresh";
            RefreshBtn.IsEnabled = true;
            _isRefreshing = false;
        }
    }

    private static string ResolvePrimaryScriptPath(AqwEventDefinition def, List<EventScriptItem> scripts)
    {
        EventScriptItem? primary = null;
        if (!string.IsNullOrWhiteSpace(def.PrimaryScript))
        {
            primary = scripts.FirstOrDefault(s =>
                string.Equals(s.RelativePath, def.PrimaryScript, StringComparison.OrdinalIgnoreCase));
        }
        primary ??= scripts.FirstOrDefault(s => s.IsFeatured) ?? scripts.FirstOrDefault();
        return primary?.FullPath ?? string.Empty;
    }

    private static string DetectAllSeasonalScript(string scriptsRoot)
    {
        string lengkap = Path.Combine(scriptsRoot, "Seasonal", "SeasonalLengkap.cs");
        if (File.Exists(lengkap))
            return lengkap;

        string allSeasonal = Path.Combine(scriptsRoot, "Seasonal", "AllSeasonal.cs");
        return File.Exists(allSeasonal) ? allSeasonal : string.Empty;
    }

    private async Task RefreshProgressOnlyAsync()
    {
        if (_allCards.Count == 0 || !await _progressLock.WaitAsync(0))
            return;

        try
        {
            List<(EventCardItem Card, EventProgressSnapshot Snapshot)> updates = await Task.Run(() =>
            {
                Dictionary<int, int> slotCache = new();
                List<(EventCardItem, EventProgressSnapshot)> result = new(_allCards.Count);
                foreach (EventCardItem card in _allCards)
                {
                    EventProgressSnapshot snap = EventProgressService.EvaluateProgress(_bot, card.ChapterDefinitions, slotCache);
                    result.Add((card, snap));
                }
                return result;
            }, _cts.Token);

            Dispatcher.UIThread.Post(() =>
            {
                foreach ((EventCardItem card, EventProgressSnapshot snap) in updates)
                    card.ApplyProgress(snap);

                UpdateHeaderSummary();
                if (_onlyIncomplete)
                    ApplyFilter();
            });
        }
        catch (OperationCanceledException) { }
        catch
        {
            // Non-fatal: periodic/manual refresh can retry later.
        }
        finally
        {
            _progressLock.Release();
        }
    }

    private void UpdateHeaderSummary()
    {
        if (ServerDateText == null)
            return;

        List<EventCardItem> activeCards = _allCards.Where(c => c.IsActiveThisMonth).ToList();
        int activeCount = activeCards.Count;
        int recentCount = _allCards.Count(c => c.IsRecentlyUpdated);
        bool isLoggedIn = _bot?.Player.Playing ?? false;

        if (!isLoggedIn)
        {
            ServerDateText.Text = $"AQW Server: {_serverNow:MMM d, yyyy (ddd)} EST • {activeCount} aktif • {recentCount} baru diupdate • Login untuk cek progress";
            return;
        }

        int doneCount = activeCards.Count(c => c.HasTrackedQuests && c.IsAllCompleted);
        int incompleteCount = activeCards.Count(c => c.HasTrackedQuests && !c.IsAllCompleted);
        ServerDateText.Text = $"AQW Server: {_serverNow:MMM d, yyyy (ddd)} EST • {activeCount} aktif ({doneCount} selesai, {incompleteCount} kurang) • {recentCount} baru diupdate";
    }

    private async Task RefreshLiveBannerAsync()
    {
        try
        {
            string json = await _httpClient.GetStringAsync("https://game.aq.com/game/api/data/gameversion", _cts.Token);
            using JsonDocument doc = JsonDocument.Parse(json);
            string rawTitle = doc.RootElement.TryGetProperty("sTitle", out JsonElement tProp) ? (tProp.GetString() ?? "") : "";
            string version = doc.RootElement.TryGetProperty("sVersion", out JsonElement vProp) ? (vProp.GetString() ?? "") : "";
            string cleanTitle = Regex.Replace(rawTitle, "<.*?>", string.Empty).Trim();

            if (!string.IsNullOrWhiteSpace(cleanTitle))
            {
                List<(EventCardItem Card, bool Matched)> matches = _allCards
                    .Select(c => (c, AqwEventCatalog.MatchesLiveRelease(c.Definition, cleanTitle)))
                    .ToList();

                Dispatcher.UIThread.Post(() =>
                {
                    LiveBannerTitle.Text = string.IsNullOrWhiteSpace(version)
                        ? $"Live AQW Release: {cleanTitle}"
                        : $"Live AQW Release: {cleanTitle} ({version})";
                    LiveBannerSub.Text = "Diambil langsung dari game.aq.com • Gunakan 'Check Semua Live' untuk verifikasi map terbuka di server saat ini";

                    foreach ((EventCardItem card, bool matched) in matches)
                        card.IsLiveReleaseFeatured = matched;

                    ApplyFilter();
                });
            }
        }
        catch (OperationCanceledException) { }
        catch
        {
            Dispatcher.UIThread.Post(() =>
            {
                LiveBannerTitle.Text = "Live AQW Release: (Offline / gunakan kalender lokal EST)";
            });
        }
    }

    private async Task RefreshUpstreamScriptHintsAsync()
    {
        if (_getScripts == null || _allCards.Count == 0)
            return;

        try
        {
            if (_getScripts.Scripts.Count == 0)
                await _getScripts.GetScriptsAsync(null, _cts.Token);

            List<ScriptInfo> snapshot = _getScripts.Scripts.ToList();
            if (snapshot.Count == 0)
                return;

            List<(EventCardItem Card, int Missing, int Outdated)> counts = [];
            foreach (EventCardItem card in _allCards)
            {
                string prefix = card.Definition.ScriptFolder.Replace('\\', '/').TrimEnd('/') + "/";
                List<ScriptInfo> matching = snapshot
                    .Where(s => s.FilePath.Replace('\\', '/').StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    .ToList();

                int missing = matching.Count(s => !s.Downloaded);
                int outdated = matching.Count(s => s.Downloaded && s.Outdated);
                counts.Add((card, missing, outdated));
            }

            Dispatcher.UIThread.Post(() =>
            {
                foreach ((EventCardItem card, int missing, int outdated) in counts)
                    card.SetUpstreamCounts(missing, outdated);
            });
        }
        catch (OperationCanceledException) { }
        catch
        {
            // Non-fatal: upstream hint is optional.
        }
    }

    private static (List<EventScriptItem> Scripts, DateTime LatestWriteLocal, string LatestFileName) DiscoverScripts(AqwEventDefinition def)
    {
        List<EventScriptItem> results = [];
        DateTime latestWriteLocal = DateTime.MinValue;
        string latestFileName = string.Empty;

        string rootDir = Path.GetFullPath(ClientFileSources.SkuaScriptsDIR);
        string folderPath = Path.GetFullPath(Path.Combine(rootDir, def.ScriptFolder));
        if (!Directory.Exists(folderPath))
            return (results, latestWriteLocal, latestFileName);

        string? expectedPrimaryFull = string.IsNullOrWhiteSpace(def.PrimaryScript)
            ? null
            : Path.GetFullPath(Path.Combine(rootDir, def.PrimaryScript));

        string[] files = Directory.GetFiles(folderPath, "*.cs", SearchOption.AllDirectories);
        foreach (string fullPath in files)
        {
            string fileName = Path.GetFileName(fullPath);
            DateTime writeLocal = DateTime.MinValue;
            try
            {
                writeLocal = File.GetLastWriteTime(fullPath);
                if (writeLocal > latestWriteLocal)
                {
                    latestWriteLocal = writeLocal;
                    latestFileName = fileName;
                }
            }
            catch { }

            if (fileName.StartsWith("Core", StringComparison.OrdinalIgnoreCase) && files.Length > 1)
                continue;

            string relPath = Path.GetRelativePath(rootDir, fullPath);
            string displayName = Path.GetFileNameWithoutExtension(fileName);
            ParseScriptMetadata(fullPath, ref displayName);

            bool isFeatured = (expectedPrimaryFull != null && string.Equals(fullPath, expectedPrimaryFull, StringComparison.OrdinalIgnoreCase))
                || fileName.Contains("00DoAll", StringComparison.OrdinalIgnoreCase)
                || fileName.Contains("0DoAll", StringComparison.OrdinalIgnoreCase)
                || fileName.StartsWith("00Complete", StringComparison.OrdinalIgnoreCase);

            string category = ClassifyScriptCategory(relPath, isFeatured);
            results.Add(new EventScriptItem(displayName, relPath, fullPath, isFeatured, writeLocal, category));
        }

        List<EventScriptItem> ordered = results
            .OrderByDescending(s => s.IsFeatured)
            .ThenByDescending(s => s.IsRecentlyUpdated)
            .ThenBy(s => s.RelativePath, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return (ordered, latestWriteLocal, latestFileName);
    }

    private static string ClassifyScriptCategory(string relativePath, bool isFeatured)
    {
        if (isFeatured)
            return "MAIN";
        if (relativePath.Contains("Story", StringComparison.OrdinalIgnoreCase))
            return "STORY";
        if (relativePath.Contains("Merge", StringComparison.OrdinalIgnoreCase)
            || relativePath.Contains("Shop", StringComparison.OrdinalIgnoreCase))
            return "MERGE";
        return string.Empty;
    }

    private static void ParseScriptMetadata(string fullPath, ref string displayName)
    {
        try
        {
            using StreamReader reader = new(fullPath);
            for (int i = 0; i < 20; i++)
            {
                string? line = reader.ReadLine();
                if (line == null)
                    break;

                string trimmed = line.Trim();
                if (trimmed.StartsWith("name:", StringComparison.OrdinalIgnoreCase))
                {
                    string parsed = trimmed[5..].Trim();
                    if (!string.IsNullOrWhiteSpace(parsed))
                        displayName = parsed;
                    break;
                }

                if (trimmed.StartsWith("using ", StringComparison.Ordinal))
                    break;
            }
        }
        catch { }
    }

    private void ApplyFilter()
    {
        if (_allCards.Count == 0)
        {
            EventsControl.ItemsSource = Array.Empty<EventCardItem>();
            EmptyStateText.IsVisible = true;
            return;
        }

        int curMonth = _serverNow.Month;
        int curYear = _serverNow.Year;
        int nextMonth = curMonth == 12 ? 1 : curMonth + 1;
        int nextYear = curMonth == 12 ? curYear + 1 : curYear;

        string query = (SearchBox?.Text ?? string.Empty).Trim();

        IEnumerable<EventCardItem> filtered = _filterMode switch
        {
            FilterMode.ThisMonth => _allCards
                .Where(c => c.IsActiveThisMonth)
                .OrderByDescending(c => c.IsLiveOpen)
                .ThenByDescending(c => c.IsLiveReleaseFeatured)
                .ThenByDescending(c => c.HasNewChapterUpdate)
                .ThenByDescending(c => c.HasTrackedQuests && !c.IsAllCompleted)
                .ThenByDescending(c => c.IsRecentlyUpdated)
                .ThenByDescending(c => c.LatestScriptWriteLocal)
                .ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase),
            FilterMode.RecentlyUpdated => GetRecentlyUpdatedCards(),
            FilterMode.NextMonth => _allCards
                .Where(c => AqwEventCatalog.IsActiveInMonth(c.Definition, nextYear, nextMonth))
                .OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase),
            FilterMode.SpecificMonth => _allCards
                .Where(c => AqwEventCatalog.IsActiveInMonth(c.Definition, curYear, _selectedMonth))
                .OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase),
            _ => _allCards
                .OrderByDescending(c => c.IsLiveOpen)
                .ThenByDescending(c => c.IsActiveThisMonth)
                .ThenByDescending(c => c.IsNextMonth)
                .ThenBy(c => c.Definition.ActiveMonths.Length > 0 ? c.Definition.ActiveMonths[0] : 99)
                .ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
        };

        if (_onlyIncomplete)
            filtered = filtered.Where(c => c.HasTrackedQuests && !c.IsAllCompleted);

        if (!string.IsNullOrWhiteSpace(query))
        {
            filtered = filtered.Where(c =>
                c.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
                || c.Highlights.Contains(query, StringComparison.OrdinalIgnoreCase)
                || c.Definition.HubMap.Contains(query, StringComparison.OrdinalIgnoreCase)
                || c.Scripts.Any(s =>
                    s.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase)
                    || s.RelativePath.Contains(query, StringComparison.OrdinalIgnoreCase)));
        }

        List<EventCardItem> finalItems = filtered.ToList();
        EventsControl.ItemsSource = finalItems;
        EmptyStateText.IsVisible = finalItems.Count == 0;
        UpdateFilterButtonHighlight();
    }

    private IEnumerable<EventCardItem> GetRecentlyUpdatedCards()
    {
        List<EventCardItem> recent = _allCards
            .Where(c => c.IsRecentlyUpdated)
            .OrderByDescending(c => c.LatestScriptWriteLocal)
            .ToList();

        if (recent.Count > 0)
            return recent;

        return _allCards
            .Where(c => c.LatestScriptWriteLocal != DateTime.MinValue)
            .OrderByDescending(c => c.LatestScriptWriteLocal)
            .Take(8);
    }

    private void UpdateFilterButtonHighlight()
    {
        SetButtonPrimary(BtnThisMonth, _filterMode == FilterMode.ThisMonth);
        SetButtonPrimary(BtnRecentlyUpdated, _filterMode == FilterMode.RecentlyUpdated);
        SetButtonPrimary(BtnNextMonth, _filterMode == FilterMode.NextMonth);
        SetButtonPrimary(BtnAllMonths, _filterMode == FilterMode.AllMonths);
    }

    private static void SetButtonPrimary(Button btn, bool active)
    {
        if (btn == null)
            return;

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

    private void FilterThisMonth_Click(object? sender, RoutedEventArgs e) => SetFilterMode(FilterMode.ThisMonth);

    private void FilterRecentlyUpdated_Click(object? sender, RoutedEventArgs e) => SetFilterMode(FilterMode.RecentlyUpdated);

    private void FilterNextMonth_Click(object? sender, RoutedEventArgs e) => SetFilterMode(FilterMode.NextMonth);

    private void FilterAllMonths_Click(object? sender, RoutedEventArgs e) => SetFilterMode(FilterMode.AllMonths);

    private void SetFilterMode(FilterMode mode)
    {
        _filterMode = mode;
        _suppressFilterEvents = true;
        MonthPickerCombo.SelectedIndex = 0;
        _suppressFilterEvents = false;
        ApplyFilter();
    }

    private void MonthPicker_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_suppressFilterEvents)
            return;

        int idx = MonthPickerCombo.SelectedIndex;
        if (idx <= 0)
        {
            _filterMode = FilterMode.ThisMonth;
        }
        else
        {
            _selectedMonth = idx;
            _filterMode = FilterMode.SpecificMonth;
        }
        ApplyFilter();
    }

    private void OnlyIncomplete_Changed(object? sender, RoutedEventArgs e)
    {
        _onlyIncomplete = OnlyIncompleteCheck?.IsChecked == true;
        ApplyFilter();
    }

    private void SearchBox_TextChanged(object? sender, TextChangedEventArgs e) => ApplyFilter();

    private async void Refresh_Click(object? sender, RoutedEventArgs e) => await RefreshAllAsync();

    private void StopScript_Click(object? sender, RoutedEventArgs e)
    {
        if (_bot == null)
            return;

        _ = Task.Run(async () =>
        {
            try
            {
                await _bot.Manager.StopScript();
                SetStatus("Script dihentikan.");
                Dispatcher.UIThread.Post(UpdateStopScriptButton);
            }
            catch (Exception ex)
            {
                SetStatus($"Gagal menghentikan script: {ex.Message}");
            }
        });
    }

    private void RunAllSeasonal_Click(object? sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(_allSeasonalScriptPath))
            LaunchScriptFile(_allSeasonalScriptPath);
    }

    private async void CheckAllLive_Click(object? sender, RoutedEventArgs e)
    {
        if (_isBatchLiveChecking)
        {
            _liveBatchCts?.Cancel();
            SetStatus("Menghentikan batch Check Live...");
            return;
        }

        if (_bot == null || !_bot.Player.Playing)
        {
            SetStatus("Login ke karakter terlebih dahulu untuk Check Semua Live.");
            return;
        }

        if (_bot.Manager.ScriptRunning)
        {
            SetStatus("Check Semua Live dinonaktifkan saat script berjalan.");
            return;
        }

        List<EventCardItem> targets = (EventsControl.ItemsSource as IEnumerable<EventCardItem> ?? _allCards)
            .Where(c => !string.IsNullOrWhiteSpace(c.Definition.HubMap))
            .ToList();

        if (targets.Count == 0)
        {
            SetStatus("Tidak ada event di tampilan saat ini untuk dicek.");
            return;
        }

        if (!await _liveProbeLock.WaitAsync(0))
        {
            SetStatus("Check Live lain sedang berjalan, tunggu sebentar.");
            return;
        }

        _isBatchLiveChecking = true;
        _liveBatchCts = new CancellationTokenSource();
        CancellationToken batchToken = _liveBatchCts.Token;
        if (CheckAllLiveText != null)
            CheckAllLiveText.Text = "Stop Check Live";

        int openCount = 0;
        int closedCount = 0;

        try
        {
            for (int i = 0; i < targets.Count; i++)
            {
                if (batchToken.IsCancellationRequested || _cts.IsCancellationRequested)
                    break;

                EventCardItem card = targets[i];
                string map = card.Definition.HubMap;
                card.IsCheckingLive = true;
                SetStatus($"Check Live ({i + 1}/{targets.Count}): /{map}...");

                try
                {
                    (bool isOpen, string reason) = await ProbeMapLiveAsync(map);
                    card.SetLiveProbeResult(isOpen, reason);
                    if (isOpen)
                        openCount++;
                    else
                        closedCount++;
                }
                catch
                {
                    card.SetLiveProbeResult(false, "CHECK FAILED");
                    closedCount++;
                }
                finally
                {
                    card.IsCheckingLive = false;
                }
            }

            ApplyFilter();
            SetStatus(batchToken.IsCancellationRequested
                ? $"Check Live dihentikan: {openCount} terbuka, {closedCount} tidak aktif."
                : $"Check Live selesai: {openCount} terbuka, {closedCount} tidak aktif.");
        }
        finally
        {
            if (CheckAllLiveText != null)
                CheckAllLiveText.Text = "Check Semua Live";
            _isBatchLiveChecking = false;
            _liveBatchCts?.Dispose();
            _liveBatchCts = null;
            _liveProbeLock.Release();
        }
    }

    private void ToggleScripts_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: EventCardItem card })
            card.IsExpanded = !card.IsExpanded;
    }

    private void ToggleProgress_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: EventCardItem card })
            card.IsProgressExpanded = !card.IsProgressExpanded;
    }

    private void OpenFolder_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: EventCardItem card } || !card.HasFolder)
        {
            SetStatus("Folder script untuk event ini tidak ditemukan.");
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = card.FolderFullPath,
                UseShellExecute = true
            });
            SetStatus($"Membuka folder: {card.Definition.ScriptFolder}");
        }
        catch (Exception ex)
        {
            SetStatus($"Gagal membuka folder: {ex.Message}");
        }
    }

    private async void CopyMissingQuests_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: EventCardItem card })
            return;

        string text = card.BuildMissingQuestsClipboardText();
        if (string.IsNullOrWhiteSpace(text))
        {
            SetStatus("Tidak ada quest yang kurang untuk disalin.");
            return;
        }

        try
        {
            TopLevel? top = TopLevel.GetTopLevel(this);
            if (top?.Clipboard != null)
            {
                await top.Clipboard.SetTextAsync(text);
                SetStatus($"Daftar quest yang kurang untuk {card.Name} disalin ke clipboard.");
            }
        }
        catch (Exception ex)
        {
            SetStatus($"Gagal menyalin clipboard: {ex.Message}");
        }
    }

    private void RunPrimary_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: EventCardItem card } && !string.IsNullOrWhiteSpace(card.PrimaryFullPath))
            LaunchScriptFile(card.PrimaryFullPath);
    }

    private void StartScriptItem_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string fullPath } && !string.IsNullOrWhiteSpace(fullPath))
            LaunchScriptFile(fullPath);
    }

    private void LaunchScriptFile(string fullPath)
    {
        if (_bot == null || !File.Exists(fullPath))
        {
            SetStatus($"File script tidak ditemukan: {fullPath}");
            return;
        }

        string relName = Path.GetRelativePath(ClientFileSources.SkuaScriptsDIR, fullPath);
        SetStatus($"Memulai script: {relName}...");

        _ = Task.Run(async () =>
        {
            try
            {
                if (_bot.Manager.ScriptRunning)
                {
                    await _bot.Manager.StopScript();
                    await Task.Delay(350);
                }

                _bot.Manager.SetLoadedScript(fullPath);
                await _bot.Manager.StartScript();
                SetStatus($"Script berjalan: {relName}");
            }
            catch (Exception ex)
            {
                SetStatus($"Gagal menjalankan {relName}: {ex.Message}");
            }
            finally
            {
                Dispatcher.UIThread.Post(UpdateStopScriptButton);
            }
        });
    }

    private void JoinMap_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: EventCardItem card } || _bot == null)
            return;

        string map = card.Definition.HubMap;
        if (string.IsNullOrWhiteSpace(map))
            return;

        if (!_bot.Player.Playing)
        {
            SetStatus("Masuk ke dalam game terlebih dahulu sebelum /join map.");
            return;
        }

        if (_bot.Manager.ScriptRunning)
        {
            SetStatus("Tidak bisa /join manual saat script sedang berjalan.");
            return;
        }

        SetStatus($"Bergabung ke /{map}...");
        _ = Task.Run(() =>
        {
            try
            {
                _bot.Map.Join(map);
                SetStatus($"Perintah /join {map} dikirim.");
            }
            catch (Exception ex)
            {
                SetStatus($"Gagal join /{map}: {ex.Message}");
            }
        });
    }

    private async void CheckLive_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: EventCardItem card } || _bot == null)
            return;

        string map = card.Definition.HubMap;
        if (string.IsNullOrWhiteSpace(map))
            return;

        if (!_bot.Player.Playing)
        {
            SetStatus("Login ke karakter terlebih dahulu untuk Check Live in-game.");
            return;
        }

        if (_bot.Manager.ScriptRunning)
        {
            SetStatus("Check Live dinonaktifkan saat script sedang berjalan agar tidak mengganggu farming.");
            return;
        }

        if (!await _liveProbeLock.WaitAsync(0))
        {
            SetStatus("Check Live lain sedang berjalan, tunggu sebentar.");
            return;
        }

        card.IsCheckingLive = true;
        SetStatus($"Memeriksa ketersediaan live map /{map}...");

        try
        {
            (bool isOpen, string reason) = await ProbeMapLiveAsync(map);
            card.SetLiveProbeResult(isOpen, reason);
            SetStatus($"Check Live /{map}: {(isOpen ? "TERBUKA / AKTIF" : reason)}");
        }
        catch (Exception ex)
        {
            SetStatus($"Check Live /{map} gagal: {ex.Message}");
        }
        finally
        {
            card.IsCheckingLive = false;
            _liveProbeLock.Release();
        }
    }

    private async Task<(bool IsOpen, string Reason)> ProbeMapLiveAsync(string map)
    {
        string target = map.ToLowerInvariant().Replace(" ", "");
        if (string.Equals(_bot.Map.Name, target, StringComparison.OrdinalIgnoreCase))
            return (true, "LIVE OPEN");

        bool unavailable = false;
        string warningMessage = string.Empty;

        void OnPacket(dynamic packet)
        {
            try
            {
                string raw = (Convert.ToString(packet) ?? string.Empty).ToLowerInvariant();
                if (raw.Contains("is not available.")
                    || raw.Contains("map is locked until event begins")
                    || raw.Contains("cannot join"))
                {
                    unavailable = true;
                    warningMessage = raw;
                }
            }
            catch { }
        }

        _bot.Events.ExtensionPacketReceived += OnPacket;
        try
        {
            await Task.Run(() => _bot.Map.Join(target));
            for (int i = 0; i < 20; i++)
            {
                if (unavailable)
                    return (false, warningMessage.Contains("locked") ? "LOCKED BY SERVER" : "NOT AVAILABLE");

                if (string.Equals(_bot.Map.Name, target, StringComparison.OrdinalIgnoreCase))
                    return (true, "LIVE OPEN");

                await Task.Delay(200);
            }

            return (false, "UNCONFIRMED");
        }
        finally
        {
            _bot.Events.ExtensionPacketReceived -= OnPacket;
        }
    }

    private void SetStatus(string message)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (StatusText != null)
                StatusText.Text = message;
        });
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        try
        {
            StrongReferenceMessenger.Default.UnregisterAll(this);
        }
        catch { }

        try
        {
            _liveBatchCts?.Cancel();
            _liveBatchCts?.Dispose();
        }
        catch { }

        try
        {
            _cts.Cancel();
            _cts.Dispose();
        }
        catch { }

        _liveProbeLock.Dispose();
        _progressLock.Dispose();
    }
}

public sealed class EventScriptItem
{
    private static readonly IBrush _mainBrush = new SolidColorBrush(Color.Parse("#1D4ED8"));
    private static readonly IBrush _storyBrush = new SolidColorBrush(Color.Parse("#7C3AED"));
    private static readonly IBrush _mergeBrush = new SolidColorBrush(Color.Parse("#0F766E"));

    public string DisplayName { get; }
    public string RelativePath { get; }
    public string FullPath { get; }
    public bool IsFeatured { get; }
    public DateTime LastWriteLocal { get; }
    public string CategoryTag { get; }

    public bool HasCategoryTag => !string.IsNullOrEmpty(CategoryTag);
    public bool IsRecentlyUpdated => LastWriteLocal != DateTime.MinValue && (DateTime.Now - LastWriteLocal).TotalDays <= 14;
    public IBrush CategoryBrush => CategoryTag switch
    {
        "MAIN" => _mainBrush,
        "STORY" => _storyBrush,
        _ => _mergeBrush
    };

    public EventScriptItem(
        string displayName,
        string relativePath,
        string fullPath,
        bool isFeatured,
        DateTime lastWriteLocal,
        string categoryTag)
    {
        DisplayName = displayName;
        RelativePath = relativePath;
        FullPath = fullPath;
        IsFeatured = isFeatured;
        LastWriteLocal = lastWriteLocal;
        CategoryTag = categoryTag;
    }
}

public sealed class EventCardItem : INotifyPropertyChanged
{
    private static readonly IBrush _activeBrush = new SolidColorBrush(Color.Parse("#2E7D32"));
    private static readonly IBrush _nextBrush = new SolidColorBrush(Color.Parse("#B45309"));
    private static readonly IBrush _carryOverBrush = new SolidColorBrush(Color.Parse("#0369A1"));
    private static readonly IBrush _offBrush = new SolidColorBrush(Color.Parse("#475569"));
    private static readonly IBrush _liveOpenBrush = new SolidColorBrush(Color.Parse("#0F766E"));
    private static readonly IBrush _liveLockedBrush = new SolidColorBrush(Color.Parse("#B91C1C"));

    private static readonly IBrush _progressDoneBrush = new SolidColorBrush(Color.Parse("#15803D"));
    private static readonly IBrush _progressUpdateBrush = new SolidColorBrush(Color.Parse("#EA580C"));
    private static readonly IBrush _progressPartialBrush = new SolidColorBrush(Color.Parse("#B45309"));
    private static readonly IBrush _progressNewBrush = new SolidColorBrush(Color.Parse("#1D4ED8"));
    private static readonly IBrush _progressNeutralBrush = new SolidColorBrush(Color.Parse("#475569"));

    private bool _isExpanded;
    private bool _isProgressExpanded;
    private bool _isCheckingLive;
    private bool _hasLiveStatus;
    private bool _isLiveOpen;
    private bool _isLiveReleaseFeatured;
    private int _upstreamMissingCount;
    private int _upstreamOutdatedCount;
    private string _liveText = string.Empty;

    private bool _isLoggedIn;
    private int _totalQuests;
    private int _completedQuests;
    private int _totalChapters;
    private int _completedChapters;
    private bool _hasNewChapterUpdate;
    private List<EventChapterProgress> _chapters = [];

    public AqwEventDefinition Definition { get; }
    public string Name => Definition.Name;
    public string Highlights => Definition.Highlights;
    public string MonthLabel { get; }
    public bool IsActiveThisMonth { get; }
    public bool IsCarryOver { get; }
    public bool IsNextMonth { get; }
    public string FolderFullPath { get; }
    public bool HasFolder => !string.IsNullOrEmpty(FolderFullPath) && Directory.Exists(FolderFullPath);
    public List<EventScriptItem> Scripts { get; }
    public DateTime LatestScriptWriteLocal { get; }
    public string LatestScriptFileName { get; }
    public List<TrackedChapterDefinition> ChapterDefinitions { get; }
    public string PrimaryFullPath { get; }

    public bool IsRecentlyUpdated => LatestScriptWriteLocal != DateTime.MinValue
        && (DateTime.Now - LatestScriptWriteLocal).TotalDays <= 14;
    public string RecentlyUpdatedBadgeText => LatestScriptWriteLocal != DateTime.MinValue
        ? $"UPDATED {LatestScriptWriteLocal:dd MMM}"
        : string.Empty;

    public bool HasPrimaryScript => !string.IsNullOrEmpty(PrimaryFullPath);
    public bool HasAnyScripts => Scripts.Count > 0;
    public bool HasTrackedQuests => _totalQuests > 0;
    public bool IsLoggedIn => _isLoggedIn;
    public int TotalQuests => _totalQuests;
    public int CompletedQuests => _completedQuests;
    public int RemainingQuests => Math.Max(0, _totalQuests - _completedQuests);
    public bool HasMissingQuests => _isLoggedIn && RemainingQuests > 0;
    public int TotalChapters => _totalChapters;
    public int CompletedChapters => _completedChapters;
    public bool IsAllCompleted => HasTrackedQuests && _isLoggedIn && RemainingQuests == 0;
    public bool HasNewChapterUpdate => _hasNewChapterUpdate;
    public double ProgressPercent => _totalQuests > 0 && _isLoggedIn ? Math.Round(100.0 * _completedQuests / _totalQuests, 1) : 0;
    public List<EventChapterProgress> Chapters => _chapters;

    public string JoinLabel => string.IsNullOrWhiteSpace(Definition.HubMap) ? "Join" : $"/join {Definition.HubMap}";

    public string MetaSummary => LatestScriptWriteLocal != DateTime.MinValue
        ? $"Map: /{Definition.HubMap}  •  {Scripts.Count} script  •  Update: {LatestScriptWriteLocal:dd MMM yyyy} ({LatestScriptFileName})"
        : $"Map: /{Definition.HubMap}  •  {Scripts.Count} script lokal  •  Folder: {Definition.ScriptFolder}";

    public IBrush StatusBrush => IsCarryOver
        ? _carryOverBrush
        : (IsActiveThisMonth ? _activeBrush : (IsNextMonth ? _nextBrush : _offBrush));

    public string StatusText => IsCarryOver
        ? "CARRY-OVER"
        : (IsActiveThisMonth ? "ACTIVE" : (IsNextMonth ? "NEXT MONTH" : "OFF-SEASON"));

    public bool HasLiveStatus => _hasLiveStatus;
    public string LiveText => _liveText;
    public IBrush LiveBrush => _isLiveOpen ? _liveOpenBrush : _liveLockedBrush;

    public bool IsLiveReleaseFeatured
    {
        get => _isLiveReleaseFeatured;
        set
        {
            if (_isLiveReleaseFeatured == value)
                return;
            _isLiveReleaseFeatured = value;
            OnPropertyChanged();
        }
    }

    public string LiveReleaseBadgeText => "LIVE RELEASE";

    public bool HasNewUpstreamScripts => _upstreamMissingCount > 0 || _upstreamOutdatedCount > 0;

    public string UpstreamBadgeText
    {
        get
        {
            if (_upstreamMissingCount > 0 && _upstreamOutdatedCount > 0)
                return $"+{_upstreamMissingCount} BARU • {_upstreamOutdatedCount} UPDATE";
            if (_upstreamMissingCount > 0)
                return $"+{_upstreamMissingCount} SCRIPT BARU";
            if (_upstreamOutdatedCount > 0)
                return $"{_upstreamOutdatedCount} SCRIPT UPDATE";
            return string.Empty;
        }
    }

    public string ProgressBadgeText
    {
        get
        {
            if (!HasTrackedQuests)
                return "NO STORY QUEST";
            if (!_isLoggedIn)
                return $"LOGIN ({_totalQuests} QUEST)";
            if (IsAllCompleted)
                return $"SELESAI ({_completedQuests}/{_totalQuests})";
            if (_hasNewChapterUpdate)
                return $"ADA UPDATE • KURANG {RemainingQuests}";
            if (_completedQuests == 0)
                return $"BELUM MULAI (0/{_totalQuests})";
            return $"KURANG {RemainingQuests} QUEST ({_completedQuests}/{_totalQuests})";
        }
    }

    public IBrush ProgressBadgeBrush
    {
        get
        {
            if (!HasTrackedQuests || !_isLoggedIn)
                return _progressNeutralBrush;
            if (IsAllCompleted)
                return _progressDoneBrush;
            if (_hasNewChapterUpdate)
                return _progressUpdateBrush;
            if (_completedQuests == 0)
                return _progressNewBrush;
            return _progressPartialBrush;
        }
    }

    public IBrush ProgressBarBrush
    {
        get
        {
            if (IsAllCompleted)
                return _progressDoneBrush;
            if (_hasNewChapterUpdate)
                return _progressUpdateBrush;
            return _progressPartialBrush;
        }
    }

    public string ProgressSummaryText
    {
        get
        {
            if (!HasTrackedQuests)
                return string.Empty;

            if (!_isLoggedIn)
                return $"Login karakter untuk mengecek progress {_totalQuests} quest ({_totalChapters} chapter)";

            if (IsAllCompleted)
                return $"Semua {_totalQuests} quest ({_totalChapters} chapter) sudah selesai!";

            int remChapters = Math.Max(0, _totalChapters - _completedChapters);
            if (_hasNewChapterUpdate)
                return $"Ada chapter baru / belum selesai: {_completedQuests}/{_totalQuests} quest • Kurang {RemainingQuests} quest lagi ({remChapters} chapter)";

            return $"Progress story: {_completedQuests}/{_totalQuests} quest ({_completedChapters}/{_totalChapters} chapter selesai • kurang {RemainingQuests} quest)";
        }
    }

    public string ProgressToggleLabel
    {
        get
        {
            if (_isProgressExpanded)
                return "Sembunyikan Progress";
            if (!_isLoggedIn)
                return $"Daftar Chapter ({_totalChapters})";
            if (IsAllCompleted)
                return "Progress (Selesai ✓)";
            return $"Progress (Kurang {RemainingQuests})";
        }
    }

    public bool CanCheckLive => !string.IsNullOrWhiteSpace(Definition.HubMap) && !_isCheckingLive;

    public bool IsCheckingLive
    {
        get => _isCheckingLive;
        set
        {
            if (_isCheckingLive == value)
                return;
            _isCheckingLive = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CanCheckLive));
        }
    }

    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (_isExpanded == value)
                return;
            _isExpanded = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ScriptsToggleLabel));
        }
    }

    public bool IsProgressExpanded
    {
        get => _isProgressExpanded;
        set
        {
            if (_isProgressExpanded == value)
                return;
            _isProgressExpanded = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ProgressToggleLabel));
        }
    }

    public string ScriptsToggleLabel => IsExpanded
        ? $"Hide Scripts ({Scripts.Count})"
        : $"Scripts ({Scripts.Count})";

    public EventCardItem(
        AqwEventDefinition definition,
        int serverYear,
        bool isActiveThisMonth,
        bool isCarryOver,
        bool isNextMonth,
        string folderFullPath,
        List<EventScriptItem> scripts,
        DateTime latestScriptWriteLocal,
        string latestScriptFileName,
        List<TrackedChapterDefinition> chapterDefinitions)
    {
        Definition = definition;
        MonthLabel = AqwEventCatalog.FormatMonths(definition, serverYear);
        IsActiveThisMonth = isActiveThisMonth;
        IsCarryOver = isCarryOver;
        IsNextMonth = isNextMonth;
        FolderFullPath = folderFullPath;
        Scripts = scripts;
        LatestScriptWriteLocal = latestScriptWriteLocal;
        LatestScriptFileName = latestScriptFileName;
        ChapterDefinitions = chapterDefinitions;

        EventScriptItem? primary = null;
        if (!string.IsNullOrWhiteSpace(definition.PrimaryScript))
        {
            primary = scripts.FirstOrDefault(s =>
                string.Equals(s.RelativePath, definition.PrimaryScript, StringComparison.OrdinalIgnoreCase));
        }
        primary ??= scripts.FirstOrDefault(s => s.IsFeatured) ?? scripts.FirstOrDefault();
        PrimaryFullPath = primary?.FullPath ?? string.Empty;
    }

    public void ApplyProgress(EventProgressSnapshot snapshot)
    {
        _isLoggedIn = snapshot.IsLoggedIn;
        _totalQuests = snapshot.TotalQuests;
        _completedQuests = snapshot.CompletedQuests;
        _totalChapters = snapshot.TotalChapters;
        _completedChapters = snapshot.CompletedChapters;
        _hasNewChapterUpdate = snapshot.HasNewChapterUpdate;
        _chapters = snapshot.Chapters;

        OnPropertyChanged(nameof(HasTrackedQuests));
        OnPropertyChanged(nameof(IsLoggedIn));
        OnPropertyChanged(nameof(TotalQuests));
        OnPropertyChanged(nameof(CompletedQuests));
        OnPropertyChanged(nameof(RemainingQuests));
        OnPropertyChanged(nameof(HasMissingQuests));
        OnPropertyChanged(nameof(TotalChapters));
        OnPropertyChanged(nameof(CompletedChapters));
        OnPropertyChanged(nameof(IsAllCompleted));
        OnPropertyChanged(nameof(HasNewChapterUpdate));
        OnPropertyChanged(nameof(ProgressPercent));
        OnPropertyChanged(nameof(Chapters));
        OnPropertyChanged(nameof(ProgressBadgeText));
        OnPropertyChanged(nameof(ProgressBadgeBrush));
        OnPropertyChanged(nameof(ProgressBarBrush));
        OnPropertyChanged(nameof(ProgressSummaryText));
        OnPropertyChanged(nameof(ProgressToggleLabel));
    }

    public string BuildMissingQuestsClipboardText()
    {
        List<EventChapterProgress> incomplete = _chapters.Where(c => !c.IsComplete && c.MissingSteps.Count > 0).ToList();
        if (incomplete.Count == 0)
            return string.Empty;

        StringBuilder sb = new();
        sb.AppendLine($"[{Name}] Quest Kurang: {RemainingQuests} ({CompletedQuests}/{TotalQuests} selesai)");
        foreach (EventChapterProgress ch in incomplete)
        {
            sb.AppendLine($"- {ch.ChapterName} (Slot {ch.Slot}: {ch.CompletedCount}/{ch.TotalCount}):");
            foreach (TrackedQuestStep step in ch.MissingSteps)
                sb.AppendLine($"  * [{step.QuestId}] {step.QuestName}");
        }
        return sb.ToString().TrimEnd();
    }

    public void SetUpstreamCounts(int missingCount, int outdatedCount)
    {
        _upstreamMissingCount = missingCount;
        _upstreamOutdatedCount = outdatedCount;
        OnPropertyChanged(nameof(HasNewUpstreamScripts));
        OnPropertyChanged(nameof(UpstreamBadgeText));
    }

    public void SetLiveProbeResult(bool isOpen, string label)
    {
        _hasLiveStatus = true;
        _isLiveOpen = isOpen;
        _liveText = label;
        OnPropertyChanged(nameof(HasLiveStatus));
        OnPropertyChanged(nameof(IsLiveOpen));
        OnPropertyChanged(nameof(LiveText));
        OnPropertyChanged(nameof(LiveBrush));
    }

    public bool IsLiveOpen => _isLiveOpen;

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
