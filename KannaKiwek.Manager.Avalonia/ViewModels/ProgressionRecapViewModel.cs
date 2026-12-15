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
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace Skua.Manager.Avalonia.ViewModels;

public sealed record RoadmapReagentSpec(string ItemName, int TargetQty);

public sealed record RoadmapGoalSpec(
    string Id,
    string Name,
    string GoalItemName,
    int MinLevel,
    string DefaultScriptRelPath,
    RoadmapReagentSpec[] Reagents,
    bool IsUltraCoreReadiness = false,
    bool IsFullUltraRoster = false)
{
    public override string ToString() => Name;
}

public sealed class RoadmapAccountRow
{
    public string Username { get; set; } = string.Empty;
    public int Level { get; set; }
    public int ProgressPercent { get; set; }
    public string StatusBadge { get; set; } = "FARMING";
    public bool IsReady { get; set; }
    public string MissingSummary { get; set; } = string.Empty;
    public string RecommendedScriptRelPath { get; set; } = string.Empty;
    public string RecommendedScriptLabel => string.IsNullOrWhiteSpace(RecommendedScriptRelPath)
        ? "-"
        : Path.GetFileName(RecommendedScriptRelPath);
}

public sealed class SessionAccountBaseline
{
    [JsonPropertyName("Username")]
    public string Username { get; set; } = string.Empty;

    [JsonPropertyName("Level")]
    public int Level { get; set; }

    [JsonPropertyName("Gold")]
    public int Gold { get; set; }

    [JsonPropertyName("Coins")]
    public int Coins { get; set; }

    [JsonPropertyName("CurrentClass")]
    public string CurrentClass { get; set; } = string.Empty;

    [JsonPropertyName("CurrentClassRank")]
    public int CurrentClassRank { get; set; }

    [JsonPropertyName("ItemQuantities")]
    public Dictionary<string, int> ItemQuantities { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    [JsonPropertyName("SlotValues")]
    public Dictionary<int, int> SlotValues { get; set; } = new();
}

public sealed class SessionBaselineFile
{
    [JsonPropertyName("StartedUtc")]
    public DateTime StartedUtc { get; set; } = DateTime.UtcNow;

