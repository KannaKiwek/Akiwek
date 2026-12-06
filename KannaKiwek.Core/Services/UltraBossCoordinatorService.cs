using Skua.Core.Interfaces;
using Skua.Core.Interfaces.Services;
using System.Diagnostics;
using System.IO.MemoryMappedFiles;
using System.Text;

namespace Skua.Core.Services;

/// <summary>
/// Sub-millisecond shared-memory Ultra Boss taunt rotation coordinator with automatic
/// emergency failover when a designated taunter is dead, stunned, or on cooldown.
/// </summary>
public sealed class UltraBossCoordinatorService : IUltraBossCoordinatorService
{
    private const uint MagicValue = 0x4B535542; // 'KSUB'
    private const int HeaderSize = 64;
    private const int SlotSize = 96;
    private const int MaxSlots = 8;
    private const int MapTotalBytes = HeaderSize + (SlotSize * MaxSlots);
    private const string MmfName = @"Local\KannaKiwek.UltraSync.v1";
    private const string MutexName = @"Local\KannaKiwek.UltraSync.Lock";
    private const int StaleHeartbeatMs = 2000;

    private static readonly string[] StunAuraNames =
    [
        "Stun", "Stunned", "Petrify", "Disabled", "Temporal Eclipse", "Frozen", "Paralyzed"
    ];

    private readonly Lazy<IScriptPlayer> _lazyPlayer;
    private readonly Lazy<IScriptMap> _lazyMap;
    private readonly Lazy<IScriptSkill> _lazySkill;
    private readonly Lazy<IScriptSelfAuras> _lazySelfAuras;
    private readonly Lazy<IScriptTargetAuras> _lazyTargetAuras;
    private readonly Lazy<ILogService> _lazyLogger;

    private readonly object _lifecycleLock = new();
    private MemoryMappedFile? _mmf;
    private Mutex? _mutex;
    private CancellationTokenSource? _cts;
    private Task? _loopTask;
    private int _observedBroadcastSeq;
    private string _presetName = "Ultra Dage";
    private long _lastLocalTauntTick;

    public UltraBossCoordinatorService(
        Lazy<IScriptPlayer> player,
        Lazy<IScriptMap> map,
        Lazy<IScriptSkill> skill,
        Lazy<IScriptSelfAuras> selfAuras,
        Lazy<IScriptTargetAuras> targetAuras,
        Lazy<ILogService> logger)
    {
        _lazyPlayer = player;
        _lazyMap = map;
        _lazySkill = skill;
        _lazySelfAuras = selfAuras;
        _lazyTargetAuras = targetAuras;
        _lazyLogger = logger;
        EnsureMmfOpen();
        StartBackgroundLoop();
    }

    public bool IsLocalActive { get; private set; }
    public int ManualOrder { get; set; }

    private void EnsureMmfOpen()
    {
        if (!OperatingSystem.IsWindows())
            return;
        if (_mmf != null && _mutex != null)
            return;

        _mutex ??= new Mutex(false, MutexName);
        _mmf ??= MemoryMappedFile.CreateOrOpen(MmfName, MapTotalBytes, MemoryMappedFileAccess.ReadWrite);

        WithLock(acc =>
        {
            if (acc.ReadUInt32(0) != MagicValue)
            {
                byte[] zeros = new byte[MapTotalBytes];
                acc.WriteArray(0, zeros, 0, zeros.Length);
                acc.Write(0, MagicValue);
                acc.Write(4, (byte)0);     // GlobalEnabled
                acc.Write(8, 4);           // PartySize
                acc.Write(12, 3800);       // TauntIntervalMs
                acc.Write(16, 5);          // TauntSkillSlot (0-based 5 = Scroll of Enrage / Potion slot)
                acc.Write(20, 0);          // CurrentTurnOrder
                acc.Write(24, 0L);         // LastTauntTick64
                acc.Write(32, 0);          // LastTaunterPid
                acc.Write(36, 0);          // BroadcastCommandSeq
            }
            _observedBroadcastSeq = acc.ReadInt32(36);
        });
    }

    private void StartBackgroundLoop()
    {
        lock (_lifecycleLock)
        {
            if (_cts != null)
                return;

            _cts = new CancellationTokenSource();
            _loopTask = Task.Run(() => CoordinatorLoopAsync(_cts.Token));
        }
    }

