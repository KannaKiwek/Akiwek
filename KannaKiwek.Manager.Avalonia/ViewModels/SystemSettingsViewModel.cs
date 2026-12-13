using CommunityToolkit.Mvvm.ComponentModel;
using Skua.Shared.Avalonia.ViewModels;

namespace Skua.Manager.Avalonia.ViewModels;

public sealed partial class SystemSettingsViewModel : BotControlViewModelBase
{
    public SystemSettingsViewModel(
        ManagerOptionsViewModel optionsVm,
        ApplicationThemesViewModel themesVm,
        AppUpdaterViewModel updaterVm,
        AboutViewModel aboutVm)
        : base("System")
    {
        OptionsVm = optionsVm;
        ThemesVm = themesVm;
        UpdaterVm = updaterVm;
        AboutVm = aboutVm;
    }

    public ManagerOptionsViewModel OptionsVm { get; }
    public ApplicationThemesViewModel ThemesVm { get; }
    public AppUpdaterViewModel UpdaterVm { get; }
    public AboutViewModel AboutVm { get; }

    [ObservableProperty]
    private int _selectedSubTabIndex;
}