    [JsonPropertyName("Accounts")]
    public Dictionary<string, SessionAccountBaseline> Accounts { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class SessionRecapAccountRow
{
    public string Username { get; set; } = string.Empty;
    public string LiveStatus { get; set; } = "Offline";
    public string LevelDeltaText { get; set; } = "Lv.0";
    public string GoldDeltaText { get; set; } = "+0g";
    public string GainsSummary { get; set; } = "Belum ada perubahan item tercatat.";
    public bool HasGains { get; set; }
}

/// <summary>
/// Manager Tab: "Roadmap & Recap"
/// Combines Feature #3 (F2P Account Roadmap & Prerequisite Planner) and Feature #4 (AFK Session Recap & Farming Rate Tracker).
/// </summary>
public sealed partial class ProgressionRecapViewModel : BotControlViewModelBase, IDisposable
{
    private static readonly JsonSerializerOptions _jsonOpts = new() { WriteIndented = true };
    private static string BaselinePath => Path.Combine(ClientFileSources.SkuaDIR, "manager_session_baseline.json");

    private static readonly string[] _f2pBoostWeapons =
    [
        "Dual Necrotic Sword of Doom",
        "Necrotic Sword of Doom",
        "Exalted Apotheosis",
        "Sin of the Abyss",
        "Hollowborn Oblivion Blade",
        "Necrotic Blade of the Underworld",
        "Empowered Blade of Chaos",
        "Burning Blade of Abezeth",
        "Burning Blade"
    ];

    private static readonly Dictionary<string, int> _reagentCapsForEta = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Void Aura"] = 7500,
        ["Legion Token"] = 25000,
        ["Roentgenium of Nulgath"] = 15,
        ["Exalted Crown"] = 10,
        ["Spellscroll"] = 20,
        ["Conquest Wreath"] = 6,
        ["Ezrajal Insignia"] = 24,
        ["Warden Insignia"] = 24,
        ["Engineer Insignia"] = 16,
        ["Champion Drakath Insignia"] = 20,
        ["Tainted Gem"] = 1000,
        ["Dark Crystal Shard"] = 1000,
        ["Diamond of Nulgath"] = 1000,
        ["Totem of Nulgath"] = 100,
        ["Gem of Nulgath"] = 300,
        ["Blood Gem of the Archfiend"] = 100
    };

    private static readonly HashSet<string> _keyUnlockItems = new(StringComparer.OrdinalIgnoreCase)
    {
        "Void Highlord", "Legion Revenant", "Lord Of Order", "Lord of Order", "ArchPaladin",
        "StoneCrusher", "Chaos Avenger", "Verus DoomKnight", "King's Echo", "LightCaster",
        "Dragon of Time", "Arcana Invoker", "Blaze Binder", "Shaman",
        "Necrotic Sword of Doom", "Exalted Apotheosis", "Burning Blade of Abezeth",
        "Blinding Light of Destiny", "Polly Roger", "Cape of Awe", "Awescended"
    };

    private readonly AccountManagerViewModel _accountManager;
    private readonly ArmyOperationsViewModel _armyOps;
    private readonly ArmyQueueViewModel _armyQueue;
    private readonly IDialogService _dialogService;
    private readonly Timer _refreshTimer;
    private SessionBaselineFile _baseline = new();
    private bool _disposed;

    public ProgressionRecapViewModel(
        AccountManagerViewModel accountManager,
        ArmyOperationsViewModel armyOps,
        ArmyQueueViewModel armyQueue,
        IDialogService dialogService) : base("Roadmap & Recap")
    {
        _accountManager = accountManager;
        _armyOps = armyOps;
        _armyQueue = armyQueue;
        _dialogService = dialogService;

        Goals =
        [
            new RoadmapGoalSpec("ultra_all_classes", "Wajib Semua Class Ultra Meta (9 Class F2P Lengkap + Auto Carry)", string.Empty, 80, @"Good\ArchPaladin.cs", [], IsFullUltraRoster: true),
            new RoadmapGoalSpec("ultra_core", "Ultra F2P Core Readiness (Lv80 + AP/LoO/SC + Boost + Enrage)", string.Empty, 80, @"Good\ArchPaladin.cs", [], IsUltraCoreReadiness: true),
            new RoadmapGoalSpec("archpaladin", "ArchPaladin (F2P Tank / Heal)", "ArchPaladin", 50, @"Good\ArchPaladin.cs", []),
            new RoadmapGoalSpec("loo", "Lord of Order (Essential Ultra Support)", "Lord of Order", 50, @"Dailies\LordOfOrder.cs", []),
            new RoadmapGoalSpec("sc", "StoneCrusher (Haste / Buff / Taunt)", "StoneCrusher", 40, @"Other\Classes\REP-based\StoneCrusher.cs", []),
            new RoadmapGoalSpec("vhl", "Void Highlord (Endgame Solo / DPS)", "Void Highlord", 80, @"Nation\VHL\0VoidHighlord.cs",
            [
                new("Roentgenium of Nulgath", 15),
                new("Void Crystal A", 1),
                new("Void Crystal B", 1),
                new("Elders' Blood", 5),
                new("Tainted Gem", 200),
                new("Dark Crystal Shard", 200),
                new("Diamond of Nulgath", 200)
            ]),
            new RoadmapGoalSpec("lr", "Legion Revenant (Endgame AOE / Ultra)", "Legion Revenant", 80, @"Legion\Revenant\0LegionRevenant.cs",
            [
                new("Exalted Crown", 10),
                new("Spellscroll", 20),
                new("Conquest Wreath", 6),
                new("Legion Token", 25000)
            ]),
            new RoadmapGoalSpec("cav", "Chaos Avenger (Champion Drakath Tank)", "Chaos Avenger", 80, @"Chaos\ChaosAvengerPreReqs.cs",
            [
                new("Champion Drakath Insignia", 20),
                new("Fragment of the Queen", 13),
                new("Fragment of Mount Doomskull", 13)
            ]),
            new RoadmapGoalSpec("vdk", "Verus DoomKnight (Endgame Debuff / DPS)", "Verus DoomKnight", 80, @"Other\Classes\VerusDoomKnight.cs", []),
            new RoadmapGoalSpec("nsod", "Necrotic Sword of Doom (+51% All Boost)", "Necrotic Sword of Doom", 80, @"Evil\NSoD\0NecroticSwordOfDoom.cs",
            [
                new("Void Aura", 7500),
                new("Blinding Light of Destiny", 1)
            ]),
            new RoadmapGoalSpec("apotheosis", "Exalted Apotheosis (+51% All TimeInn)", "Exalted Apotheosis", 80, @"Other\Weapons\ExaltedApotheosisPreReqs.cs",
            [
                new("Ezrajal Insignia", 24),
                new("Warden Insignia", 24),
                new("Engineer Insignia", 16),
                new("Exalted Node", 300)
            ])
        ];

        _selectedGoal = Goals[0];
        LoadOrCreateBaseline();
        RefreshAll();

        _refreshTimer = new Timer(_ => Dispatcher.UIThread.Post(RefreshAll), null, 6000, 6000);
    }

    public RoadmapGoalSpec[] Goals { get; }
    public ObservableCollection<RoadmapAccountRow> RoadmapRows { get; } = [];
    public ObservableCollection<SessionRecapAccountRow> RecapRows { get; } = [];

    [ObservableProperty]
    private RoadmapGoalSpec _selectedGoal;

    [ObservableProperty]
    private string _roadmapSummaryText = "Memuat data roadmap...";

    [ObservableProperty]
    private string _roadmapActionStatus = string.Empty;

    [ObservableProperty]
    private string _sessionDurationText = "0m";

    [ObservableProperty]
    private string _totalGoldGainText = "+0g";

    [ObservableProperty]
    private string _totalItemGainText = "+0 item";

    [ObservableProperty]
    private string _totalUnlocksText = "0 unlock";

    [ObservableProperty]
    private string _recapFootnoteText = string.Empty;

    partial void OnSelectedGoalChanged(RoadmapGoalSpec value)
    {
        RebuildRoadmap();
    }

    [RelayCommand]
    public void RefreshAll()
    {
        List<AccountVaultSnapshot> vaults = ArmyLiveIpcHelper.ReadVaultSnapshots();
        List<ArmyMemberTelemetry> live = ArmyLiveIpcHelper.ReadLiveMembers();
        EnsureMissingBaselineAccounts(vaults, live);
        RebuildRoadmap(vaults, live);
        RebuildSessionRecap(vaults, live);
    }

    [RelayCommand]
    private void ResetBaseline()
    {
        List<AccountVaultSnapshot> vaults = ArmyLiveIpcHelper.ReadVaultSnapshots();
        List<ArmyMemberTelemetry> live = ArmyLiveIpcHelper.ReadLiveMembers();
        _baseline = BuildFreshBaseline(vaults, live);
        SaveBaseline();
        RebuildSessionRecap(vaults, live);
        RecapFootnoteText = $"Baseline sesi AFK baru disimpan pada {DateTime.Now:HH:mm:ss}.";
    }

    [RelayCommand]
    private async Task FarmMissingWithCarryAsync()
    {
        if (SelectedGoal == null)
            return;

        if (SelectedGoal.IsFullUltraRoster)
        {
            RoadmapActionStatus = "Memulai antrean Wajib Semua Class Ultra (9 class bertahap + Auto Carry untuk semua akun)...";
            await _armyOps.LaunchMandatoryUltraClassesAsync(launchOfflineAccounts: true);
            RoadmapActionStatus = "Antrean Wajib Semua Class Ultra (+Carry) aktif untuk semua akun!";
            return;
        }

        List<RoadmapAccountRow> missing = RoadmapRows.Where(r => !r.IsReady && !string.IsNullOrWhiteSpace(r.RecommendedScriptRelPath)).ToList();
        if (missing.Count == 0)
        {
            RoadmapActionStatus = $"Semua akun sudah siap/memiliki '{SelectedGoal.Name}'!";
            return;
        }

        List<(string Username, string ScriptFullPath)> jobs = [];
        foreach (RoadmapAccountRow r in missing)
        {
            string full = Path.Combine(ClientFileSources.SkuaScriptsDIR, r.RecommendedScriptRelPath);
            if (File.Exists(full))
                jobs.Add((r.Username, full));
        }

        if (jobs.Count == 0)
        {
            RoadmapActionStatus = "File script farming belum tersedia di folder Scripts.";
            return;
        }

        List<string> readyUsers = RoadmapRows.Where(r => r.IsReady).Select(r => r.Username).ToList();
        RoadmapActionStatus = $"Memulai farm '{SelectedGoal.Name}' untuk {jobs.Count} akun (+{readyUsers.Count} akun Carry)...";
        await _armyOps.LaunchRoadmapFarmWithCarryAsync(SelectedGoal.Name, SelectedGoal.GoalItemName, jobs, readyUsers);
        RoadmapActionStatus = $"Farm '{SelectedGoal.Name}' dikirim ke {jobs.Count} akun (Carry aktif).";
    }

    [RelayCommand]
    private void QueueMissingInArmyQueue()
    {
        if (SelectedGoal == null)
            return;

        List<RoadmapAccountRow> missing = RoadmapRows.Where(r => !r.IsReady && !string.IsNullOrWhiteSpace(r.RecommendedScriptRelPath)).ToList();
        if (missing.Count == 0)
        {
            RoadmapActionStatus = $"Tidak ada akun yang kurang untuk '{SelectedGoal.Name}'.";
            return;
        }

        ArmyQueueStepViewModel step = new($"Roadmap: {SelectedGoal.Name}");
        int added = 0;
        foreach (RoadmapAccountRow r in missing)
        {
            string full = Path.Combine(ClientFileSources.SkuaScriptsDIR, r.RecommendedScriptRelPath);
            if (!File.Exists(full))
                continue;
            step.Members.Add(new ArmyQueueMemberViewModel(r.Username, r.Username, full));
            added++;
        }

        if (added == 0)
        {
            RoadmapActionStatus = "Script tidak ditemukan di folder Scripts.";
            return;
        }

        _armyQueue.Steps.Add(step);
        _armyQueue.SelectedStep = step;
        RoadmapActionStatus = $"Step '{step.Name}' ({added} akun) ditambahkan ke tab Army Queue!";
    }

    public string BuildClipboardRecapReport()
    {
        StringBuilder sb = new();
        sb.AppendLine($"=== KannaKiwek AFK Session Recap ({DateTime.Now:yyyy-MM-dd HH:mm:ss}) ===");
        sb.AppendLine($"Durasi: {SessionDurationText} | Total Gold: {TotalGoldGainText} | Reagents: {TotalItemGainText} | Unlocks: {TotalUnlocksText}");
        sb.AppendLine();
        foreach (SessionRecapAccountRow row in RecapRows)
        {
            sb.AppendLine($"- {row.Username} [{row.LiveStatus}] | {row.LevelDeltaText} | {row.GoldDeltaText}");
            sb.AppendLine($"  {row.GainsSummary}");
        }
        return sb.ToString();
    }

    private void RebuildRoadmap(List<AccountVaultSnapshot>? cachedVaults = null, List<ArmyMemberTelemetry>? cachedLive = null)
    {
        if (SelectedGoal == null)
            return;

        List<AccountVaultSnapshot> vaults = cachedVaults ?? ArmyLiveIpcHelper.ReadVaultSnapshots();
        List<ArmyMemberTelemetry> live = cachedLive ?? ArmyLiveIpcHelper.ReadLiveMembers();

        Dictionary<string, AccountVaultSnapshot> snapByUser = vaults
            .GroupBy(s => s.Username, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.LastUpdatedUtc).First(), StringComparer.OrdinalIgnoreCase);

        Dictionary<string, ArmyMemberTelemetry> liveByUser = live
            .GroupBy(m => m.Username, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.LastHeartbeatUtc).First(), StringComparer.OrdinalIgnoreCase);

