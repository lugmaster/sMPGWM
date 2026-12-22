using Godot;
using sMPGWM.Scripts.AsteroidSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.SpaceStationSystem;

namespace sMPGWM.Scripts.SensorSystem;

public sealed class SensorTarget
{
    public SpaceStationInstance? Station { get; }
    public ShipController? Ship { get; }
    public AsteroidInstanceRecord? Asteroid { get; }
    public long AsteroidGeneration { get; }
    internal AsteroidMiningState? MiningState { get; }
    public Vector2 Position => Ship?.DisplayedPosition ?? Station?.Position ?? Asteroid!.Position;

    internal bool IsHostileTo(ShipRuntime observer) =>
        Ship is { } ship ? observer.RelationTo(ship.ShipRuntime) == ShipRelation.Hostile :
        Station is { } station && ShipRuntime.RelationBetween(observer.FactionId, station.Definition.FactionId) == ShipRelation.Hostile;

    internal SensorTarget(SpaceStationInstance station) => Station = station;
    internal SensorTarget(ShipController ship) => Ship = ship;
    internal SensorTarget(AsteroidInstanceRecord asteroid, AsteroidMiningState state)
    {
        Asteroid = asteroid;
        MiningState = state;
        AsteroidGeneration = state.Snapshot.Generation;
    }
}
