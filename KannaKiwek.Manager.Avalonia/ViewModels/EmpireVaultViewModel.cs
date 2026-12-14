using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Skua.Core.Interfaces;
using Skua.Core.Messaging;
using Skua.Core.Models;
using Skua.Core.Models.Native;
using Skua.Core.Utils;
using Skua.Manager.Avalonia.Services;
using Skua.Shared.Avalonia.ViewModels;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Skua.Manager.Avalonia.ViewModels;

public sealed class VaultResultRow
{
    public string Username { get; set; } = string.Empty;
    public string PrimaryText { get; set; } = string.Empty;
    public string SecondaryText { get; set; } = string.Empty;
    public string LocationBadge { get; set; } = string.Empty;
    public string QuantityText { get; set; } = string.Empty;
    public string ExtraText { get; set; } = string.Empty;
    public string LastSyncText { get; set; } = string.Empty;
    public bool IsAcTagged { get; set; }
    public bool CanLaunch { get; set; }
}

public sealed partial class EmpireVaultViewModel : BotControlViewModelBase, IDisposable
{
    private readonly ISettingsService _settingsService;
    private readonly IDialogService _dialogService;
    private readonly List<AccountVaultSnapshot> _snapshots = new();
    private FileSystemWatcher? _watcher;
    private Timer? _debounceTimer;

    public EmpireVaultViewModel(ISettingsService settingsService, IDialogService dialogService) : base("Vault")
    {
        _settingsService = settingsService;
        _dialogService = dialogService;
        SetupWatcher();
        ReloadSnapshots();
    }

    public string[] LocationModes { get; } =
    [
        "All Locations",
        "Bag Only",
        "Bank Only",
        "Account Overview"
    ];

    [ObservableProperty]
    private string _searchQuery = string.Empty;

    [ObservableProperty]
    private int _selectedLocationIndex = 0;

    [ObservableProperty]
    private bool _acTaggedOnly;

    [ObservableProperty]
    private bool _showMissingAccounts;

    [ObservableProperty]
    private int _indexedAccountsCount;

    [ObservableProperty]
    private string _totalGoldText = "0";

    [ObservableProperty]
    private string _totalCoinsText = "0";

    [ObservableProperty]
    private string _matchingSummaryText = "Showing account overview";

    public ObservableCollection<VaultResultRow> Results { get; } = new();

    partial void OnSearchQueryChanged(string value) => ApplyFilter();
    partial void OnSelectedLocationIndexChanged(int value) => ApplyFilter();
    partial void OnAcTaggedOnlyChanged(bool value) => ApplyFilter();
    partial void OnShowMissingAccountsChanged(bool value) => ApplyFilter();

    [RelayCommand]
    private void Refresh()
    {
        ReloadSnapshots();
    }

    [RelayCommand]
    private void LaunchAccount(string? username)
    {
        if (string.IsNullOrWhiteSpace(username))
            return;

        try
        {
            Dictionary<string, AccountData>? accs = _settingsService.Get<Dictionary<string, AccountData>>("ManagedAccounts");
            KeyValuePair<string, AccountData> matched = accs != null
                ? accs.FirstOrDefault(kv => string.Equals(kv.Key, username, StringComparison.OrdinalIgnoreCase))
                : default;
            if (string.IsNullOrWhiteSpace(matched.Key) || matched.Value == null)
            {
                _dialogService.ShowMessageBox($"Account '{username}' is not in Managed Accounts.", "Launch Account");
                return;
            }

            string exe = SkuaExecutableLocator.ExecutablePath;
            if (string.IsNullOrWhiteSpace(exe) || !File.Exists(exe))
            {
                _dialogService.ShowMessageBox($"KannaKiwek executable not found: {exe}", "Launch Error");
                return;
            }

            string actualUser = matched.Key;
            AccountData data = matched.Value;
            string password = CryptoUtils.Decrypt(data.Password ?? string.Empty);

            string lastServer = _settingsService.Get("LastServer", "Twilly");
            ProcessStartInfo psi = new()
            {
                FileName = exe,
                WorkingDirectory = SkuaExecutableLocator.WorkingDirectory
            };
            psi.ArgumentList.Add("-u");
            psi.ArgumentList.Add(actualUser);
            psi.ArgumentList.Add("-p");
            psi.ArgumentList.Add(password);
            if (!string.IsNullOrWhiteSpace(lastServer))
            {
                psi.ArgumentList.Add("-s");
                psi.ArgumentList.Add(lastServer);
            }
            if (_settingsService.Get("syncTheme", false))
            {
                string? theme = _settingsService.Get<string>("CurrentTheme");
                if (!string.IsNullOrWhiteSpace(theme))
                {
                    psi.ArgumentList.Add("--use-theme");
                    psi.ArgumentList.Add(theme);
                }
            }

            Process? proc = Process.Start(psi);
            if (proc != null)
            {
                string display = !string.IsNullOrWhiteSpace(data.DisplayName) ? data.DisplayName : actualUser;
                StrongReferenceMessenger.Default.Send(new AddProcessMessage(proc, display));
            }
        }
        catch (Exception ex)
        {
            _dialogService.ShowMessageBox($"Failed to launch '{username}': {ex.Message}", "Launch Error");
        }
    }

