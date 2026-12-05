using Godot;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Scripts.GamePlaySystem;

internal partial class CelestialDiscoveryUpdater(GameWorld world) : Node
{
    private double _elapsed;

    public override void _PhysicsProcess(double delta)
    {
        _elapsed += delta;
        if (_elapsed < .1) return;
        _elapsed %= .1;
        world.UpdateCelestialDiscovery();
        world.UpdateAsteroidDiscovery();
    }
}