    public void StartLocal(string presetName, int partySize, int tauntIntervalMs, int tauntSkillSlot, int manualOrder)
    {
        _presetName = string.IsNullOrWhiteSpace(presetName) ? "Custom" : presetName;
        ManualOrder = Math.Clamp(manualOrder, 0, 8);
        IsLocalActive = true;

        WithLock(acc =>
        {
            acc.Write(8, Math.Clamp(partySize, 2, 8));
            acc.Write(12, Math.Clamp(tauntIntervalMs, 1000, 15000));
            acc.Write(16, Math.Clamp(tauntSkillSlot, 0, 5));
        });

        _lazyLogger.Value.ScriptLog($"[UltraSync] Enabled ({_presetName}, interval={tauntIntervalMs}ms, slot={tauntSkillSlot + 1}, order={(ManualOrder == 0 ? "Auto" : ManualOrder)}).");
    }

    public void StopLocal()
    {
        IsLocalActive = false;
        ClearSelfSlot();
        _lazyLogger.Value.ScriptLog("[UltraSync] Local coordination paused.");
    }

    public void BroadcastEnableAll(string presetName, int partySize, int tauntIntervalMs, int tauntSkillSlot)
    {
        _presetName = string.IsNullOrWhiteSpace(presetName) ? "Custom" : presetName;
        IsLocalActive = true;

        WithLock(acc =>
        {
            acc.Write(4, (byte)1);
            acc.Write(8, Math.Clamp(partySize, 2, 8));
            acc.Write(12, Math.Clamp(tauntIntervalMs, 1000, 15000));
            acc.Write(16, Math.Clamp(tauntSkillSlot, 0, 5));
            acc.Write(20, 0);
            acc.Write(24, 0L);
            int nextSeq = acc.ReadInt32(36) + 1;
            acc.Write(36, nextSeq);
            _observedBroadcastSeq = nextSeq;
        });

        _lazyLogger.Value.ScriptLog($"[UltraSync] Broadcast ENABLE sent to all tabs ({_presetName}).");
    }

    public void BroadcastDisableAll()
    {
        IsLocalActive = false;
        WithLock(acc =>
        {
            acc.Write(4, (byte)0);
            int nextSeq = acc.ReadInt32(36) + 1;
            acc.Write(36, nextSeq);
            _observedBroadcastSeq = nextSeq;
        });
        ClearSelfSlot();
        _lazyLogger.Value.ScriptLog("[UltraSync] Broadcast DISABLE sent to all tabs.");
    }

    public void ResetRotation()
    {
        WithLock(acc =>
        {
            acc.Write(20, 0);
            acc.Write(24, 0L);
            acc.Write(32, 0);
        });
    }

    public UltraSyncStateSnapshot GetSnapshot()
    {
        UltraSyncStateSnapshot snap = new();
        long now = Environment.TickCount64;
        int selfPid = Environment.ProcessId;

        WithLock(acc =>
        {
            snap.GlobalEnabled = acc.ReadByte(4) == 1;
            snap.PartySize = acc.ReadInt32(8);
            snap.TauntIntervalMs = acc.ReadInt32(12);
            snap.TauntSkillSlot = acc.ReadInt32(16);
            snap.CurrentTurnOrder = acc.ReadInt32(20);
            long lastTaunt = acc.ReadInt64(24);
            snap.MsSinceLastTaunt = lastTaunt > 0 ? Math.Max(0, now - lastTaunt) : 0;

            for (int i = 0; i < MaxSlots; i++)
            {
                SlotRecord slot = ReadSlot(acc, i);
                if (slot.Pid <= 0 || now - slot.HeartbeatTick64 > StaleHeartbeatMs)
                    continue;

                snap.Members.Add(new UltraSyncMemberSnapshot
                {
                    Pid = slot.Pid,
                    ManualOrder = slot.ManualOrder,
                    RoomNumber = slot.RoomNumber,
                    Alive = slot.Alive,
                    Stunned = slot.Stunned,
                    SkillReady = slot.SkillReady,
                    InCombat = slot.InCombat,
                    TauntCount = slot.TauntCount,
                    Username = slot.Username,
                    MapName = slot.MapName,
                    IsSelf = slot.Pid == selfPid
                });
            }
        });

        snap.Members = snap.Members
            .OrderBy(m => m.ManualOrder > 0 ? m.ManualOrder : int.MaxValue)
            .ThenBy(m => m.Username, StringComparer.OrdinalIgnoreCase)
            .ThenBy(m => m.Pid)
            .ToList();

        if (snap.Members.Count > 0)
        {
            int idx = Math.Abs(snap.CurrentTurnOrder) % snap.Members.Count;
            snap.Members[idx].IsCurrentTurn = true;
            snap.NextTaunterUsername = snap.Members[idx].Username;
        }

        return snap;
    }