        HashSet<string> allUsers = new(StringComparer.OrdinalIgnoreCase);
        foreach (string u in snapByUser.Keys) allUsers.Add(u);
        foreach (string u in liveByUser.Keys) allUsers.Add(u);
        foreach (var a in _accountManager.Accounts)
        {
            if (!string.IsNullOrWhiteSpace(a.Username))
                allUsers.Add(a.Username);
        }

        List<RoadmapAccountRow> rows = [];
        foreach (string user in allUsers)
        {
            snapByUser.TryGetValue(user, out AccountVaultSnapshot? snap);
            liveByUser.TryGetValue(user, out ArmyMemberTelemetry? tel);

            int level = Math.Max(snap?.Level ?? 0, tel?.Level ?? 0);

            int GetQty(string itemName)
            {
                int qty = 0;
                if (snap != null)
                    qty = snap.Items.Where(i => string.Equals(i.Name, itemName, StringComparison.OrdinalIgnoreCase)).Sum(i => Math.Max(1, i.Quantity));
                if (tel != null)
                {
                    if (tel.Consumables.TryGetValue(itemName, out int cQty))
                        qty = Math.Max(qty, cQty);
                    if (string.Equals(tel.ClassName, itemName, StringComparison.OrdinalIgnoreCase)
                        || tel.OwnedKeyItems.Contains(itemName, StringComparer.OrdinalIgnoreCase))
                        qty = Math.Max(qty, 1);
                }
                if (snap != null && string.Equals(snap.CurrentClass, itemName, StringComparison.OrdinalIgnoreCase))
                    qty = Math.Max(qty, 1);
                return qty;
            }

            if (SelectedGoal.IsFullUltraRoster)
            {
                var mandatory = ArmyLiveIpcHelper.MandatoryUltraMetaClasses;
                int ownedCount = 0;
                List<string> missingClasses = [];
                string firstMissingScript = string.Empty;

                foreach (var (cls, relPath) in mandatory)
                {
                    bool hasCls = GetQty(cls) > 0
                        || (string.Equals(cls, "Lord of Order", StringComparison.OrdinalIgnoreCase) && GetQty("Lord Of Order") > 0);
                    if (hasCls)
                    {
                        ownedCount++;
                    }
                    else
                    {
                        missingClasses.Add(cls);
                        if (string.IsNullOrEmpty(firstMissingScript))
                            firstMissingScript = relPath;
                    }
                }

                bool allOwned = missingClasses.Count == 0;
                int pct = mandatory.Length > 0 ? (int)Math.Round(ownedCount * 100.0 / mandatory.Length) : 100;
                rows.Add(new RoadmapAccountRow
                {
                    Username = user,
                    Level = level,
                    ProgressPercent = allOwned ? 100 : Math.Clamp(pct, 0, 99),
                    IsReady = allOwned,
                    StatusBadge = allOwned ? $"{ownedCount}/{mandatory.Length} LENGKAP" : $"KURANG {missingClasses.Count}",
                    MissingSummary = allOwned
                        ? $"Lengkap {ownedCount}/{mandatory.Length} Class Meta Ultra (Siap jadi Carry Helper!)"
                        : $"Kurang ({ownedCount}/{mandatory.Length}): {string.Join(" • ", missingClasses)}",
                    RecommendedScriptRelPath = allOwned ? string.Empty : firstMissingScript
                });
            }
            else if (SelectedGoal.IsUltraCoreReadiness)
            {
                bool lvOk = level >= 80;
                bool hasAp = GetQty("ArchPaladin") > 0;
                bool hasLoo = GetQty("Lord Of Order") > 0 || GetQty("Lord of Order") > 0;
                bool hasSc = GetQty("StoneCrusher") > 0;
                bool hasBoost = _f2pBoostWeapons.Any(w => GetQty(w) > 0);
                int enrage = GetQty("Scroll of Enrage");
                bool enrageOk = enrage >= 20;

                int score = (lvOk ? 20 : Math.Min(19, level / 4))
                    + (hasAp ? 20 : 0)
                    + (hasLoo ? 20 : 0)
                    + (hasSc ? 15 : 0)
                    + (hasBoost ? 15 : 0)
                    + (enrageOk ? 10 : Math.Min(9, enrage / 2));

                List<string> missingParts = [];
                string recScript = string.Empty;
                if (!hasAp) { missingParts.Add("ArchPaladin"); recScript = @"Good\ArchPaladin.cs"; }
                if (!hasLoo) { missingParts.Add("Lord Of Order"); if (string.IsNullOrEmpty(recScript)) recScript = @"Dailies\LordOfOrder.cs"; }
                if (!hasSc) { missingParts.Add("StoneCrusher"); if (string.IsNullOrEmpty(recScript)) recScript = @"Other\Classes\REP-based\StoneCrusher.cs"; }
                if (!hasBoost) { missingParts.Add("Boost 30%/51%"); if (string.IsNullOrEmpty(recScript)) recScript = @"Other\Weapons\BurningBladeOfAbezeth.cs"; }
                if (!enrageOk) missingParts.Add($"Enrage ({enrage}/20)");
                if (!lvOk) missingParts.Add($"Lv.{level}/80");

                bool ready = hasAp && hasLoo && hasSc && hasBoost && lvOk;
                rows.Add(new RoadmapAccountRow
                {
                    Username = user,
                    Level = level,
                    ProgressPercent = ready ? 100 : Math.Clamp(score, 0, 99),
                    IsReady = ready,
                    StatusBadge = ready ? "ULTRA READY" : (score >= 70 ? "HAMPIR SIAP" : "PERLU FARM"),
                    MissingSummary = ready
                        ? $"Siap tempur Ultra F2P (Enrage x{enrage})"
                        : $"Kurang: {string.Join(" • ", missingParts)}",
                    RecommendedScriptRelPath = ready ? string.Empty : recScript
                });
            }
            else
            {
                bool ownsGoal = !string.IsNullOrWhiteSpace(SelectedGoal.GoalItemName)
                    && (GetQty(SelectedGoal.GoalItemName) > 0
                        || (string.Equals(SelectedGoal.GoalItemName, "Lord Of Order", StringComparison.OrdinalIgnoreCase) && GetQty("Lord of Order") > 0));

                if (ownsGoal)
                {
                    rows.Add(new RoadmapAccountRow
                    {
                        Username = user,
                        Level = level,
                        ProgressPercent = 100,
                        IsReady = true,
                        StatusBadge = "OWNED",
                        MissingSummary = $"Sudah memiliki {SelectedGoal.GoalItemName} (siap jadi Carry Helper)",
                        RecommendedScriptRelPath = string.Empty
                    });
                }
                else
                {
                    List<string> notes = [];
                    double totalPct = 0;
                    int parts = 0;

                    if (SelectedGoal.MinLevel > 0)
                    {
                        parts++;
                        double lvRatio = Math.Clamp((double)level / SelectedGoal.MinLevel, 0, 1);
                        totalPct += lvRatio;
                        if (level < SelectedGoal.MinLevel)
                            notes.Add($"Lv.{level}/{SelectedGoal.MinLevel}");
                    }

                    foreach (RoadmapReagentSpec req in SelectedGoal.Reagents)
                    {
                        parts++;
                        int have = GetQty(req.ItemName);
                        totalPct += Math.Clamp((double)have / Math.Max(1, req.TargetQty), 0, 1);
                        if (have < req.TargetQty)
                            notes.Add($"{req.ItemName} {have:N0}/{req.TargetQty:N0}");
                    }

                    int pct = parts > 0 ? Math.Clamp((int)Math.Round((totalPct / parts) * 95), 0, 95) : 0;
                    if (snap == null && tel == null)
                        notes.Add("Belum ada snapshot Vault (login sekali untuk sinkron)");

                    rows.Add(new RoadmapAccountRow
                    {
                        Username = user,
                        Level = level,
                        ProgressPercent = pct,
                        IsReady = false,
                        StatusBadge = pct >= 60 ? "HAMPIR JADI" : "BELUM PUNYA",
                        MissingSummary = notes.Count > 0 ? string.Join(" • ", notes) : $"Belum memiliki {SelectedGoal.GoalItemName}",
                        RecommendedScriptRelPath = SelectedGoal.DefaultScriptRelPath
                    });
                }
            }
        }

