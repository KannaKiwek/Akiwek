using CommunityToolkit.Mvvm.Input;
using Avalonia.Threading;
using Skua.Core.Interfaces;
using Skua.Core.Utils;

namespace Skua.Shared.Avalonia.ViewModels;

public class AboutViewModel : BotControlViewModelBase
{
    private string _markDownContent = "Loading content...";

    public AboutViewModel(IProcessService processService) : base("About")
    {
        _processService = processService;
        _markDownContent = string.Empty;

        Task.Run(async () => await GetAboutContent());

        NavigateCommand = new RelayCommand<string>(NavigateToUrl);
    }

    private readonly IProcessService _processService;

    public string MarkdownDoc
    {
        get => _markDownContent; set => SetProperty(ref _markDownContent, value);
    }

    public IRelayCommand NavigateCommand { get; }

    private void NavigateToUrl(string? url)
    {
        if (string.IsNullOrEmpty(url))
            return;

        try
        {
            if (url.StartsWith("./"))
            {
                _processService.OpenLink($"https://github.com/KannaKiwek/Akiwek/blob/main/{url.Substring(2)}");
            }
            else
            {
                _processService.OpenLink(url);
            }
        }
        catch
        {
            /* ignored */
        }
    }

    private async Task GetAboutContent()
    {
        MarkdownDoc = @"# KannaKiwek
> **Ultra-Lean Performance Edition:** Engineered for minimal CPU footprint, smooth multi-bot farming, and high efficiency.

A high-efficiency AQW desktop client featuring tabbed multi-client hosting, smart frame throttling, adaptive loop delays, and zero-overhead COM communication.

### Key Performance & Feature Highlights
* ⚡ **Lean CPU Architecture:** Relaxed polling loops, non-blocking waits, and fast-path COM deserialization to eliminate thread starvation.
* 🎯 **Smart Adaptive Throttling:** Background instances and Grid View automatically drop to 1-15 FPS, slashing CPU usage by up to 80%.
* 🛡️ **Headless Farming:** Hidden viewport with 1 FPS rendering, sound muting, and working-set trimming for multi-account armies.
* 📦 **Tabbed Host & Multi-Client:** Seamless instance management with synchronized controls, Quick Account Launch, and script broadcast.
* ⏱️ **Manager Task Scheduler:** Built-in interval/daily job automation with multi-account queues and optional client restarts.
* 🛡️ **Autonomous Script Watchdog:** Automatic hang/freeze detection with progressive recovery and script restart.
* 🔭 **OMNISCOPE Observatory:** Real-time telemetry, SWF source inspection, and map/quest intelligence.
* 🔔 **Discord Integration:** Native support for automated alerts, rare drops, and live-pings.

### Disclaimer
**Educational & Personal Use Only.** This project is provided ""as-is"" under the MIT License. Use of this software may violate the Terms of Service of the associated game. By using this tool, you acknowledge that you do so entirely at your own risk.";
        await Task.CompletedTask;
    }
}
