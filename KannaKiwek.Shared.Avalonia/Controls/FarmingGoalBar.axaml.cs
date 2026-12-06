using Avalonia.Controls;
using CommunityToolkit.Mvvm.DependencyInjection;
using Skua.Shared.Avalonia.ViewModels;

namespace Skua.Shared.Avalonia.Controls;

public partial class FarmingGoalBar : UserControl
{
    public FarmingGoalBar()
    {
        InitializeComponent();
        try
        {
            DataContext = Ioc.Default.GetService<FarmingGoalViewModel>();
        }
        catch
        {
        }
    }
}
