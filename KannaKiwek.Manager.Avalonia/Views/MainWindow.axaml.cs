using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using CommunityToolkit.Mvvm.DependencyInjection;
using CommunityToolkit.Mvvm.Messaging;
using Skua.Core.Messaging;
using Skua.Core.Interfaces;
using Skua.Manager.Avalonia.Services;
using Skua.Shared.Avalonia.Services;
using Avalonia.Threading;
using Skua.Manager.Avalonia.ViewModels;
using Skua.Shared.Avalonia.ViewModels;
using System.ComponentModel;
using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace Skua.Manager.Avalonia.Views;

public partial class MainWindow : Window
{
    private readonly ManagerMainViewModel _viewModel;
    private readonly AvaloniaThemeService? _themeService;
    private readonly ApplicationThemesViewModel _themesViewModel;
    private bool _allowClose;
    private bool _isShuttingDownAll;

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    public MainWindow()
    {
        InitializeComponent();
        _viewModel = Ioc.Default.GetRequiredService<ManagerMainViewModel>();
        DataContext = _viewModel;
        _themesViewModel = Ioc.Default.GetRequiredService<ApplicationThemesViewModel>();
        TitleBar.SetInstanceArtworkPath(_themesViewModel.ManagerTitleBarArtworkPath);
        _themesViewModel.PropertyChanged += OnThemesViewModelPropertyChanged;

        _themeService = Ioc.Default.GetService<IThemeService>() as AvaloniaThemeService;
        if (_themeService != null)
        {
            TitleBar.UseAccentBackground = _themeService.UseAccentOnManagerTitleBar;
            _themeService.ThemeChanged += OnThemeChanged;
        }

        StrongReferenceMessenger.Default.Register<MainWindow, ShowMainWindowMessage>(this, ShowManager);
        StrongReferenceMessenger.Default.Register<MainWindow, ExitManagerMessage>(this, AllowClose);

        Opened += (s, e) =>
        {
            try
            {
                Skua.Shared.Avalonia.Services.ThemeResourceApplicator.ApplyTitleBarTheme(this);
                if (TryGetPlatformHandle()?.Handle is IntPtr h && h != IntPtr.Zero)
                    Skua.Shared.Avalonia.Utils.AppShortcutHelper.ApplyNativeWindowIcon(h, "KannaKiwek.Manager");
            }
            catch { }
        };

        Activated += (s, e) =>
        {
            try
            {
                var accVm = Ioc.Default.GetService<AccountManagerViewModel>();
                accVm?.ScheduleReload();
            }
            catch { }
        };
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        if (!_allowClose)
        {
            string closeBehavior = Ioc.Default.GetService<ISettingsService>()?.Get("CloseButtonBehavior", "MinimizeToTray")
                                   ?? "MinimizeToTray";

            if (string.Equals(closeBehavior, "MinimizeToTray", StringComparison.OrdinalIgnoreCase))
            {
                e.Cancel = true;
                Hide();
                _viewModel.IsActive = false;
                return;
            }

            if (string.Equals(closeBehavior, "ExitAll", StringComparison.OrdinalIgnoreCase))
            {
                e.Cancel = true;
                if (!_isShuttingDownAll)
                {
                    _isShuttingDownAll = true;
                    _ = ShutdownAllAsync();
                }
                return;
            }

            // "ExitManager": close Manager directly without killing running bot clients.
            _allowClose = true;
        }

        _viewModel.IsActive = false;
        try { Ioc.Default.GetService<ISchedulerService>()?.Pause(); } catch { }
        try { Ioc.Default.GetService<ArmyOperationsViewModel>()?.Dispose(); } catch { }

        if (_themeService != null)
            _themeService.ThemeChanged -= OnThemeChanged;
        _themesViewModel.PropertyChanged -= OnThemesViewModelPropertyChanged;
        StrongReferenceMessenger.Default.UnregisterAll(this);
        base.OnClosing(e);

        Dispatcher.UIThread.Post(() =>
        {
            if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
                desktop.Shutdown();
        });
    }

    private async Task ShutdownAllAsync()
    {
        try
        {
            try { Ioc.Default.GetService<ArmyOperationsViewModel>()?.DisarmForIntentionalShutdown(); } catch { }
            try { Ioc.Default.GetService<ArmyQueueViewModel>()?.StopQueueDirect(); } catch { }
            try { Ioc.Default.GetService<Skua.Manager.Avalonia.Services.ISchedulerService>()?.Pause(); } catch { }

            LauncherViewModel? launcher = Ioc.Default.GetService<LauncherViewModel>();
            if (launcher != null)
                await launcher.KillAllSkuaProcesses();
        }
        catch { }

        _allowClose = true;
        Dispatcher.UIThread.Post(() =>
        {
            if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
                desktop.Shutdown();
            else
                Close();
        });
    }

    private void OnThemesViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ApplicationThemesViewModel.ManagerTitleBarArtworkPath))
            Dispatcher.UIThread.Post(() => TitleBar.SetInstanceArtworkPath(_themesViewModel.ManagerTitleBarArtworkPath));
    }

    private void OnThemeChanged(object? theme)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_themeService != null)
                TitleBar.UseAccentBackground = _themeService.UseAccentOnManagerTitleBar;
        });
    }

    private void ShowManager(MainWindow recipient, ShowMainWindowMessage message)
    {
        if (!recipient.IsVisible)
        {
            recipient.Show();
        }

        if (recipient.WindowState == WindowState.Minimized)
            recipient.WindowState = WindowState.Normal;

        recipient.Activate();
        recipient.Topmost = true;
        recipient.Topmost = false;
        recipient.Focus();

        if (OperatingSystem.IsWindows() && recipient.TryGetPlatformHandle() is { Handle: var handle } && handle != IntPtr.Zero)
        {
            ShowWindow(handle, 5); // SW_SHOW: un-minimizing is done above; SW_RESTORE would also un-maximize
            SetForegroundWindow(handle);
        }
    }

    private void AllowClose(MainWindow recipient, ExitManagerMessage message)
    {
        recipient._allowClose = true;
    }
}