    private void SetupWatcher()
    {
        try
        {
            string dir = Path.Combine(ClientFileSources.SkuaDIR, "vault_snapshots");
            Directory.CreateDirectory(dir);
            _watcher = new FileSystemWatcher(dir, "*.json")
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.CreationTime,
                EnableRaisingEvents = true
            };
            _watcher.Changed += (_, _) => DebounceReload();
            _watcher.Created += (_, _) => DebounceReload();
            _watcher.Renamed += (_, _) => DebounceReload();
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
        string dir = Path.Combine(ClientFileSources.SkuaDIR, "vault_snapshots");
        if (Directory.Exists(dir))
        {
            if (KannaKiwekRustBridge.TryLoadVaultSnapshots(dir, out List<AccountVaultSnapshot> fastSnaps))
            {
                _snapshots.AddRange(fastSnaps);
            }
            else
            {
                foreach (string file in Directory.GetFiles(dir, "*.json"))
                {
                    try
                    {
                        using FileStream fs = new(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                        AccountVaultSnapshot? snap = JsonSerializer.Deserialize<AccountVaultSnapshot>(fs);
                        if (snap != null && !string.IsNullOrWhiteSpace(snap.Username))
                            _snapshots.Add(snap);
                    }
                    catch
                    {
                    }
                }
            }
        }

        IndexedAccountsCount = _snapshots.Count;
        long totalGold = _snapshots.Sum(s => (long)Math.Max(0, s.Gold));
        long totalCoins = _snapshots.Sum(s => (long)Math.Max(0, s.Coins));
        TotalGoldText = FormatCompactNumber(totalGold);
        TotalCoinsText = totalCoins.ToString("N0");

        ApplyFilter();
    }

    private void ApplyFilter()
    {
        Results.Clear();
        Dictionary<string, AccountData>? managed = _settingsService.Get<Dictionary<string, AccountData>>("ManagedAccounts");
        bool HasManagedAccount(string u) => managed != null && managed.Keys.Any(k => string.Equals(k, u, StringComparison.OrdinalIgnoreCase));

        string query = SearchQuery.Trim();
        bool overviewOnly = SelectedLocationIndex == 3 || string.IsNullOrEmpty(query);

        if (overviewOnly)
        {
            IEnumerable<AccountVaultSnapshot> rows = _snapshots
                .OrderByDescending(s => s.LastUpdatedUtc);

            if (!string.IsNullOrEmpty(query))
            {
                rows = rows.Where(s =>
                    s.Username.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                    s.CurrentClass.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                    s.Server.Contains(query, StringComparison.OrdinalIgnoreCase));
            }

            foreach (AccountVaultSnapshot s in rows)
            {
                Results.Add(new VaultResultRow
                {
                    Username = s.Username,
                    PrimaryText = s.Username,
                    SecondaryText = $"{s.CurrentClass} (Lv.{s.Level}, R{s.CurrentClassRank}) • {s.Server}",
                    LocationBadge = s.IsMember ? "MEMBER" : "FREE",
                    QuantityText = $"{s.Gold:N0}g | {s.Coins:N0} AC",
                    ExtraText = $"Bag {s.InventoryUsed}/{s.InventorySpace} • Bank {s.BankCount}",
                    LastSyncText = FormatRelativeTime(s.LastUpdatedUtc),
                    IsAcTagged = s.Coins > 0,
                    CanLaunch = HasManagedAccount(s.Username)
                });
            }

            MatchingSummaryText = $"{Results.Count} account snapshot(s) indexed";
            return;
        }

        bool isIdQuery = int.TryParse(query, out int targetItemId);
        long grandTotalQty = 0;
        int matchedAccounts = 0;
        HashSet<string> accountsWithHit = new(StringComparer.OrdinalIgnoreCase);

        foreach (AccountVaultSnapshot s in _snapshots.OrderBy(x => x.Username, StringComparer.OrdinalIgnoreCase))
        {
            IEnumerable<VaultItemEntry> items = s.Items;
            if (SelectedLocationIndex == 1)
                items = items.Where(i => i.Location == "Bag");
            else if (SelectedLocationIndex == 2)
                items = items.Where(i => i.Location == "Bank");

            if (AcTaggedOnly)
                items = items.Where(i => i.Coins);

            List<VaultItemEntry> matches = items.Where(i =>
                (isIdQuery && i.ID == targetItemId) ||
                i.Name.Contains(query, StringComparison.OrdinalIgnoreCase)).ToList();

            if (matches.Count > 0)
            {
                matchedAccounts++;
                accountsWithHit.Add(s.Username);
            }

            foreach (VaultItemEntry item in matches.OrderByDescending(x => x.Quantity))
            {
                grandTotalQty += item.Quantity;
                Results.Add(new VaultResultRow
                {
                    Username = s.Username,
                    PrimaryText = item.Name,
                    SecondaryText = $"{s.Username} • ID #{item.ID} ({item.Category})",
                    LocationBadge = item.Location.ToUpperInvariant(),
                    QuantityText = item.MaxStack > 1 ? $"{item.Quantity:N0} / {item.MaxStack:N0}" : $"{item.Quantity:N0}",
                    ExtraText = item.Coins ? "AC Tagged" : (item.Upgrade ? "Member" : "Normal"),
                    LastSyncText = FormatRelativeTime(s.LastUpdatedUtc),
                    IsAcTagged = item.Coins,
                    CanLaunch = HasManagedAccount(s.Username)
                });
            }
        }

        if (ShowMissingAccounts)
        {
            foreach (AccountVaultSnapshot s in _snapshots.OrderBy(x => x.Username, StringComparer.OrdinalIgnoreCase))
            {
                if (accountsWithHit.Contains(s.Username))
                    continue;
                Results.Add(new VaultResultRow
                {
                    Username = s.Username,
                    PrimaryText = $"(Missing) {query}",
                    SecondaryText = $"{s.Username} • 0 found",
                    LocationBadge = "NONE",
                    QuantityText = "0",
                    ExtraText = $"Bag {s.InventoryUsed}/{s.InventorySpace}",
                    LastSyncText = FormatRelativeTime(s.LastUpdatedUtc),
                    CanLaunch = HasManagedAccount(s.Username)
                });
            }
        }

        MatchingSummaryText = $"Found {grandTotalQty:N0} total across {matchedAccounts}/{_snapshots.Count} accounts";
    }

    private static string FormatCompactNumber(long value)
    {
        if (value >= 1_000_000_000) return $"{value / 1_000_000_000.0:F2}B";
        if (value >= 1_000_000) return $"{value / 1_000_000.0:F2}M";
        if (value >= 1_000) return $"{value / 1_000.0:F1}K";
        return value.ToString("N0");
    }

    private static string FormatRelativeTime(DateTime utc)
    {
        if (utc == default) return "Never";
        TimeSpan age = DateTime.UtcNow - utc;
        if (age.TotalSeconds < 60) return "Just now";
        if (age.TotalMinutes < 60) return $"{(int)age.TotalMinutes}m ago";
        if (age.TotalHours < 24) return $"{(int)age.TotalHours}h ago";
        return $"{(int)age.TotalDays}d ago";
    }

    public void Dispose()
    {
        _debounceTimer?.Dispose();
        _watcher?.Dispose();
    }
}
