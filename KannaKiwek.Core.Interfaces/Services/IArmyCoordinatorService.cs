using System;
using System.Collections.Generic;
using Skua.Core.Models;

namespace Skua.Core.Interfaces.Services;

public interface IArmyCoordinatorService
{
    void Start();
    void Stop();

    event Action? OpenArmyHubRequested;

    List<ArmyMemberTelemetry> ReadLiveMembers();

    ArmySharedConfig LoadConfig();
    void SaveConfig(ArmySharedConfig config);

    void SendBroadcastCommand(string action, Dictionary<string, string>? parameters = null);
    void SendTargetedCommand(int targetPid, string action, Dictionary<string, string>? parameters = null);

    int GeneratePrivateRoomNumber();

    List<string> ReadActivityLog();
    void AppendActivityLog(string message);

    void PreparePreQuestLoadoutAndRoom(string? scriptPath = null);
}
