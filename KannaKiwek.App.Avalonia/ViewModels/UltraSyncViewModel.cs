using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Skua.Core.Interfaces.Services;
using Skua.Shared.Avalonia.ViewModels;
using System;
using System.Collections.ObjectModel;
using System.Linq;

namespace Skua.App.Avalonia.ViewModels;

public sealed partial class UltraSyncViewModel : BotControlViewModelBase
{
    private readonly IUltraBossCoordinatorService _coordinator;
    private readonly DispatcherTimer _refreshTimer;

    public UltraSyncViewModel(IUltraBossCoordinatorService coordinator) : base("Ultra Boss Sync")
    {
        _coordinator = coordinator;
        _refreshTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _refreshTimer.Tick += (_, _) => RefreshState();
        _refreshTimer.Start();
        RefreshState();
    }

    public string[] Presets { get; } =
    [
        "Ultra Dage",
        "Champion Drakath",
        "Ultra Tyndarius",
        "Ultra Ezrajal",
        "Ultra Engineer",
        "Ultra Speaker",
        "Custom"
    ];

    public string[] SkillSlots { get; } =
    [
        "Slot 1 (Auto)",
        "Slot 2",
        "Slot 3",
        "Slot 4",
        "Slot 5",
        "Slot 6 (Scroll of Enrage / Potion)"
    ];

    [ObservableProperty]
    private string _selectedPreset = "Ultra Dage";

    [ObservableProperty]
    private int _partySize = 4;

    [ObservableProperty]
    private int _tauntIntervalMs = 3800;

    [ObservableProperty]
    private int _selectedSkillSlotIndex = 5;

    [ObservableProperty]
    private int _manualOrder = 0;

    [ObservableProperty]
    private bool _isLocalActive;

    [ObservableProperty]
    private bool _isGlobalEnabled;

    [ObservableProperty]
    private string _nextTaunterText = "None";

    [ObservableProperty]
    private string _lastTauntElapsedText = "--";

    public ObservableCollection<UltraSyncMemberSnapshot> Members { get; } = new();

    partial void OnSelectedPresetChanged(string value)
    {
        switch (value)
        {
            case "Ultra Dage":
                PartySize = 4;
                TauntIntervalMs = 3800;
                SelectedSkillSlotIndex = 5;
                break;
            case "Champion Drakath":
                PartySize = 4;
                TauntIntervalMs = 3900;
                SelectedSkillSlotIndex = 5;
                break;
            case "Ultra Tyndarius":
                PartySize = 4;
                TauntIntervalMs = 4000;
                SelectedSkillSlotIndex = 5;
                break;
            case "Ultra Ezrajal":
            case "Ultra Engineer":
                PartySize = 4;
                TauntIntervalMs = 4200;
                SelectedSkillSlotIndex = 5;
                break;
            case "Ultra Speaker":
                PartySize = 4;
                TauntIntervalMs = 3500;
                SelectedSkillSlotIndex = 5;
                break;
        }
    }

    partial void OnManualOrderChanged(int value)
    {
        _coordinator.ManualOrder = Math.Clamp(value, 0, 8);
    }

    [RelayCommand]
    private void ToggleLocal()
    {
        if (_coordinator.IsLocalActive)
            _coordinator.StopLocal();
        else
            _coordinator.StartLocal(SelectedPreset, PartySize, TauntIntervalMs, SelectedSkillSlotIndex, ManualOrder);

        RefreshState();
    }

    [RelayCommand]
    private void BroadcastStartAll()
    {
        _coordinator.BroadcastEnableAll(SelectedPreset, PartySize, TauntIntervalMs, SelectedSkillSlotIndex);
        RefreshState();
    }

    [RelayCommand]
    private void BroadcastStopAll()
    {
        _coordinator.BroadcastDisableAll();
        RefreshState();
    }

    [RelayCommand]
    private void ResetRotation()
    {
        _coordinator.ResetRotation();
        RefreshState();
    }

    private void RefreshState()
    {
        IsLocalActive = _coordinator.IsLocalActive;
        UltraSyncStateSnapshot snap = _coordinator.GetSnapshot();
        IsGlobalEnabled = snap.GlobalEnabled;
        NextTaunterText = string.IsNullOrWhiteSpace(snap.NextTaunterUsername)
            ? "Waiting for party..."
            : snap.NextTaunterUsername;
        LastTauntElapsedText = snap.MsSinceLastTaunt > 0
            ? $"{snap.MsSinceLastTaunt / 1000.0:F1}s ago"
            : "Idle";

        Members.Clear();
        foreach (UltraSyncMemberSnapshot m in snap.Members)
            Members.Add(m);
    }
}
