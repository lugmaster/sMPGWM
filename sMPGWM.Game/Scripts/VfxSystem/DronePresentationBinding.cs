using Godot;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.NetworkSystem;

namespace sMPGWM.Scripts.VfxSystem;

internal partial class DronePresentationBinding : Node
{
    private NetworkManager _network = null!;
    private DronePresentationController _effects = null!;

    internal void Initialize(NetworkManager network, DronePresentationController effects)
    {
        ProcessPriority = 1;
        _network = network;
        _effects = effects;
        network.DroneLaunchReceived += Receive;
        network.ShotPresentationCleared += Clear;
    }

    private void Receive(AcceptedDroneLaunch launch)
    {
        var entities = _network.GameWorld.Entities;
        if (_network.ResolveNetworkEntity(launch.Caster) is not { } source ||
            _network.ResolveNetworkEntity(launch.Target) is not { } destination ||
            !entities.TryGetValue(source, out var caster) || !entities.TryGetValue(destination, out var target)) return;
        _effects.Enqueue(launch, caster, target, _network.IsHost() || caster.LocallyControlled);
    }

    private void Clear(long cutoff) => _effects.Clear(cutoff, _network.SynchronizationCoordinator?.Session ?? default);

    public override void _Process(double delta)
    {
        if (_effects.Metrics.Active == 0 || _network.SynchronizationCoordinator is not { } sync) return;
        var (local, remote) = sync.EffectPresentationTicks;
        _effects.Advance(local, remote, _network.GameWorld.LocalParticipant?.ControlledShip?.ShipRuntime);
    }

    public override void _ExitTree()
    {
        if (_network == null) return;
        _network.DroneLaunchReceived -= Receive;
        _network.ShotPresentationCleared -= Clear;
    }
}
