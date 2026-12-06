using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using Skua.Core.Interfaces;
using Skua.Core.Interfaces.Services;
using Skua.Core.Messaging;
using Skua.Core.Models.Items;
using System.Diagnostics;

namespace Skua.Core.Services;

public sealed partial class FarmingGoalService : ObservableObject, IFarmingGoalService
{
    private readonly Lazy<IScriptManager> _lazyManager;
    private readonly Lazy<IScriptPlayer> _lazyPlayer;
    private readonly Lazy<IScriptInventory> _lazyInventory;
    private readonly Lazy<IScriptBank> _lazyBank;
    private readonly Lazy<IScriptFaction> _lazyFaction;
    private readonly Lazy<IScriptServers> _lazyServers;
    private readonly IDiscordWebhookService _discord;
    private readonly ILogService _logger;

    private CancellationTokenSource? _cts;
    private DateTime _scriptStartedUtc;
    private int _triggeredFlag;

    public FarmingGoalService(
        Lazy<IScriptManager> manager,
        Lazy<IScriptPlayer> player,
        Lazy<IScriptInventory> inventory,
        Lazy<IScriptBank> bank,
        Lazy<IScriptFaction> faction,
        Lazy<IScriptServers> servers,
        IDiscordWebhookService discord,
        ILogService logger)
    {
        _lazyManager = manager;
        _lazyPlayer = player;
        _lazyInventory = inventory;
        _lazyBank = bank;
        _lazyFaction = faction;
        _lazyServers = servers;
        _discord = discord;
        _logger = logger;

        StrongReferenceMessenger.Default.Register<FarmingGoalService, ScriptStartedMessage, int>(
            this, (int)MessageChannels.ScriptStatus, (r, _) => r.OnScriptStarted());
        StrongReferenceMessenger.Default.Register<FarmingGoalService, ScriptStoppedMessage, int>(
            this, (int)MessageChannels.ScriptStatus, (r, _) => r.OnScriptStopped());
        StrongReferenceMessenger.Default.Register<FarmingGoalService, ItemDroppedMessage, int>(
            this, (int)MessageChannels.GameEvents, (r, _) => r.EvaluateNow());
        StrongReferenceMessenger.Default.Register<FarmingGoalService, QuestTurninMessage, int>(
            this, (int)MessageChannels.GameEvents, (r, _) => r.EvaluateNow());
    }

    [ObservableProperty]
    private bool _isEnabled;

    [ObservableProperty]
    private FarmingGoalType _goalType = FarmingGoalType.ItemQuantity;

    [ObservableProperty]
    private string _targetName = string.Empty;

    [ObservableProperty]
    private int _targetValue = 100;

    [ObservableProperty]
    private bool _includeBank = true;

    [ObservableProperty]
    private bool _useMaxStack;

    [ObservableProperty]
    private bool _keepActiveAcrossQueue;

    [ObservableProperty]
    private FarmingGoalCompletionAction _completionAction = FarmingGoalCompletionAction.StopOrNextQueue;

    [ObservableProperty]
    private string _statusText = "Goal idle";

    [ObservableProperty]
    private double _progressRatio;

    partial void OnIsEnabledChanged(bool value)
    {
        Interlocked.Exchange(ref _triggeredFlag, 0);
        if (value)
        {
            if (_lazyManager.Value.ScriptRunning && _scriptStartedUtc == default)
                _scriptStartedUtc = DateTime.UtcNow;
            StartMonitorLoop();
            EvaluateNow();
        }
        else
        {
            StopMonitorLoop();
            StatusText = "Goal disabled";
            ProgressRatio = 0;
        }
    }

    partial void OnGoalTypeChanged(FarmingGoalType value) => EvaluateNow();
    partial void OnTargetNameChanged(string value) => EvaluateNow();
    partial void OnTargetValueChanged(int value) => EvaluateNow();
    partial void OnIncludeBankChanged(bool value) => EvaluateNow();
    partial void OnUseMaxStackChanged(bool value) => EvaluateNow();

    private void OnScriptStarted()
    {
        Interlocked.Exchange(ref _triggeredFlag, 0);
        _scriptStartedUtc = DateTime.UtcNow;
        if (IsEnabled)
        {
            StartMonitorLoop();
            EvaluateNow();
        }
    }

    private void OnScriptStopped()
    {
        StopMonitorLoop();
    }

