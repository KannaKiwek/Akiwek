using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Skua.Manager.Avalonia.ViewModels;

namespace Skua.Manager.Avalonia.UserControls;

public partial class ArmyOperationsUserControl : UserControl
{
    public ArmyOperationsUserControl()
    {
        InitializeComponent();
    }

    private async void CopyWatchdogLogs_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not ArmyOperationsViewModel vm)
            return;
        try
        {
            IClipboard? clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
            if (clipboard != null)
            {
                await clipboard.SetTextAsync(vm.BuildWatchdogLogClipboardText());
                vm.MissionStatusText = "Log supervisor berhasil disalin ke clipboard.";
            }
        }
        catch { }
    }
}
