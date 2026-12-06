using Skua.Core.Interfaces;
using Skua.Core.Interfaces.Services;
using Skua.Core.Utils;
using System.Diagnostics;

namespace Skua.Core.Services;

public sealed class MemoryGuardService : IMemoryGuardService
{
    private readonly ISettingsService _settingsService;
    private readonly Lazy<IScriptPlayer> _lazyPlayer;
    private readonly Lazy<IScriptOption> _lazyOptions;
    private readonly object _lifecycleLock = new();
    private CancellationTokenSource? _cts;
    private Task? _loopTask;

    public MemoryGuardService(
        ISettingsService settingsService,
        Lazy<IScriptPlayer> player,
        Lazy<IScriptOption> options)
    {
        _settingsService = settingsService;
        _lazyPlayer = player;
        _lazyOptions = options;
    }

    public bool IsRunning { get; private set; }
    public long LastWorkingSetMB { get; private set; }
    public long LastTrimmedMB { get; private set; }
    public DateTime LastTrimUtc { get; private set; } = DateTime.UtcNow;

    public void Start()
    {
        lock (_lifecycleLock)
        {
            if (IsRunning)
                return;

            _cts = new CancellationTokenSource();
            IsRunning = true;
            LastTrimUtc = DateTime.UtcNow;
            _loopTask = Task.Run(() => MonitorLoopAsync(_cts.Token));
        }
    }

    public void Stop()
    {
        CancellationTokenSource? cts;
        lock (_lifecycleLock)
        {
            if (!IsRunning)
                return;

            IsRunning = false;
            cts = _cts;
            _cts = null;
        }

        try { cts?.Cancel(); } catch { }
        try { cts?.Dispose(); } catch { }
    }

    public void TrimNow(bool aggressive = true)
    {
        long before = MemoryUtils.GetWorkingSetMB();
        MemoryUtils.TrimWorkingSet(aggressive);
        long after = MemoryUtils.GetWorkingSetMB();
        LastWorkingSetMB = after;
        LastTrimmedMB = Math.Max(0, before - after);
        LastTrimUtc = DateTime.UtcNow;
        Trace.WriteLine($"[MemoryGuard] Trimmed working set: {before} MB -> {after} MB (aggressive={aggressive})");
    }

    private async Task MonitorLoopAsync(CancellationToken token)
    {
        using PeriodicTimer timer = new(TimeSpan.FromSeconds(45));
        try
        {
            while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false))
            {
                bool enabled = _settingsService.Get("EnableMemoryGuard", true);
                if (!enabled)
                    continue;

                long currentMB = MemoryUtils.GetWorkingSetMB();
                LastWorkingSetMB = currentMB;

                int intervalMinutes = Math.Clamp(_settingsService.Get("MemoryGuardIntervalMinutes", 10), 1, 120);
                int capMB = Math.Clamp(_settingsService.Get("MemoryCapMB", 450), 150, 4096);
                double elapsedMinutes = (DateTime.UtcNow - LastTrimUtc).TotalMinutes;

                bool intervalDue = elapsedMinutes >= intervalMinutes;
                bool capExceeded = currentMB >= capMB && elapsedMinutes >= 2.0;

                if (!intervalDue && !capExceeded)
                    continue;

                bool inCriticalBoss = IsInCriticalUltraFight();
                bool isHeadless = false;
                try { isHeadless = _lazyOptions.Value.HeadlessMode; } catch { }

                // During active Ultra Boss fights, only trim OS working set without triggering a full managed GC pause.
                bool aggressive = !inCriticalBoss && (isHeadless || capExceeded);
                TrimNow(aggressive);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"[MemoryGuard] Loop error: {ex.Message}");
        }
    }

    private bool IsInCriticalUltraFight()
    {
        try
        {
            IScriptPlayer player = _lazyPlayer.Value;
            return player.LoggedIn && player.InCombat && (player.Target?.MaxHP ?? 0) >= 1_000_000;
        }
        catch
        {
            return false;
        }
    }

    public void Dispose()
    {
        Stop();
    }
}
