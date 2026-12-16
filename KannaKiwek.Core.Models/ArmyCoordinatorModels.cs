using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace Skua.Core.Models;

public sealed class ArmyMemberTelemetry
{
    [JsonPropertyName("Pid")]
    public int Pid { get; set; }

    [JsonPropertyName("LastHeartbeatUtc")]
    public DateTime LastHeartbeatUtc { get; set; }

    [JsonPropertyName("Username")]
    public string Username { get; set; } = string.Empty;

    [JsonPropertyName("Playing")]
    public bool Playing { get; set; }

    [JsonPropertyName("Alive")]
    public bool Alive { get; set; }

    [JsonPropertyName("InCombat")]
    public bool InCombat { get; set; }

    [JsonPropertyName("IsMember")]
    public bool IsMember { get; set; }

    [JsonPropertyName("Level")]
    public int Level { get; set; }

    [JsonPropertyName("Hp")]
    public int Hp { get; set; }

    [JsonPropertyName("MaxHp")]
    public int MaxHp { get; set; }

    [JsonPropertyName("Mp")]
    public int Mp { get; set; }

    [JsonPropertyName("MaxMp")]
    public int MaxMp { get; set; }

    [JsonPropertyName("ServerName")]
    public string ServerName { get; set; } = string.Empty;

    [JsonPropertyName("MapName")]
    public string MapName { get; set; } = string.Empty;

    [JsonPropertyName("FullMapName")]
    public string FullMapName { get; set; } = string.Empty;

    [JsonPropertyName("RoomNumber")]
    public int RoomNumber { get; set; }

    [JsonPropertyName("Cell")]
    public string Cell { get; set; } = string.Empty;

    [JsonPropertyName("Pad")]
    public string Pad { get; set; } = string.Empty;

    [JsonPropertyName("ClassName")]
    public string ClassName { get; set; } = string.Empty;

    [JsonPropertyName("ClassRank")]
    public int ClassRank { get; set; }

    [JsonPropertyName("ScriptRunning")]
    public bool ScriptRunning { get; set; }

    [JsonPropertyName("ScriptPaused")]
    public bool ScriptPaused { get; set; }

    [JsonPropertyName("LoadedScriptPath")]
    public string LoadedScriptPath { get; set; } = string.Empty;

    [JsonPropertyName("LoadedScriptName")]
    public string LoadedScriptName { get; set; } = string.Empty;

    [JsonPropertyName("Status")]
    public string Status { get; set; } = "Idle";

    [JsonPropertyName("StallSeconds")]
    public int StallSeconds { get; set; }

    [JsonPropertyName("RecentDeaths60s")]
    public int RecentDeaths60s { get; set; }

    [JsonPropertyName("WorkingSetMb")]
    public long WorkingSetMb { get; set; }

    [JsonPropertyName("RoomGuardActive")]
    public bool RoomGuardActive { get; set; }

    [JsonPropertyName("RoomGuardTargetMap")]
    public string RoomGuardTargetMap { get; set; } = string.Empty;

    [JsonPropertyName("RoomGuardTargetRoom")]
    public int RoomGuardTargetRoom { get; set; }

    [JsonPropertyName("ReadyCheckActive")]
    public bool ReadyCheckActive { get; set; }

    [JsonPropertyName("IsReady")]
    public bool IsReady { get; set; }

    [JsonPropertyName("ReadyNote")]
    public string ReadyNote { get; set; } = string.Empty;

    [JsonPropertyName("Consumables")]
    public Dictionary<string, int> Consumables { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    [JsonPropertyName("GoalItemName")]
    public string GoalItemName { get; set; } = string.Empty;

    [JsonPropertyName("GoalHave")]
    public int GoalHave { get; set; }

    [JsonPropertyName("GoalTarget")]
    public int GoalTarget { get; set; }

    [JsonPropertyName("GoalReached")]
    public bool GoalReached { get; set; }

    [JsonPropertyName("SupportModeActive")]
    public bool SupportModeActive { get; set; }

    [JsonPropertyName("CarryTargetUsername")]
    public string CarryTargetUsername { get; set; } = string.Empty;

    [JsonPropertyName("TrackedSlotValues")]
    public Dictionary<int, int> TrackedSlotValues { get; set; } = new();

    [JsonPropertyName("OwnedKeyItems")]
    public List<string> OwnedKeyItems { get; set; } = new();

    [JsonPropertyName("IsBusy")]
    public bool IsBusy { get; set; }

    [JsonPropertyName("CurrentActivity")]
    public string CurrentActivity { get; set; } = string.Empty;

    [JsonPropertyName("ActivityUpdatedUtc")]
    public DateTime ActivityUpdatedUtc { get; set; }

    [JsonPropertyName("HeadlessMode")]
    public bool HeadlessMode { get; set; }
}

public sealed class ArmySharedConfig
{
    [JsonPropertyName("LeaderUsername")]
    public string LeaderUsername { get; set; } = string.Empty;

