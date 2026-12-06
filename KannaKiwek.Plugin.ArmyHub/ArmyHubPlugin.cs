using System;
using System.Collections.Generic;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using Skua.Core.Interfaces;
using Skua.Core.Interfaces.Services;

namespace Skua.Plugin.ArmyHub;

public class ArmyHubPlugin : ISkuaPlugin
{
    public string Name => "Army Hub";
    public string Author => "KannaKiwek";
    public string Description => "Army Command Hub: Live telemetry, Private Room Guard, Comp Presets & Pre-Flight, Ready-Check, Shared Goal Support, Group Watchdog, and 6-Pillar Multi-Account Progression Matrix.";
    public List<IOption>? Options => [];

    private IServiceProvider? _provider;
    private IPluginHelper? _helper;
    private IArmyCoordinatorService? _coordinator;
    private ArmyHubWindow? _window;

    public void Load(IServiceProvider provider, IPluginHelper helper)
    {
        _provider = provider;
        _helper = helper;
        _coordinator = provider.GetService<IArmyCoordinatorService>();
        if (_coordinator != null)
            _coordinator.OpenArmyHubRequested += ShowWindow;

        _helper.AddMenuButton("Army Hub", ShowWindow);
    }

    public void Unload()
    {
        if (_coordinator != null)
            _coordinator.OpenArmyHubRequested -= ShowWindow;

        _helper?.RemoveMenuButton("Army Hub");
        Dispatcher.UIThread.Post(() =>
        {
            _window?.Close();
            _window = null;
        });
    }

    private void ShowWindow()
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_window == null || !_window.IsVisible)
            {
                IScriptInterface bot = _provider!.GetRequiredService<IScriptInterface>();
                IArmyCoordinatorService coord = _provider!.GetRequiredService<IArmyCoordinatorService>();
                _window = new ArmyHubWindow(bot, coord);
                _window.Closed += (_, _) => _window = null;
            }
            _window.Show();
            _window.Activate();
        });
    }
}
