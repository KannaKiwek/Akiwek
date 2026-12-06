using CommunityToolkit.Mvvm.ComponentModel;
using Skua.Core.Interfaces.Services;

namespace Skua.Shared.Avalonia.ViewModels;

public sealed partial class FarmingGoalViewModel : ObservableObject
{
    private readonly IFarmingGoalService _goalService;

    public FarmingGoalViewModel(IFarmingGoalService goalService)
    {
        _goalService = goalService;
        _goalService.PropertyChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(IsEnabled));
            OnPropertyChanged(nameof(SelectedGoalTypeIndex));
            OnPropertyChanged(nameof(TargetName));
            OnPropertyChanged(nameof(TargetValue));
            OnPropertyChanged(nameof(IncludeBank));
            OnPropertyChanged(nameof(UseMaxStack));
            OnPropertyChanged(nameof(KeepActiveAcrossQueue));
            OnPropertyChanged(nameof(SelectedActionIndex));
            OnPropertyChanged(nameof(StatusText));
            OnPropertyChanged(nameof(ProgressRatio));
            OnPropertyChanged(nameof(NeedsTargetName));
            OnPropertyChanged(nameof(NeedsNumericTarget));
            OnPropertyChanged(nameof(IsItemGoal));
        };
    }

    public string[] GoalTypes { get; } =
    [
        "Item Quantity",
        "Gold",
        "Level",
        "Class Rank",
        "Faction Rank",
        "Session Minutes"
    ];

    public string[] CompletionActions { get; } =
    [
        "Stop / Next in Queue",
        "Stop & Logout",
        "Stop & Close Tab"
    ];

    public bool IsEnabled
    {
        get => _goalService.IsEnabled;
        set => _goalService.IsEnabled = value;
    }

    public int SelectedGoalTypeIndex
    {
        get => (int)_goalService.GoalType;
        set
        {
            if (value >= 0 && value <= 5)
                _goalService.GoalType = (FarmingGoalType)value;
        }
    }

    public string TargetName
    {
        get => _goalService.TargetName;
        set => _goalService.TargetName = value;
    }

    public decimal? TargetValue
    {
        get => _goalService.TargetValue;
        set => _goalService.TargetValue = (int)(value ?? 1);
    }

    public bool IncludeBank
    {
        get => _goalService.IncludeBank;
        set => _goalService.IncludeBank = value;
    }

    public bool UseMaxStack
    {
        get => _goalService.UseMaxStack;
        set => _goalService.UseMaxStack = value;
    }

    public bool KeepActiveAcrossQueue
    {
        get => _goalService.KeepActiveAcrossQueue;
        set => _goalService.KeepActiveAcrossQueue = value;
    }

    public int SelectedActionIndex
    {
        get => (int)_goalService.CompletionAction;
        set
        {
            if (value >= 0 && value <= 2)
                _goalService.CompletionAction = (FarmingGoalCompletionAction)value;
        }
    }

    public string StatusText => _goalService.StatusText;
    public double ProgressRatio => _goalService.ProgressRatio;

    public bool IsItemGoal => _goalService.GoalType == FarmingGoalType.ItemQuantity;
    public bool NeedsTargetName => _goalService.GoalType is FarmingGoalType.ItemQuantity or FarmingGoalType.FactionRank;
    public bool NeedsNumericTarget => !(_goalService.GoalType == FarmingGoalType.ItemQuantity && _goalService.UseMaxStack);
}