    private void StartMonitorLoop()
    {
        if (_cts != null)
            return;

        _cts = new CancellationTokenSource();
        CancellationToken token = _cts.Token;
        _ = Task.Run(async () =>
        {
            using PeriodicTimer timer = new(TimeSpan.FromSeconds(2));
            try
            {
                while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false))
                {
                    EvaluateNow();
                }
            }
            catch (OperationCanceledException)
            {
            }
        }, token);
    }

    private void StopMonitorLoop()
    {
        CancellationTokenSource? cts = Interlocked.Exchange(ref _cts, null);
        try { cts?.Cancel(); } catch { }
        try { cts?.Dispose(); } catch { }
    }

    private void EvaluateNow()
    {
        if (!IsEnabled)
            return;

        try
        {
            IScriptManager manager = _lazyManager.Value;
            IScriptPlayer player = _lazyPlayer.Value;
            if (!player.LoggedIn)
            {
                StatusText = "Waiting for login...";
                return;
            }

            (int current, int target, string label) = ReadProgress(player);
            if (target <= 0)
            {
                StatusText = label;
                ProgressRatio = 0;
                return;
            }

            double pct = Math.Clamp((double)current * 100.0 / target, 0, 100);
            ProgressRatio = pct;
            StatusText = $"{label}: {current:N0} / {target:N0} ({pct:0}%)";

            if (current >= target && manager.ScriptRunning && Interlocked.CompareExchange(ref _triggeredFlag, 1, 0) == 0)
            {
                _ = ExecuteCompletionAsync(label, current, target);
            }
        }
        catch
        {
        }
    }

    private (int Current, int Target, string Label) ReadProgress(IScriptPlayer player)
    {
        switch (GoalType)
        {
            case FarmingGoalType.ItemQuantity:
            {
                string itemName = TargetName.Trim();
                if (string.IsNullOrEmpty(itemName))
                    return (0, 0, "Enter item name");

                IScriptInventory inv = _lazyInventory.Value;
                IScriptBank bank = _lazyBank.Value;
                int invQty = 0;
                int bankQty = 0;
                int maxStack = 0;

                if (inv.TryGetItem(itemName, out InventoryItem? invItem) && invItem != null)
                {
                    invQty = invItem.Quantity;
                    maxStack = invItem.MaxStack;
                }

                if (IncludeBank && bank.TryGetItem(itemName, out InventoryItem? bankItem) && bankItem != null)
                {
                    bankQty = bankItem.Quantity;
                    if (maxStack <= 0)
                        maxStack = bankItem.MaxStack;
                }

                int effectiveTarget = UseMaxStack && maxStack > 0 ? maxStack : Math.Max(1, TargetValue);
                return (invQty + bankQty, effectiveTarget, itemName);
            }

            case FarmingGoalType.Gold:
                return (player.Gold, Math.Max(1, TargetValue), "Gold");

            case FarmingGoalType.Level:
                return (player.Level, Math.Clamp(TargetValue, 1, 100), "Level");

            case FarmingGoalType.ClassRank:
                return (player.CurrentClassRank, Math.Clamp(TargetValue, 1, 10), player.CurrentClass?.Name ?? "Class Rank");

            case FarmingGoalType.FactionRank:
            {
                string faction = TargetName.Trim();
                if (string.IsNullOrEmpty(faction))
                    return (0, 0, "Enter faction name");
                int rank = _lazyFaction.Value.GetRank(faction);
                return (rank, Math.Clamp(TargetValue, 1, 10), $"Faction {faction}");
            }

            case FarmingGoalType.SessionMinutes:
            {
                if (_scriptStartedUtc == default)
                    _scriptStartedUtc = DateTime.UtcNow;
                int mins = (int)Math.Floor((DateTime.UtcNow - _scriptStartedUtc).TotalMinutes);
                return (mins, Math.Max(1, TargetValue), "Session Min");
            }

            default:
                return (0, 0, "Goal");
        }
    }

    private async Task ExecuteCompletionAsync(string label, int current, int target)
    {
        try
        {
            string username = _lazyPlayer.Value.Username ?? "KannaKiwek";
            _logger.ScriptLog($"[Goal] Target reached ({label}: {current:N0}/{target:N0}) -> {CompletionAction}.");
            StatusText = $"Reached! ({current:N0}/{target:N0})";

            FarmingGoalCompletionAction action = CompletionAction;
            if (!KeepActiveAcrossQueue)
                IsEnabled = false;

            _ = _discord.SendEmbedAsync(
                "Target Goal Reached",
                $"**{username}** reached **{label}** (`{current:N0} / {target:N0}`). Action: `{action}`.",
                0x00E676);

            if (action != FarmingGoalCompletionAction.StopOrNextQueue)
                StrongReferenceMessenger.Default.Send(new StopSchedulerQueueMessage(), (int)MessageChannels.ScriptStatus);

            await _lazyManager.Value.StopScript(runScriptStoppingEvent: true).ConfigureAwait(false);

            if (action == FarmingGoalCompletionAction.StopAndLogout)
            {
                await Task.Delay(1000).ConfigureAwait(false);
                _lazyServers.Value.Logout();
            }
            else if (action == FarmingGoalCompletionAction.StopAndCloseTab)
            {
                await Task.Delay(1500).ConfigureAwait(false);
                Environment.Exit(0);
            }
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"[FarmingGoal] Completion error: {ex.Message}");
        }
    }

    public void Dispose()
    {
        StopMonitorLoop();
        StrongReferenceMessenger.Default.UnregisterAll(this);
    }
}