    private async Task CoordinatorLoopAsync(CancellationToken token)
    {
        using PeriodicTimer timer = new(TimeSpan.FromMilliseconds(50));
        try
        {
            while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false))
            {
                try
                {
                    TickOnce();
                }
                catch
                {
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void TickOnce()
    {
        bool broadcastTriggered = false;
        bool broadcastEnable = false;

        WithLock(acc =>
        {
            int seq = acc.ReadInt32(36);
            if (seq != _observedBroadcastSeq)
            {
                _observedBroadcastSeq = seq;
                broadcastTriggered = true;
                broadcastEnable = acc.ReadByte(4) == 1;
            }
        });

        if (broadcastTriggered)
        {
            IsLocalActive = broadcastEnable;
            if (!broadcastEnable)
            {
                ClearSelfSlot();
                return;
            }
        }

        if (!IsLocalActive)
            return;

        IScriptPlayer player = _lazyPlayer.Value;
        IScriptMap map = _lazyMap.Value;
        IScriptSkill skill = _lazySkill.Value;
        IScriptSelfAuras selfAuras = _lazySelfAuras.Value;
        IScriptTargetAuras targetAuras = _lazyTargetAuras.Value;

        if (!player.LoggedIn)
            return;

        string username = player.Username ?? string.Empty;
        string mapName = map.Loaded ? (map.Name ?? string.Empty) : string.Empty;
        int roomNumber = map.RoomNumber;
        bool alive = player.Alive;
        bool inCombat = player.InCombat;
        bool hasTarget = player.HasTarget;
        bool stunned = false;
        try { stunned = selfAuras.HasAnyActiveAura(StunAuraNames); } catch { }

        int tauntSlot = 5;
        WithLock(acc => tauntSlot = Math.Clamp(acc.ReadInt32(16), 0, 5));

        bool skillReady = false;
        try { skillReady = alive && !stunned && skill.CanUseSkill(tauntSlot); } catch { }

        int selfPid = Environment.ProcessId;
        long now = Environment.TickCount64;
        bool shouldFireTaunt = false;
        bool isEmergencyFailover = false;

        WithLock(acc =>
        {
            int selfIdx = WriteOrUpdateSelfSlot(acc, selfPid, ManualOrder, now, mapName, roomNumber, alive, stunned, skillReady, inCombat, username);
            if (selfIdx < 0)
                return;

            List<SlotRecord> party = new(MaxSlots);
            for (int i = 0; i < MaxSlots; i++)
            {
                SlotRecord s = ReadSlot(acc, i);
                if (s.Pid <= 0 || now - s.HeartbeatTick64 > StaleHeartbeatMs)
                    continue;
                if (!string.Equals(s.MapName, mapName, StringComparison.OrdinalIgnoreCase) || s.RoomNumber != roomNumber)
                    continue;
                party.Add(s);
            }

            if (party.Count == 0 || !inCombat || !hasTarget)
                return;

            party = party
                .OrderBy(m => m.ManualOrder > 0 ? m.ManualOrder : int.MaxValue)
                .ThenBy(m => m.Username, StringComparer.OrdinalIgnoreCase)
                .ThenBy(m => m.Pid)
                .ToList();

            int intervalMs = Math.Clamp(acc.ReadInt32(12), 1000, 15000);
            int turnOrder = Math.Abs(acc.ReadInt32(20));
            long lastTauntTick = acc.ReadInt64(24);
            long elapsedSinceTaunt = lastTauntTick == 0 ? long.MaxValue : now - lastTauntTick;

            // Avoid firing duplicate taunt inside the immediate 900ms packet travel window.
            if (elapsedSinceTaunt < 900 || now - _lastLocalTauntTick < 900)
                return;

            float focusRemaining = 0f;
            try { focusRemaining = targetAuras.GetAuraValue("Focus"); } catch { }

            bool tauntDue = focusRemaining <= 0.85f || elapsedSinceTaunt >= intervalMs;
            if (!tauntDue)
                return;

            int designatedIndex = turnOrder % party.Count;
            SlotRecord designated = party[designatedIndex];

            if (designated.Pid == selfPid)
            {
                if (alive && !stunned && skillReady)
                {
                    shouldFireTaunt = true;
                    acc.Write(20, (designatedIndex + 1) % party.Count);
                    acc.Write(24, now);
                    acc.Write(32, selfPid);
                    IncrementTauntCount(acc, selfIdx);
                }
                return;
            }

            // Emergency Failover: designated taunter is dead, stunned, skill on cooldown, or missed window by >350ms.
            bool designatedUnhealthy = !designated.Alive || designated.Stunned || !designated.SkillReady;
            bool windowMissed = elapsedSinceTaunt >= intervalMs + 350;
            if ((designatedUnhealthy || windowMissed) && alive && !stunned && skillReady)
            {
                int myPartyIdx = party.FindIndex(m => m.Pid == selfPid);
                int failoverOwnerIdx = -1;
                for (int offset = 1; offset <= party.Count; offset++)
                {
                    int candidateIdx = (designatedIndex + offset) % party.Count;
                    SlotRecord candidate = party[candidateIdx];
                    if (candidate.Alive && !candidate.Stunned && candidate.SkillReady)
                    {
                        failoverOwnerIdx = candidateIdx;
                        break;
                    }
                }

                if (failoverOwnerIdx == myPartyIdx && myPartyIdx >= 0)
                {
                    shouldFireTaunt = true;
                    isEmergencyFailover = true;
                    acc.Write(20, (myPartyIdx + 1) % party.Count);
                    acc.Write(24, now);
                    acc.Write(32, selfPid);
                    IncrementTauntCount(acc, selfIdx);
                }
            }
        });

        if (shouldFireTaunt)
        {
            _lastLocalTauntTick = now;
            try
            {
                skill.UseSkill(tauntSlot);
                _lazyLogger.Value.ScriptLog(isEmergencyFailover
                    ? $"[UltraSync] FAILOVER Taunt fired by {username} (slot {tauntSlot + 1})!"
                    : $"[UltraSync] Taunt fired by {username} (slot {tauntSlot + 1}).");
            }
            catch
            {
            }
        }
    }

    private void ClearSelfSlot()
    {
        int selfPid = Environment.ProcessId;
        WithLock(acc =>
        {
            for (int i = 0; i < MaxSlots; i++)
            {
                int offset = HeaderSize + (i * SlotSize);
                if (acc.ReadInt32(offset) == selfPid)
                {
                    byte[] zeros = new byte[SlotSize];
                    acc.WriteArray(offset, zeros, 0, zeros.Length);
                }
            }
        });
    }

    private static int WriteOrUpdateSelfSlot(
        MemoryMappedViewAccessor acc,
        int pid,
        int manualOrder,
        long heartbeat,
        string mapName,
        int roomNumber,
        bool alive,
        bool stunned,
        bool skillReady,
        bool inCombat,
        string username)
    {
        int targetIdx = -1;
        int freeIdx = -1;

        for (int i = 0; i < MaxSlots; i++)
        {
            int offset = HeaderSize + (i * SlotSize);
            int slotPid = acc.ReadInt32(offset);
            long slotHb = acc.ReadInt64(offset + 8);
            if (slotPid == pid)
            {
                targetIdx = i;
                break;
            }
            if (freeIdx < 0 && (slotPid <= 0 || heartbeat - slotHb > StaleHeartbeatMs * 2))
            {
                freeIdx = i;
            }
        }

        if (targetIdx < 0)
            targetIdx = freeIdx;
        if (targetIdx < 0)
            return -1;

        int baseOff = HeaderSize + (targetIdx * SlotSize);
        bool isNew = acc.ReadInt32(baseOff) != pid;
        acc.Write(baseOff + 0, pid);
        acc.Write(baseOff + 4, manualOrder);
        acc.Write(baseOff + 8, heartbeat);
        acc.Write(baseOff + 16, StringComparer.OrdinalIgnoreCase.GetHashCode(mapName));
        acc.Write(baseOff + 20, roomNumber);
        acc.Write(baseOff + 24, (byte)(alive ? 1 : 0));
        acc.Write(baseOff + 25, (byte)(stunned ? 1 : 0));
        acc.Write(baseOff + 26, (byte)(skillReady ? 1 : 0));
        acc.Write(baseOff + 27, (byte)(inCombat ? 1 : 0));
        if (isNew)
            acc.Write(baseOff + 28, 0);

        WriteFixedString(acc, baseOff + 32, 32, username);
        WriteFixedString(acc, baseOff + 64, 32, mapName);
        return targetIdx;
    }

    private static void IncrementTauntCount(MemoryMappedViewAccessor acc, int slotIdx)
    {
        int offset = HeaderSize + (slotIdx * SlotSize) + 28;
        acc.Write(offset, acc.ReadInt32(offset) + 1);
    }

    private static SlotRecord ReadSlot(MemoryMappedViewAccessor acc, int idx)
    {
        int baseOff = HeaderSize + (idx * SlotSize);
        return new SlotRecord
        {
            Pid = acc.ReadInt32(baseOff + 0),
            ManualOrder = acc.ReadInt32(baseOff + 4),
            HeartbeatTick64 = acc.ReadInt64(baseOff + 8),
            RoomNumber = acc.ReadInt32(baseOff + 20),
            Alive = acc.ReadByte(baseOff + 24) == 1,
            Stunned = acc.ReadByte(baseOff + 25) == 1,
            SkillReady = acc.ReadByte(baseOff + 26) == 1,
            InCombat = acc.ReadByte(baseOff + 27) == 1,
            TauntCount = acc.ReadInt32(baseOff + 28),
            Username = ReadFixedString(acc, baseOff + 32, 32),
            MapName = ReadFixedString(acc, baseOff + 64, 32)
        };
    }

    private static void WriteFixedString(MemoryMappedViewAccessor acc, int offset, int maxBytes, string value)
    {
        byte[] buf = new byte[maxBytes];
        if (!string.IsNullOrEmpty(value))
        {
            int count = Encoding.UTF8.GetBytes(value, 0, Math.Min(value.Length, maxBytes - 1), buf, 0);
            if (count < maxBytes)
                buf[count] = 0;
        }
        acc.WriteArray(offset, buf, 0, maxBytes);
    }

    private static string ReadFixedString(MemoryMappedViewAccessor acc, int offset, int maxBytes)
    {
        byte[] buf = new byte[maxBytes];
        acc.ReadArray(offset, buf, 0, maxBytes);
        int len = Array.IndexOf(buf, (byte)0);
        if (len < 0) len = maxBytes;
        return len == 0 ? string.Empty : Encoding.UTF8.GetString(buf, 0, len);
    }

    private void WithLock(Action<MemoryMappedViewAccessor> action)
    {
        if (_mmf is null || _mutex is null)
            return;

        bool acquired = false;
        try
        {
            acquired = _mutex.WaitOne(150);
        }
        catch (AbandonedMutexException)
        {
            acquired = true;
        }

        if (!acquired)
            return;

        try
        {
            using MemoryMappedViewAccessor acc = _mmf.CreateViewAccessor(0, MapTotalBytes, MemoryMappedFileAccess.ReadWrite);
            action(acc);
        }
        catch
        {
        }
        finally
        {
            try { _mutex.ReleaseMutex(); } catch { }
        }
    }

    public void Dispose()
    {
        IsLocalActive = false;
        ClearSelfSlot();
        try { _cts?.Cancel(); } catch { }
        try { _cts?.Dispose(); } catch { }
        try { _mmf?.Dispose(); } catch { }
        try { _mutex?.Dispose(); } catch { }
    }

    private sealed class SlotRecord
    {
        public int Pid { get; init; }
        public int ManualOrder { get; init; }
        public long HeartbeatTick64 { get; init; }
        public int RoomNumber { get; init; }
        public bool Alive { get; init; }
        public bool Stunned { get; init; }
        public bool SkillReady { get; init; }
        public bool InCombat { get; init; }
        public int TauntCount { get; init; }
        public string Username { get; init; } = string.Empty;
        public string MapName { get; init; } = string.Empty;
    }
}
