namespace Skua.Core.Interfaces.Services;

public interface IMemoryGuardService : IDisposable
{
    bool IsRunning { get; }
    long LastWorkingSetMB { get; }
    long LastTrimmedMB { get; }
    DateTime LastTrimUtc { get; }

    void Start();
    void Stop();
    void TrimNow(bool aggressive = true);
}