    [JsonPropertyName("RoomGuardEnabled")]
    public bool RoomGuardEnabled { get; set; }

    [JsonPropertyName("GuardMap")]
    public string GuardMap { get; set; } = string.Empty;

    [JsonPropertyName("GuardRoom")]
    public int GuardRoom { get; set; }

    [JsonPropertyName("GuardCell")]
    public string GuardCell { get; set; } = "Enter";

    [JsonPropertyName("GuardPad")]
    public string GuardPad { get; set; } = "Spawn";

    [JsonPropertyName("ReadyCheckActive")]
    public bool ReadyCheckActive { get; set; }

    [JsonPropertyName("ReadyMap")]
    public string ReadyMap { get; set; } = string.Empty;

    [JsonPropertyName("ReadyRoom")]
    public int ReadyRoom { get; set; }

    [JsonPropertyName("ReadyCell")]
    public string ReadyCell { get; set; } = "Enter";

    [JsonPropertyName("ReadyPad")]
    public string ReadyPad { get; set; } = "Spawn";

    [JsonPropertyName("AutoStartWhenAllReady")]
    public bool AutoStartWhenAllReady { get; set; } = true;

    [JsonPropertyName("ReadyAutoStartScriptPath")]
    public string ReadyAutoStartScriptPath { get; set; } = string.Empty;

    [JsonPropertyName("ReadyDispatched")]
    public bool ReadyDispatched { get; set; }

    [JsonPropertyName("SharedGoalEnabled")]
    public bool SharedGoalEnabled { get; set; }

    [JsonPropertyName("GoalItemName")]
    public string GoalItemName { get; set; } = string.Empty;

    [JsonPropertyName("GoalTargetQty")]
    public int GoalTargetQty { get; set; } = 1;

    [JsonPropertyName("StaySupportUntilAllDone")]
    public bool StaySupportUntilAllDone { get; set; } = true;

    [JsonPropertyName("GoalNextScriptPath")]
    public string GoalNextScriptPath { get; set; } = string.Empty;

    [JsonPropertyName("GoalAllCompletedDispatched")]
    public bool GoalAllCompletedDispatched { get; set; }

    [JsonPropertyName("GroupWatchdogEnabled")]
    public bool GroupWatchdogEnabled { get; set; } = true;

    [JsonPropertyName("StallThresholdSeconds")]
    public int StallThresholdSeconds { get; set; } = 90;

    [JsonPropertyName("AutoRecoverStall")]
    public bool AutoRecoverStall { get; set; }

    [JsonPropertyName("CoordinatedWipeResetEnabled")]
    public bool CoordinatedWipeResetEnabled { get; set; }

    [JsonPropertyName("WipeDeathThreshold")]
    public int WipeDeathThreshold { get; set; } = 2;

    [JsonPropertyName("ExtraTrackedSlots")]
    public List<int> ExtraTrackedSlots { get; set; } = new();

    [JsonPropertyName("ExtraTrackedItems")]
    public List<string> ExtraTrackedItems { get; set; } = new();

    [JsonPropertyName("AutoSyncServerWithLeader")]
    public bool AutoSyncServerWithLeader { get; set; }

    [JsonPropertyName("LeaderServerName")]
    public string LeaderServerName { get; set; } = string.Empty;

    [JsonPropertyName("CarrySupportEnabled")]
    public bool CarrySupportEnabled { get; set; }

    [JsonPropertyName("CarryTaskName")]
    public string CarryTaskName { get; set; } = string.Empty;

    [JsonPropertyName("CarryTargetUsernames")]
    public List<string> CarryTargetUsernames { get; set; } = new();

    [JsonPropertyName("CarryFocusOneTargetAtATime")]
    public bool CarryFocusOneTargetAtATime { get; set; } = true;

    [JsonPropertyName("CarryActiveFocusUsername")]
    public string CarryActiveFocusUsername { get; set; } = string.Empty;

