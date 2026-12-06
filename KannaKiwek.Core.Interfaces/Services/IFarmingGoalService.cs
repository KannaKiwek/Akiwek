using System.ComponentModel;

namespace Skua.Core.Interfaces.Services;

public enum FarmingGoalType
{
    ItemQuantity = 0,
    Gold = 1,
    Level = 2,
    ClassRank = 3,
    FactionRank = 4,
    SessionMinutes = 5
}

public enum FarmingGoalCompletionAction
{
    StopOrNextQueue = 0,
    StopAndLogout = 1,
    StopAndCloseTab = 2
}

public interface IFarmingGoalService : INotifyPropertyChanged, IDisposable
{
    bool IsEnabled { get; set; }
    FarmingGoalType GoalType { get; set; }
    string TargetName { get; set; }
    int TargetValue { get; set; }
    bool IncludeBank { get; set; }
    bool UseMaxStack { get; set; }
    bool KeepActiveAcrossQueue { get; set; }
    FarmingGoalCompletionAction CompletionAction { get; set; }
    string StatusText { get; }
    double ProgressRatio { get; }
}
