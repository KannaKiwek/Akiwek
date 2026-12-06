namespace Skua.Core.Interfaces.Services;

public interface IVaultSnapshotService : IDisposable
{
    void Start();
    void Stop();
    void CaptureVaultNow();
    Task RefreshDailyQuestsNowAsync();
}
