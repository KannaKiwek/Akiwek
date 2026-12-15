using CommunityToolkit.Mvvm.Messaging;
using Skua.Core.Interfaces;
using Skua.Core.Interfaces.Services;
using Skua.Core.Messaging;
using Skua.Core.Models;
using Skua.Core.Models.Items;
using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace Skua.Core.Services;

/// <summary>
/// Periodically snapshots the active account's inventory, bank, currency, and daily/weekly quest completion
/// to %APPDATA%\VibeSkua\vault_snapshots and daily_snapshots for KannaKiwek Manager's Empire Vault and Daily Matrix.
/// </summary>
public sealed class VaultSnapshotService : IVaultSnapshotService
{
    private static readonly JsonSerializerOptions _jsonOptions = new() { WriteIndented = false };
    private static readonly int[] _trackedQuestIds = AqwDailyCatalog.Quests.Select(q => q.Id).ToArray();

    private readonly Lazy<IScriptPlayer> _lazyPlayer;
    private readonly Lazy<IScriptInventory> _lazyInventory;
    private readonly Lazy<IScriptBank> _lazyBank;
    private readonly Lazy<IScriptQuest> _lazyQuest;
    private readonly Lazy<IScriptServers> _lazyServers;
    private readonly Lazy<IFlashUtil> _lazyFlash;

    private readonly object _lifecycleLock = new();
    private readonly SemaphoreSlim _dailyGate = new(1, 1);
    private CancellationTokenSource? _cts;
    private bool _isRunning;
    private DateTime _lastVaultWriteUtc = DateTime.MinValue;
    private DateTime _lastDailyCheckUtc = DateTime.MinValue;
    private string _lastCheckedUser = string.Empty;

    public VaultSnapshotService(
        Lazy<IScriptPlayer> player,
        Lazy<IScriptInventory> inventory,
        Lazy<IScriptBank> bank,
        Lazy<IScriptQuest> quest,
        Lazy<IScriptServers> servers,
        Lazy<IFlashUtil> flash)
    {
        _lazyPlayer = player;
        _lazyInventory = inventory;
        _lazyBank = bank;
        _lazyQuest = quest;
        _lazyServers = servers;
        _lazyFlash = flash;

        StrongReferenceMessenger.Default.Register<VaultSnapshotService, BankLoadedMessage, int>(
            this, (int)MessageChannels.GameEvents, (r, _) => r.ScheduleVaultCapture(300));
        StrongReferenceMessenger.Default.Register<VaultSnapshotService, ItemDroppedMessage, int>(
            this, (int)MessageChannels.GameEvents, (r, _) => r.ScheduleVaultCapture(1500));
        StrongReferenceMessenger.Default.Register<VaultSnapshotService, ItemAddedToBankMessage, int>(
            this, (int)MessageChannels.GameEvents, (r, _) => r.ScheduleVaultCapture(500));
        StrongReferenceMessenger.Default.Register<VaultSnapshotService, ItemBoughtMessage, int>(
            this, (int)MessageChannels.GameEvents, (r, _) => r.ScheduleVaultCapture(600));
        StrongReferenceMessenger.Default.Register<VaultSnapshotService, QuestTurninMessage, int>(
            this, (int)MessageChannels.GameEvents, (r, _) => r.OnQuestTurnIn());
        StrongReferenceMessenger.Default.Register<VaultSnapshotService, ScriptStoppedMessage, int>(
            this, (int)MessageChannels.ScriptStatus, (r, _) => r.OnScriptStopped());
        StrongReferenceMessenger.Default.Register<VaultSnapshotService, LogoutMessage, int>(
            this, (int)MessageChannels.GameEvents, (r, _) => r.CaptureVaultNow());
    }

    private static string VaultDir => Path.Combine(ClientFileSources.SkuaDIR, "vault_snapshots");
    private static string DailyDir => Path.Combine(ClientFileSources.SkuaDIR, "daily_snapshots");

