namespace Skua.Core.Interfaces.Services;

public sealed class UltraSyncMemberSnapshot
{
    public int Pid { get; set; }
    public string Username { get; set; } = string.Empty;
    public string MapName { get; set; } = string.Empty;
    public int RoomNumber { get; set; }
    public int ManualOrder { get; set; }
    public bool Alive { get; set; }
    public bool Stunned { get; set; }
    public bool SkillReady { get; set; }
    public bool InCombat { get; set; }
    public int TauntCount { get; set; }
    public bool IsCurrentTurn { get; set; }
    public bool IsSelf { get; set; }
}

public sealed class UltraSyncStateSnapshot
{
    public bool GlobalEnabled { get; set; }
    public int PartySize { get; set; }
    public int TauntIntervalMs { get; set; }
    public int TauntSkillSlot { get; set; }
    public int CurrentTurnOrder { get; set; }
    public long MsSinceLastTaunt { get; set; }
    public string NextTaunterUsername { get; set; } = string.Empty;
    public List<UltraSyncMemberSnapshot> Members { get; set; } = new();
}

public interface IUltraBossCoordinatorService : IDisposable
{
    bool IsLocalActive { get; }
    int ManualOrder { get; set; }

    void StartLocal(string presetName, int partySize, int tauntIntervalMs, int tauntSkillSlot, int manualOrder);
    void StopLocal();
    void BroadcastEnableAll(string presetName, int partySize, int tauntIntervalMs, int tauntSkillSlot);
    void BroadcastDisableAll();
    void ResetRotation();
    UltraSyncStateSnapshot GetSnapshot();
}
