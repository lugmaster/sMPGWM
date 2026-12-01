using Godot;
using sMPGWM.Scripts.AsteroidSystem;
using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Scripts.SensorSystem;

public sealed class SensorTarget
{
    public ShipController? Ship { get; }
    public AsteroidInstanceRecord? Asteroid { get; }
    public long AsteroidGeneration { get; }
    internal AsteroidMiningState? MiningState { get; }
    public Vector2 Position => Ship?.DisplayedPosition ?? Asteroid!.Position;

    internal SensorTarget(ShipController ship) => Ship = ship;
    internal SensorTarget(AsteroidInstanceRecord asteroid, AsteroidMiningState state)
    {
        Asteroid = asteroid;
        MiningState = state;
        AsteroidGeneration = state.Snapshot.Generation;
    }
}
