using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Skua.Manager.Avalonia.ViewModels;

namespace Skua.Manager.Avalonia.UserControls;

public partial class ProgressionRecapUserControl : UserControl
{
    public ProgressionRecapUserControl()
    {
        InitializeComponent();
    }

    private async void CopyRecapReport_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not ProgressionRecapViewModel vm)
            return;

        try
        {
            IClipboard? clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
            if (clipboard != null)
            {
                await clipboard.SetTextAsync(vm.BuildClipboardRecapReport());
                vm.RecapFootnoteText = "Laporan AFK Session Recap berhasil disalin ke clipboard!";
            }
        }
        catch { }
    }

    private async void CopyLiveLog_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not ProgressionRecapViewModel vm)
            return;

        try
        {
            IClipboard? clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
            if (clipboard != null)
            {
                await clipboard.SetTextAsync(vm.BuildClipboardLiveLogReport());
                vm.RoadmapActionStatus = "Log aktivitas live berhasil disalin ke clipboard!";
            }
        }
        catch { }
    }
}