    [JsonPropertyName("CarryGoalItemName")]
    public string CarryGoalItemName { get; set; } = string.Empty;

    [JsonPropertyName("CarryGoalSlot")]
    public int CarryGoalSlot { get; set; }

    [JsonPropertyName("CarryGoalSlotValue")]
    public int CarryGoalSlotValue { get; set; }

    [JsonPropertyName("CarryNextScriptPath")]
    public string CarryNextScriptPath { get; set; } = string.Empty;

    [JsonPropertyName("CarryNextTargetUsernames")]
    public List<string> CarryNextTargetUsernames { get; set; } = new();

    [JsonPropertyName("CarryPerUserGoalItems")]
    public Dictionary<string, string> CarryPerUserGoalItems { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    [JsonPropertyName("CarryNextUltraPresetId")]
    public string CarryNextUltraPresetId { get; set; } = string.Empty;

    [JsonPropertyName("CarryNextUltraRoles")]
    public List<ArmyRoleAssignment> CarryNextUltraRoles { get; set; } = new();

    [JsonPropertyName("ActiveUltraSquadUsernames")]
    public List<string> ActiveUltraSquadUsernames { get; set; } = new();

    [JsonPropertyName("ActiveUltraPresetId")]
    public string ActiveUltraPresetId { get; set; } = string.Empty;

    [JsonPropertyName("StrictUltraMetaClasses")]
    public bool StrictUltraMetaClasses { get; set; } = true;

    [JsonPropertyName("PinnedUltraUsernames")]
    public List<string> PinnedUltraUsernames { get; set; } = new() { "revus", "charisna" };

    [JsonPropertyName("UltraCarryFifthWaveEnabled")]
    public bool UltraCarryFifthWaveEnabled { get; set; }

    [JsonPropertyName("UltraWave2Pending")]
    public bool UltraWave2Pending { get; set; }

    [JsonPropertyName("UltraWave2PresetId")]
    public string UltraWave2PresetId { get; set; } = string.Empty;

    [JsonPropertyName("UltraWave2OptionsStorage")]
    public string UltraWave2OptionsStorage { get; set; } = string.Empty;

    [JsonPropertyName("UltraWave2ScriptPath")]
    public string UltraWave2ScriptPath { get; set; } = string.Empty;

    [JsonPropertyName("UltraWave2SquadUsernames")]
    public List<string> UltraWave2SquadUsernames { get; set; } = new();

    [JsonPropertyName("UltraWave2Roles")]
    public List<ArmyRoleAssignment> UltraWave2Roles { get; set; } = new();

    [JsonPropertyName("UltraWave1DispatchedUtc")]
    public DateTime UltraWave1DispatchedUtc { get; set; }

    [JsonPropertyName("UltraClassQueueActive")]
    public bool UltraClassQueueActive { get; set; }

    [JsonPropertyName("UltraClassQueueIndex")]
    public int UltraClassQueueIndex { get; set; }

    [JsonPropertyName("UltraClassQueueDispatchedIndex")]
    public int UltraClassQueueDispatchedIndex { get; set; } = -1;

    [JsonPropertyName("UltraClassSteps")]
    public List<ArmyUltraClassStep> UltraClassSteps { get; set; } = new();

    [JsonPropertyName("UltraClassParticipantUsernames")]
    public List<string> UltraClassParticipantUsernames { get; set; } = new();

    [JsonPropertyName("UltraClassExpectedUsernames")]
    public List<string> UltraClassExpectedUsernames { get; set; } = new();

    [JsonPropertyName("AllClientsClosedByUserUtc")]
    public DateTime AllClientsClosedByUserUtc { get; set; }

    [JsonPropertyName("IntentionallyClosedUsernamesUtc")]
    public Dictionary<string, DateTime> IntentionallyClosedUsernamesUtc { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    [JsonPropertyName("IntentionallyClosedPids")]
    public List<int> IntentionallyClosedPids { get; set; } = new();

    [JsonPropertyName("StagedQueueActive")]
    public bool StagedQueueActive { get; set; }

    [JsonPropertyName("StagedQueueName")]
    public string StagedQueueName { get; set; } = string.Empty;

    [JsonPropertyName("StagedQueueIndex")]
    public int StagedQueueIndex { get; set; }

    [JsonPropertyName("StagedQueueDispatchedIndex")]
    public int StagedQueueDispatchedIndex { get; set; } = -1;

    [JsonPropertyName("StagedChapters")]
    public List<ArmyStagedChapterStep> StagedChapters { get; set; } = new();

    [JsonPropertyName("StagedParticipantUsernames")]
    public List<string> StagedParticipantUsernames { get; set; } = new();

    [JsonPropertyName("StagedExpectedUsernames")]
    public List<string> StagedExpectedUsernames { get; set; } = new();

    [JsonPropertyName("PrivatePartyRoomEnabled")]
    public bool PrivatePartyRoomEnabled { get; set; } = true;

    [JsonPropertyName("PrivatePartyRoomNumber")]
    public int PrivatePartyRoomNumber { get; set; } = 45821;

    [JsonPropertyName("AutoClassEnhanceBeforeQuest")]
    public bool AutoClassEnhanceBeforeQuest { get; set; } = true;

    [JsonPropertyName("PartySynergyClassesEnabled")]
    public bool PartySynergyClassesEnabled { get; set; } = true;

    [JsonPropertyName("PartyKeepAliveEnabled")]
    public bool PartyKeepAliveEnabled { get; set; } = true;

    [JsonPropertyName("FollowLeaderWhenIdle")]
    public bool FollowLeaderWhenIdle { get; set; } = true;

    [JsonPropertyName("PartyAntiLagEnabled")]
    public bool PartyAntiLagEnabled { get; set; } = true;

    [JsonPropertyName("PartyAutoBoostsEnabled")]
    public bool PartyAutoBoostsEnabled { get; set; } = false;
}

public sealed class ArmyStagedChapterStep
{
    [JsonPropertyName("Name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("ScriptPath")]
    public string ScriptPath { get; set; } = string.Empty;

    [JsonPropertyName("CheckSlot")]
    public int CheckSlot { get; set; }

    [JsonPropertyName("CheckValue")]
    public int CheckValue { get; set; }
}

public sealed class ArmyUltraClassStep
{
    [JsonPropertyName("ClassName")]
    public string ClassName { get; set; } = string.Empty;

    [JsonPropertyName("ScriptPath")]
    public string ScriptPath { get; set; } = string.Empty;
}

public sealed class ArmyCommandEnvelope
{
    [JsonPropertyName("Seq")]
    public long Seq { get; set; }

    [JsonPropertyName("CreatedUtc")]
    public DateTime CreatedUtc { get; set; }

    [JsonPropertyName("Action")]
    public string Action { get; set; } = string.Empty;

    [JsonPropertyName("Params")]
    public Dictionary<string, string> Params { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class ArmyCommandQueue
{
    [JsonPropertyName("LastSeq")]
    public long LastSeq { get; set; }

    [JsonPropertyName("Commands")]
    public List<ArmyCommandEnvelope> Commands { get; set; } = new();
}

public sealed class ArmyRoleAssignment
{
    [JsonPropertyName("SlotIndex")]
    public int SlotIndex { get; set; }

    [JsonPropertyName("AccountUsername")]
    public string AccountUsername { get; set; } = string.Empty;

    [JsonPropertyName("RoleName")]
    public string RoleName { get; set; } = string.Empty;

    [JsonPropertyName("ClassName")]
    public string ClassName { get; set; } = string.Empty;

    [JsonPropertyName("WeaponName")]
    public string WeaponName { get; set; } = string.Empty;

    [JsonPropertyName("HelmName")]
    public string HelmName { get; set; } = string.Empty;

    [JsonPropertyName("CapeName")]
    public string CapeName { get; set; } = string.Empty;

    [JsonPropertyName("PotionOrScroll")]
    public string PotionOrScroll { get; set; } = string.Empty;

    [JsonPropertyName("MinConsumableStock")]
    public int MinConsumableStock { get; set; } = 20;

    [JsonPropertyName("SkillMode")]
    public string SkillMode { get; set; } = "Base";
}

public sealed class ArmyCompPreset
{
    [JsonPropertyName("Id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("Name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("Category")]
    public string Category { get; set; } = "Ultra Boss";

    [JsonPropertyName("MapName")]
    public string MapName { get; set; } = string.Empty;

    [JsonPropertyName("ScriptPath")]
    public string ScriptPath { get; set; } = string.Empty;

    [JsonPropertyName("Notes")]
    public string Notes { get; set; } = string.Empty;

    [JsonPropertyName("Roles")]
    public List<ArmyRoleAssignment> Roles { get; set; } = new();
}