        // Priority sort: unfinished closest-to-100% first, then already-owned accounts
        List<RoadmapAccountRow> ordered = rows
            .OrderBy(r => r.IsReady ? 1 : 0)
            .ThenByDescending(r => r.ProgressPercent)
            .ThenBy(r => r.Username, StringComparer.OrdinalIgnoreCase)
            .ToList();

        RoadmapRows.Clear();
        foreach (RoadmapAccountRow r in ordered)
            RoadmapRows.Add(r);

        int readyCount = ordered.Count(r => r.IsReady);
        int missingCount = ordered.Count - readyCount;
        RoadmapSummaryText = $"{readyCount}/{ordered.Count} akun siap • {missingCount} akun perlu farm '{SelectedGoal.Name}'";
    }

    private void RebuildSessionRecap(List<AccountVaultSnapshot> vaults, List<ArmyMemberTelemetry> live)
    {
        TimeSpan elapsed = DateTime.UtcNow - _baseline.StartedUtc;
        if (elapsed.TotalSeconds < 1)
            elapsed = TimeSpan.FromSeconds(1);

        double hours = Math.Max(elapsed.TotalHours, 1.0 / 60.0);
        SessionDurationText = elapsed.TotalHours >= 1
            ? $"{(int)elapsed.TotalHours}j {elapsed.Minutes:D2}m"
            : $"{elapsed.Minutes}m {elapsed.Seconds:D2}d";

        Dictionary<string, AccountVaultSnapshot> snapByUser = vaults
            .GroupBy(s => s.Username, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.LastUpdatedUtc).First(), StringComparer.OrdinalIgnoreCase);

