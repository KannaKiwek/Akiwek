using CommunityToolkit.Mvvm.DependencyInjection;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Skua.Core.Interfaces;
using Skua.Core.Messaging;
using Skua.Core.Models;
using Skua.Core.Utils;
using Skua.Manager.Avalonia.Services;
using Skua.Shared.Avalonia.ViewModels;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Timer = System.Timers.Timer;

namespace Skua.Manager.Avalonia.ViewModels;

public partial class LauncherViewModel : BotControlViewModelBase, IDisposable
{
    private readonly ISettingsService _settingsService;
    private readonly IDispatcherService _dispatcherService;
    public RangedObservableCollection<ProcessInfo> SkuaProcesses { get; } = new();
    private Timer _timer;
    private bool _disposed;

    public LauncherViewModel(ISettingsService settingsService, IDispatcherService dispatcherService)
        : base("Launcher")
    {
        StrongReferenceMessenger.Default.Register<LauncherViewModel, UpdateStartedMessage>(this, TerminateProcesses);
        StrongReferenceMessenger.Default.Register<LauncherViewModel, AddProcessMessage>(this, AddProcessWithName);
        _settingsService = settingsService;
        _dispatcherService = dispatcherService;

        _timer = new Timer
        {
            Interval = 1000
        };
        _timer.Elapsed += RemoveStoppedCurrentProcess!;
        _timer.AutoReset = true;
        _timer.Start();
    }

    private async void TerminateProcesses(LauncherViewModel recipient, UpdateStartedMessage message)
    {
        foreach (ProcessInfo? procInfo in recipient.SkuaProcesses.ToList())
        {
            await StopProcess(procInfo);
        }

        message.Reply(recipient.SkuaProcesses.Count == 0);
    }

    private void AddProcessWithName(LauncherViewModel recipient, AddProcessMessage message)
    {
        if (message.Process != null)
        {
            try
            {
                ProcessInfo procInfo = new(message.Process, message.AccountName ?? $"KannaKiwek #{message.Process.Id}");
                _dispatcherService.Invoke(() =>
                {
                    try
                    {
                        recipient.SkuaProcesses.Add(procInfo);
                    }
                    catch { }
                });
            }
            catch { }
        }
    }

    [RelayCommand]
    public async Task LaunchSkua()
    {
        await Task.Run(() =>
        {
            List<string> args = new();
            if (_settingsService.Get("syncTheme", false))
            {
                args.Add("--use-theme");
                args.Add(_settingsService.Get("CurrentTheme", "no-theme"));
            }

            string server = _settingsService.Get("LastServer", "Twilly");
            if (!string.IsNullOrWhiteSpace(server))
            {
                args.Add("-s");
                args.Add(server);
            }

            string token = _settingsService.Get("UserGitHubToken", string.Empty);
            if (!string.IsNullOrEmpty(token))
            {
                args.Add("--gh-token");
                args.Add(token);
            }

            try
            {
                ProcessStartInfo startInfo = new(SkuaExecutableLocator.ExecutablePath)
                {
                    WorkingDirectory = SkuaExecutableLocator.WorkingDirectory
                };
                foreach (string arg in args)
                    startInfo.ArgumentList.Add(arg);

                Process? proc = Process.Start(startInfo);
                if (proc != null)
                {
                    ProcessInfo procInfo = new(proc, $"KannaKiwek #{proc.Id}");
                    _dispatcherService.Invoke(() => SkuaProcesses.Add(procInfo));
                }
            }
            catch
            {
                IDialogService dialogService = Ioc.Default.GetService<IDialogService>()!;

                dialogService.ShowMessageBox($"Failed to launch KannaKiwek. Executable path: {SkuaExecutableLocator.ExecutablePath}", "Error");
            }
        });
    }

