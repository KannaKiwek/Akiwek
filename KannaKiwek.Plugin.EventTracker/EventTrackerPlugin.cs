using System;
using System.Collections.Generic;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using Skua.Core.Interfaces;

namespace Skua.Plugin.EventTracker;

public class EventTrackerPlugin : ISkuaPlugin
{
    public string Name => "Event Tracker";
    public string Author => "KannaKiwek";
    public string Description => "Tracks active AQW seasonal events for the current month with live map checks and 1-click script launch.";
    public List<IOption>? Options => [];

    private IServiceProvider? _provider;
    private IPluginHelper? _helper;
    private EventTrackerWindow? _window;

    public void Load(IServiceProvider provider, IPluginHelper helper)
    {
        _provider = provider;
        _helper = helper;
        _helper.AddMenuButton("Event Tracker", ShowWindow);
    }

    public void Unload()
    {
        _helper?.RemoveMenuButton("Event Tracker");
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
                IGetScriptsService? getScripts = _provider!.GetService<IGetScriptsService>();
                _window = new EventTrackerWindow(bot, getScripts);
                _window.Closed += (_, _) => _window = null;
            }
            _window.Show();
            _window.Activate();
        });
    }
}