    public void Start()
    {
        lock (_lifecycleLock)
        {
            if (_isRunning)
                return;
            _isRunning = true;
            _cts = new CancellationTokenSource();
            _ = Task.Run(() => BackgroundLoopAsync(_cts.Token));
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

        try { CaptureVaultNow(); } catch { }
        try { cts?.Cancel(); } catch { }
        try { cts?.Dispose(); } catch { }
    }

    private void OnQuestTurnIn()
    {
        ScheduleVaultCapture(600);
        if (!_isRunning)
            return;
        _ = Task.Run(async () =>
        {
            await Task.Delay(1200).ConfigureAwait(false);
            await RefreshDailyQuestsNowAsync().ConfigureAwait(false);
        });
    }

    private void OnScriptStopped()
    {
        ScheduleVaultCapture(500);
        if (!_isRunning)
            return;
        _ = Task.Run(() => RefreshDailyQuestsNowAsync());
    }

    private void ScheduleVaultCapture(int delayMs)
    {
        if (!_isRunning)
            return;

        _ = Task.Run(async () =>
        {
            await Task.Delay(delayMs).ConfigureAwait(false);
            CaptureVaultNow();
        });
    }

    private async Task BackgroundLoopAsync(CancellationToken token)
    {
        using PeriodicTimer timer = new(TimeSpan.FromSeconds(10));
        try
        {
            while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false))
            {
                try
                {
                    IScriptPlayer player = _lazyPlayer.Value;
                    IFlashUtil flash = _lazyFlash.Value;
                    if ((!player.LoggedIn && !player.Playing) || !flash.IsWorldLoaded || player.Level <= 0)
                        continue;

                    string username = player.Username ?? string.Empty;
                    if (string.IsNullOrWhiteSpace(username) || username == "loginInfo.strUsername")
                        continue;

                    if ((DateTime.UtcNow - _lastVaultWriteUtc).TotalSeconds >= 20)
                        CaptureVaultNow();

                    bool userChanged = !string.Equals(_lastCheckedUser, username, StringComparison.OrdinalIgnoreCase);
                    if (userChanged || (DateTime.UtcNow - _lastDailyCheckUtc).TotalMinutes >= 10)
                    {
                        await RefreshDailyQuestsNowAsync().ConfigureAwait(false);
                    }
                }
                catch
                {
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    public void CaptureVaultNow()
    {
        try
        {
            IScriptPlayer player = _lazyPlayer.Value;
            IFlashUtil flash = _lazyFlash.Value;
            if ((!player.LoggedIn && !player.Playing) || !flash.IsWorldLoaded || player.Level <= 0)
                return;

            string username = player.Username ?? string.Empty;
            if (string.IsNullOrWhiteSpace(username) || username == "loginInfo.strUsername")
                return;

            IScriptInventory inv = _lazyInventory.Value;
            IScriptBank bank = _lazyBank.Value;
            IScriptServers servers = _lazyServers.Value;

            List<InventoryItem> bagItems = inv.Items?.ToList() ?? new();
            List<InventoryItem> bankItems = bank.Items?.ToList() ?? new();

            Directory.CreateDirectory(VaultDir);
            string filePath = Path.Combine(VaultDir, $"{AqwDailyCatalog.SanitizeFileName(username)}.json");

            List<VaultItemEntry> combinedItems = new(bagItems.Count + bankItems.Count);
            HashSet<int> bagIds = new();
            foreach (InventoryItem item in bagItems)
            {
                bagIds.Add(item.ID);
                combinedItems.Add(ToEntry(item, "Bag"));
            }

            if (bankItems.Count > 0)
            {
                foreach (InventoryItem item in bankItems)
                    combinedItems.Add(ToEntry(item, "Bank"));
            }
            else if (File.Exists(filePath))
            {
                // Bank has not been opened in this session; preserve previously captured Bank entries
                // minus items currently sitting in Bag so moved items are never double-counted.
                try
                {
                    AccountVaultSnapshot? prev = JsonSerializer.Deserialize<AccountVaultSnapshot>(File.ReadAllText(filePath), _jsonOptions);
                    if (prev?.Items != null)
                    {
                        foreach (VaultItemEntry prevItem in prev.Items)
                        {
                            if (prevItem.Location == "Bank" && !bagIds.Contains(prevItem.ID))
                                combinedItems.Add(prevItem);
                        }
                    }
                }
                catch { }
            }

            int preservedBankCount = bankItems.Count > 0 ? bankItems.Count : combinedItems.Count(x => x.Location == "Bank");
            AccountVaultSnapshot snapshot = new()
            {
                Username = username,
                Server = servers.LastName ?? string.Empty,
                LastUpdatedUtc = DateTime.UtcNow,
                Level = player.Level,
                Gold = player.Gold,
                Coins = player.Coins,
                CurrentClass = player.CurrentClass?.Name ?? "None",
                CurrentClassRank = player.CurrentClassRank,
                InventorySpace = inv.Slots,
                InventoryUsed = inv.UsedSlots,
                BankCount = Math.Max(bank.UsedSlots, preservedBankCount),
                IsMember = player.IsMember,
                Items = combinedItems
            };

            string tmp = $"{filePath}.{Environment.ProcessId}.tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(snapshot, _jsonOptions), Encoding.UTF8);
            File.Move(tmp, filePath, overwrite: true);
            _lastVaultWriteUtc = DateTime.UtcNow;
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"[VaultSnapshot] Capture error: {ex.Message}");
        }
    }

    public async Task RefreshDailyQuestsNowAsync()
    {
        if (!await _dailyGate.WaitAsync(0).ConfigureAwait(false))
            return;

        try
        {
            IScriptPlayer player = _lazyPlayer.Value;
            IFlashUtil flash = _lazyFlash.Value;
            if ((!player.LoggedIn && !player.Playing) || !flash.IsWorldLoaded || player.Level <= 0)
                return;

            string username = player.Username ?? string.Empty;
            if (string.IsNullOrWhiteSpace(username) || username == "loginInfo.strUsername")
                return;

            IScriptQuest quests = _lazyQuest.Value;
            bool isMember = player.IsMember;

            await Task.Run(() =>
            {
                try
                {
                    if (!_trackedQuestIds.All(id => quests.Tree.Any(q => q.ID == id)))
                    {
                        quests.Load(_trackedQuestIds);
                        Thread.Sleep(600);
                    }
                }
                catch { }

                List<int> completed = new();
                int looValue = 0;
                try { looValue = flash.CallGameFunction<int>("world.getQuestValue", 327); } catch { }

                foreach (int qid in _trackedQuestIds)
                {
                    try
                    {
                        bool done = quests.IsDailyComplete(qid);
                        if (!done && qid >= 7156 && qid <= 7165 && looValue >= (qid - 7156 + 1))
                            done = true;

                        if (done)
                            completed.Add(qid);
                    }
                    catch { }
                }

                Directory.CreateDirectory(DailyDir);
                string filePath = Path.Combine(DailyDir, $"{AqwDailyCatalog.SanitizeFileName(username)}.json");
                AccountDailySnapshot snap = new()
                {
                    Username = username,
                    IsMember = isMember,
                    CheckedAtUtc = DateTime.UtcNow,
                    CompletedQuestIds = completed,
                    LooProgressValue = looValue
                };

                string tmp = $"{filePath}.{Environment.ProcessId}.tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(snap, _jsonOptions), Encoding.UTF8);
                File.Move(tmp, filePath, overwrite: true);

                _lastCheckedUser = username;
                _lastDailyCheckUtc = DateTime.UtcNow;
            }).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"[VaultSnapshot] Daily refresh error: {ex.Message}");
        }
        finally
        {
            _dailyGate.Release();
        }
    }

    private static VaultItemEntry ToEntry(InventoryItem item, string location) => new()
    {
        ID = item.ID,
        Name = item.Name ?? string.Empty,
        Quantity = item.Quantity,
        MaxStack = item.MaxStack,
        Location = location,
        Coins = item.Coins,
        Upgrade = item.Upgrade,
        Category = item.CategoryString ?? string.Empty,
        Equipped = item.Equipped
    };

    public void Dispose()
    {
        Stop();
        StrongReferenceMessenger.Default.UnregisterAll(this);
        _dailyGate.Dispose();
    }
}