        Dictionary<string, ArmyMemberTelemetry> liveByUser = live
            .GroupBy(m => m.Username, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.LastHeartbeatUtc).First(), StringComparer.OrdinalIgnoreCase);

        HashSet<string> users = new(StringComparer.OrdinalIgnoreCase);
        foreach (string u in _baseline.Accounts.Keys) users.Add(u);
        foreach (string u in snapByUser.Keys) users.Add(u);
        foreach (string u in liveByUser.Keys) users.Add(u);

        long grandGoldDelta = 0;
        long grandItemDelta = 0;
        int grandUnlocks = 0;
        List<SessionRecapAccountRow> rows = [];

        foreach (string user in users.OrderBy(u => u, StringComparer.OrdinalIgnoreCase))
        {
            _baseline.Accounts.TryGetValue(user, out SessionAccountBaseline? baseAcc);
            snapByUser.TryGetValue(user, out AccountVaultSnapshot? snap);
            liveByUser.TryGetValue(user, out ArmyMemberTelemetry? tel);

            int curLevel = Math.Max(snap?.Level ?? 0, tel?.Level ?? 0);
            int curGold = snap?.Gold ?? baseAcc?.Gold ?? 0;
            Dictionary<string, int> curItems = BuildCurrentItemMap(snap, tel);

            int baseLevel = baseAcc?.Level ?? curLevel;
            int baseGold = baseAcc?.Gold ?? curGold;
            long goldDelta = Math.Max(0, curGold - baseGold);
            grandGoldDelta += goldDelta;

            List<string> gainParts = [];
            int accUnlocks = 0;

            foreach (var kv in curItems)
            {
                int oldQty = 0;
                if (baseAcc != null && baseAcc.ItemQuantities.TryGetValue(kv.Key, out int prev))
                    oldQty = prev;

                int delta = kv.Value - oldQty;
                if (delta <= 0)
                    continue;

                if (oldQty == 0 && _keyUnlockItems.Contains(kv.Key))
                {
                    accUnlocks++;
                    grandUnlocks++;
                    gainParts.Add($"★ {kv.Key} UNLOCKED!");
                    continue;
                }

                if (_reagentCapsForEta.TryGetValue(kv.Key, out int cap))
                {
                    grandItemDelta += delta;
                    double perHr = delta / hours;
                    int remain = Math.Max(0, cap - kv.Value);
                    string eta = remain == 0
                        ? "CAP!"
                        : (perHr > 0.1 ? $"ETA {remain / perHr:F1}j" : "-");
                    gainParts.Add($"{kv.Key} +{delta:N0} ({perHr:F0}/j • {eta})");
                }
                else if (delta >= 2 || kv.Key.Contains("Insignia", StringComparison.OrdinalIgnoreCase) || kv.Key.Contains("Token", StringComparison.OrdinalIgnoreCase))
                {
                    grandItemDelta += delta;
                    gainParts.Add($"{kv.Key} +{delta:N0}");
                }
            }

            string lvText = curLevel > baseLevel
                ? $"Lv.{baseLevel} → Lv.{curLevel} (+{curLevel - baseLevel})"
                : $"Lv.{curLevel}";

            string goldText = goldDelta > 0
                ? $"+{FormatCompact(goldDelta)}g (+{FormatCompact((long)(goldDelta / hours))}/j)"
                : "+0g";

            string liveLabel = tel != null
                ? (tel.Playing ? (string.IsNullOrWhiteSpace(tel.LoadedScriptName) ? tel.Status : $"{tel.Status}: {tel.LoadedScriptName}") : "Offline")
                : "Offline";

            rows.Add(new SessionRecapAccountRow
            {
                Username = user,
                LiveStatus = liveLabel,
                LevelDeltaText = lvText,
                GoldDeltaText = goldText,
                HasGains = goldDelta > 0 || gainParts.Count > 0 || curLevel > baseLevel,
                GainsSummary = gainParts.Count > 0
                    ? string.Join("  •  ", gainParts.Take(6))
                    : (goldDelta > 0 ? $"Gold naik {goldText}" : "Belum ada kenaikan item sejak baseline sesi.")
            });
        }

        RecapRows.Clear();
        foreach (SessionRecapAccountRow r in rows)
            RecapRows.Add(r);

        TotalGoldGainText = $"+{FormatCompact(grandGoldDelta)}g ({FormatCompact((long)(grandGoldDelta / hours))}/j)";
        TotalItemGainText = $"+{grandItemDelta:N0} item";
        TotalUnlocksText = $"{grandUnlocks} unlock baru";
        RecapFootnoteText = $"Baseline sejak {_baseline.StartedUtc.ToLocalTime():dd/MM HH:mm:ss} • Auto-refresh tiap 6 detik.";
    }

    private void LoadOrCreateBaseline()
    {
        try
        {
            if (File.Exists(BaselinePath))
            {
                SessionBaselineFile? loaded = JsonSerializer.Deserialize<SessionBaselineFile>(File.ReadAllText(BaselinePath));
                if (loaded != null && loaded.StartedUtc > DateTime.MinValue)
                {
                    _baseline = loaded;
                    return;
                }
            }
        }
        catch { }

        _baseline = BuildFreshBaseline(ArmyLiveIpcHelper.ReadVaultSnapshots(), ArmyLiveIpcHelper.ReadLiveMembers());
        SaveBaseline();
    }

    private void EnsureMissingBaselineAccounts(List<AccountVaultSnapshot> vaults, List<ArmyMemberTelemetry> live)
    {
        bool changed = false;
        Dictionary<string, ArmyMemberTelemetry> liveByUser = live
            .GroupBy(m => m.Username, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        foreach (AccountVaultSnapshot s in vaults)
        {
            if (!_baseline.Accounts.ContainsKey(s.Username))
            {
                liveByUser.TryGetValue(s.Username, out ArmyMemberTelemetry? tel);
                _baseline.Accounts[s.Username] = CreateBaselineAccount(s.Username, s, tel);
                changed = true;
            }
        }
        if (changed)
            SaveBaseline();
    }

    private static SessionBaselineFile BuildFreshBaseline(List<AccountVaultSnapshot> vaults, List<ArmyMemberTelemetry> live)
    {
        SessionBaselineFile file = new() { StartedUtc = DateTime.UtcNow };
        Dictionary<string, ArmyMemberTelemetry> liveByUser = live
            .GroupBy(m => m.Username, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        foreach (AccountVaultSnapshot s in vaults)
        {
            liveByUser.TryGetValue(s.Username, out ArmyMemberTelemetry? tel);
            file.Accounts[s.Username] = CreateBaselineAccount(s.Username, s, tel);
        }
        foreach (ArmyMemberTelemetry tel in live)
        {
            if (!file.Accounts.ContainsKey(tel.Username))
                file.Accounts[tel.Username] = CreateBaselineAccount(tel.Username, null, tel);
        }
        return file;
    }

    private static SessionAccountBaseline CreateBaselineAccount(string username, AccountVaultSnapshot? snap, ArmyMemberTelemetry? tel)
    {
        return new SessionAccountBaseline
        {
            Username = username,
            Level = Math.Max(snap?.Level ?? 0, tel?.Level ?? 0),
            Gold = snap?.Gold ?? 0,
            Coins = snap?.Coins ?? 0,
            CurrentClass = snap?.CurrentClass ?? tel?.ClassName ?? string.Empty,
            CurrentClassRank = snap?.CurrentClassRank ?? tel?.ClassRank ?? 0,
            ItemQuantities = BuildCurrentItemMap(snap, tel),
            SlotValues = tel != null ? new Dictionary<int, int>(tel.TrackedSlotValues) : new()
        };
    }

    private static Dictionary<string, int> BuildCurrentItemMap(AccountVaultSnapshot? snap, ArmyMemberTelemetry? tel)
    {
        Dictionary<string, int> map = new(StringComparer.OrdinalIgnoreCase);
        if (snap != null)
        {
            foreach (VaultItemEntry item in snap.Items)
            {
                if (string.IsNullOrWhiteSpace(item.Name))
                    continue;
                int qty = Math.Max(1, item.Quantity);
                map[item.Name] = map.TryGetValue(item.Name, out int cur) ? cur + qty : qty;
            }
            if (!string.IsNullOrWhiteSpace(snap.CurrentClass) && !map.ContainsKey(snap.CurrentClass))
                map[snap.CurrentClass] = 1;
        }
        if (tel != null)
        {
            foreach (var kv in tel.Consumables)
            {
                if (kv.Value > 0)
                    map[kv.Key] = Math.Max(map.GetValueOrDefault(kv.Key), kv.Value);
            }
            foreach (string owned in tel.OwnedKeyItems)
            {
                if (!string.IsNullOrWhiteSpace(owned))
                    map[owned] = Math.Max(map.GetValueOrDefault(owned), 1);
            }
            if (!string.IsNullOrWhiteSpace(tel.GoalItemName) && tel.GoalHave > 0)
                map[tel.GoalItemName] = Math.Max(map.GetValueOrDefault(tel.GoalItemName), tel.GoalHave);
        }
        return map;
    }

    private void SaveBaseline()
    {
        try
        {
            Directory.CreateDirectory(ClientFileSources.SkuaDIR);
            File.WriteAllText(BaselinePath, JsonSerializer.Serialize(_baseline, _jsonOpts));
        }
        catch { }
    }

    private static string FormatCompact(long value)
    {
        if (value >= 1_000_000_000) return $"{value / 1_000_000_000.0:F2}B";
        if (value >= 1_000_000) return $"{value / 1_000_000.0:F2}M";
        if (value >= 1_000) return $"{value / 1_000.0:F1}K";
        return value.ToString("N0");
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _refreshTimer.Dispose();
    }
}
