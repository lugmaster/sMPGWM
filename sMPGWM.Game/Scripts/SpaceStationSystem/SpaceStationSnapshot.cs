using System;
using Godot;
using sMPGWM.Scripts.GamePlaySystem;

namespace sMPGWM.Scripts.SpaceStationSystem;

public readonly record struct SpaceStationSnapshot(long Id, int DefinitionIndex, int PlanetId, Vector2 Position,
    double Health, double Shield, double Energy, double ShieldDowntimeRemaining, double LastRefreshTime,
    bool Active, bool Destroyed, long Revision)
{
    public const int MaxStations = 16384;
    public double? ShieldRecoveryRestored { get; init; }

    public bool IsValid => Id > 0 && Id < long.MaxValue && DefinitionIndex >= 0 && PlanetId >= 0 &&
        Position.IsFinite() && double.IsFinite(Health) && Health >= 0 && double.IsFinite(Shield) && Shield >= 0 &&
        double.IsFinite(Energy) && Energy >= 0 &&
        double.IsFinite(ShieldDowntimeRemaining) && ShieldDowntimeRemaining >= 0 &&
        (ShieldRecoveryRestored is not { } restored || double.IsFinite(restored) && restored >= Shield) &&
        double.IsFinite(LastRefreshTime) && LastRefreshTime >= 0 &&
        Revision > 0 && Revision < long.MaxValue && Destroyed == (Health == 0) && (!Destroyed || !Active);

    internal bool FitsDefinition(SpaceStationDefinition definition) =>
        Health <= definition.Health && Energy <= definition.EnergyStorage &&
        SpaceStationRuntime.IsValidTime(LastRefreshTime, definition.DownTime) &&
        ShieldDowntimeRemaining <= SimulationTiming.MillisecondsToTicks(definition.DownTime) * SimulationTiming.DeltaSeconds &&
        ShieldSystem.ShieldSystem.IsValid(Shield, definition.ShieldCapacity, 0, ShieldRecoveryRestored);

    public static SpaceStationSnapshot Capture(SpaceStationInstance station) => new(station.Id,
        station.DefinitionIndex, station.PlanetId, station.Position, station.Runtime.Health,
        station.Runtime.Shield, station.Runtime.Energy, station.Runtime.ShieldDowntimeRemaining, station.Runtime.LastRefreshTime,
        station.Active, station.Runtime.Destroyed, station.Revision) { ShieldRecoveryRestored = station.Runtime.ShieldRecoveryRestored };
}