    public Task KillAllSkuaProcesses()
    {
        // Disarm Watchdog & Queue before closing any KannaKiwek client to prevent mid-shutdown relaunches.
        try { CommunityToolkit.Mvvm.DependencyInjection.Ioc.Default.GetService<ArmyOperationsViewModel>()?.DisarmForIntentionalShutdown(); } catch { }
        try { CommunityToolkit.Mvvm.DependencyInjection.Ioc.Default.GetService<ArmyQueueViewModel>()?.StopQueueDirect(); } catch { }

        // Snapshot on the caller's (UI) thread: IDispatcherService.Invoke only posts, so reading the
        // collection through it from the background task returned an empty list and closed nothing.
        List<ProcessInfo> processes = SkuaProcesses.ToList();

        return Task.Run(async () =>
        {
            HashSet<int> closedPids = [];
            await Task.WhenAll(processes.Select(async procInfo =>
            {
                try
                {
                    closedPids.Add(procInfo.Process.Id);
                    await ProcessCloser.CloseAsync(procInfo.Process, ProcessCloser.DefaultTimeout);
                    _dispatcherService.Invoke(() => SkuaProcesses.Remove(procInfo));
                }
                catch (Exception ex)
                {
                    Trace.WriteLine($"Failed to stop process {procInfo.Process.Id}: {ex.Message}");
                }
            }));

            // Also cleanly close any live embedded/external KannaKiwek client tabs tracked by Army IPC
            try
            {
                List<ArmyMemberTelemetry> liveTabs = ArmyLiveIpcHelper.ReadLiveMembers();
                foreach (ArmyMemberTelemetry tab in liveTabs)
                {
                    if (tab.Pid <= 0 || tab.Pid == Environment.ProcessId || closedPids.Contains(tab.Pid))
                        continue;
                    try
                    {
                        using Process p = Process.GetProcessById(tab.Pid);
                        if (!p.HasExited)
                        {
                            closedPids.Add(tab.Pid);
                            await ProcessCloser.CloseAsync(p, ProcessCloser.DefaultTimeout);
                        }
                    }
                    catch { }
                }
            }
            catch { }

            // Also close any remaining KannaKiwek processes (such as the parent TabbedHostWindow shell)
            try
            {
                foreach (Process p in Process.GetProcessesByName("KannaKiwek"))
                {
                    try
                    {
                        if (p.Id == Environment.ProcessId || closedPids.Contains(p.Id))
                            continue;
                        if (!p.HasExited)
                            await ProcessCloser.CloseAsync(p, ProcessCloser.DefaultTimeout);
                    }
                    catch { }
                    finally
                    {
                        try { p.Dispose(); } catch { }
                    }
                }
            }
            catch { }
        });
    }

    private void RemoveStoppedCurrentProcess(object source, System.Timers.ElapsedEventArgs e)
    {
        foreach (ProcessInfo? procInfo in SkuaProcesses.ToList())
        {
            if (procInfo.HasExited)
            {
                _dispatcherService.Invoke(() => SkuaProcesses.Remove(procInfo));
            }
        }
    }

    [RelayCommand]
    public async Task StopProcess(object? proc)
    {
        ProcessInfo? procInfo = proc as ProcessInfo;
        if (procInfo == null && proc is Process process)
        {
            // For backwards compatibility, find ProcessInfo by Process
            procInfo = SkuaProcesses.FirstOrDefault(p => p.Process == process);
        }

        if (procInfo == null)
            return;

        int targetPid = 0;
        try { targetPid = procInfo.Process.Id; } catch { }
        try
        {
            Ioc.Default.GetService<ArmyOperationsViewModel>()?.MarkIntentionalStopForProcess(procInfo.AccountName, targetPid);
        }
        catch { }

        await Task.Run(async () =>
        {
            try
            {
                await ProcessCloser.CloseAsync(procInfo.Process, ProcessCloser.DefaultTimeout);
                _dispatcherService.Invoke(() => SkuaProcesses.Remove(procInfo));
            }
            catch (Exception ex)
            {
                Trace.WriteLine($"Failed to stop process: {ex}");
            }
        });
    }

    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    protected virtual void Dispose(bool disposing)
    {
        if (!_disposed)
        {
            if (disposing)
            {
                // Stop and dispose timer
                _timer?.Stop();
                _timer.Elapsed -= RemoveStoppedCurrentProcess!;
                _timer?.Dispose();

                // Unregister from messenger
                StrongReferenceMessenger.Default.Unregister<UpdateStartedMessage>(this);
                StrongReferenceMessenger.Default.Unregister<AddProcessMessage>(this);

                // Close any remaining processes, killing those that don't exit in time
                try { Ioc.Default.GetService<ArmyOperationsViewModel>()?.DisarmForIntentionalShutdown(); } catch { }
                List<ProcessInfo> remaining = SkuaProcesses.ToList();
                try
                {
                    Task.Run(() => Task.WhenAll(remaining.Select(async procInfo =>
                    {
                        try
                        {
                            await ProcessCloser.CloseAsync(procInfo.Process, ProcessCloser.DefaultTimeout);
                        }
                        catch { }
                    }))).Wait(ProcessCloser.DefaultTimeout + TimeSpan.FromSeconds(2));
                }
                catch { }
                SkuaProcesses?.Clear();
            }
            _disposed = true;
        }
    }
}
