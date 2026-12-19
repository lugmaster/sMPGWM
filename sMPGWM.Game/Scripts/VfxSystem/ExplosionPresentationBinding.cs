using System;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Scripts.VfxSystem;

public sealed class ExplosionPresentationBinding : IDisposable
{
    private readonly GameWorld _world;
    private readonly NetworkManager _network;
    private readonly ShotPresentationController _shots;
    private readonly ExplosionPresentationController _effects;

    public ExplosionPresentationBinding(GameWorld world, NetworkManager network, ShotPresentationController shots,
        ExplosionPresentationController effects)
    {
        _world = world;
        _network = network;
        _shots = shots;
        _effects = effects;
        world.ExplosionRequested += effects.Play;
        shots.ExplosionRequested += effects.PlayImpact;
        network.ShotPresentationCleared += Clear;
    }

    private void Clear(long cutoff) => _effects.Clear();

    public void Dispose()
    {
        _world.ExplosionRequested -= _effects.Play;
        _shots.ExplosionRequested -= _effects.PlayImpact;
        _network.ShotPresentationCleared -= Clear;
        _effects.Clear();
    }
}
