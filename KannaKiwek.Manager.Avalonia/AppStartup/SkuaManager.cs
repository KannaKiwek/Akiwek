using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.DependencyInjection;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.DependencyInjection;
using Skua.Core.Interfaces;
using Skua.Core.Interfaces.Services;
using Skua.Core.Messaging;
using Skua.Manager.Avalonia.ViewModels;
using Skua.Shared.Avalonia.ViewModels;
using Skua.Shared.Avalonia.ViewModels.Options;
using Skua.Shared.Avalonia.ViewModels.ScriptRepo;
using System;
using System.Collections.Generic;

namespace Skua.Manager.Avalonia.AppStartup;

internal class SkuaManager
{
    internal static ManagerMainViewModel CreateViewModel(IServiceProvider s)
    {
        List<TabItemViewModel> tabs = new()
        {
            new((string)"Accounts", s.GetRequiredService<AccountManagerViewModel>()),
            new((string)"Vault", s.GetRequiredService<EmpireVaultViewModel>()),
            new((string)"Dailies", s.GetRequiredService<DailyMatrixViewModel>()),
            new((string)"Seasons & Scripts", s.GetRequiredService<ScriptUpdaterViewModel>()),
            new((string)"Army Ops", s.GetRequiredService<ArmyOperationsViewModel>()),
            new((string)"Roadmap", s.GetRequiredService<ProgressionRecapViewModel>()),
            new((string)"Army Queue", s.GetRequiredService<ArmyQueueViewModel>()),
            new((string)"Scheduler", s.GetRequiredService<SchedulerViewModel>()),
            new((string)"Launcher", s.GetRequiredService<LauncherViewModel>()),
            new((string)"System", s.GetRequiredService<SystemSettingsViewModel>()),
        };
        return new(tabs, s.GetRequiredService<IDialogService>(), s.GetRequiredService<ISettingsService>());
    }

    internal static ManagerOptionsViewModel CreateOptionsViewModel(IServiceProvider s)
    {
        List<DisplayOptionItemViewModelBase> options = new()
        {
            new CommandOptionItemViewModel<string>(
                "Close Button (X) Action",
                "Pilih aksi saat tombol Close (X) ditekan: Minimize ke System Tray, langsung tutup Manager saja (bot tetap jalan), atau tutup Manager & semua bot.",
                "CloseButtonBehavior",
                new RelayCommand<string>(value =>
                {
                    if (!string.IsNullOrWhiteSpace(value))
                        Ioc.Default.GetRequiredService<ISettingsService>().Set("CloseButtonBehavior", value);
                }),
                s.GetRequiredService<ISettingsService>().Get("CloseButtonBehavior", "MinimizeToTray")),
            CreateSettingOptionItem<bool>("Use Manager theme on KannaKiwek", "Whether to use, when launching from the Launcher tab, the same theme as the Manager in any launched App", "syncTheme"),
            new CommandOptionItemViewModel<int>("High Latency Threshold", "Servers at or above this ping are marked high latency in the Manager server list (default: 200 ms).", "ServerLatencyThresholdMs", "ms", new RelayCommand<string>(value =>
            {
                if (!int.TryParse(value, out int result) || result < 50 || result > 2000)
                    return;
                Ioc.Default.GetRequiredService<ISettingsService>().Set("ServerLatencyThresholdMs", result);
            }), s.GetRequiredService<ISettingsService>().Get<int>("ServerLatencyThresholdMs", 200)),
            new CommandOptionItemViewModel<int>("Approaching Latency Threshold", "The warning indicator starts at this percentage of the high-latency threshold (default: 75%).", "ServerLatencyNearThresholdPercent", "%", new RelayCommand<string>(value =>
            {
                if (!int.TryParse(value, out int result) || result < 50 || result > 95)
                    return;
                Ioc.Default.GetRequiredService<ISettingsService>().Set("ServerLatencyNearThresholdPercent", result);
            }), s.GetRequiredService<ISettingsService>().Get<int>("ServerLatencyNearThresholdPercent", 75))
        };

        return new(options, s.GetRequiredService<ISettingsService>(), s.GetRequiredService<IFileDialogService>());

        static RelayCommand<T> CreateSettingCommand<T>(string key) => new(b => Ioc.Default.GetRequiredService<ISettingsService>().Set(key, b));
        static CommandOptionItemViewModel<T> CreateSettingOptionItem<T>(string content, string description, string key) => new(content, description, key, (IRelayCommand)CreateSettingCommand<T>(key), Ioc.Default.GetRequiredService<ISettingsService>().Get<T>(key));
    }
}
