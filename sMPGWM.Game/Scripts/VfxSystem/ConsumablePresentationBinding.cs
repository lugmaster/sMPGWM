using Godot;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.NetworkSystem;

namespace sMPGWM.Scripts.VfxSystem;

internal partial class ConsumablePresentationBinding : Node
{
    private NetworkManager _network = null!;
    private ConsumablePresentationController _effects = null!;

    internal void Initialize(NetworkManager network, ConsumablePresentationController effects)
    {
        ProcessPriority = 1;
        _network = network;
        _effects = effects;
        network.ConsumableUseReceived += Receive;
        network.ShotPresentationCleared += Clear;
    }

    private void Receive(AcceptedConsumableUse use)
    {
        var entities = _network.GameWorld.Entities;
        if (_network.ResolveNetworkEntity(use.Caster) is not { } source ||
            _network.ResolveNetworkEntity(use.Target) is not { } destination ||
            !entities.TryGetValue(source, out var caster) || !entities.TryGetValue(destination, out var target)) return;
        _effects.Enqueue(use, caster, target, _network.IsHost() || caster.LocallyControlled);
    }

    private void Clear(long cutoff) => _effects.Clear(cutoff, _network.SynchronizationCoordinator?.Session ?? default);

    public override void _Process(double delta)
    {
        if (!_effects.HasActiveEffects || _network.SynchronizationCoordinator is not { } sync) return;
        var (local, remote) = sync.EffectPresentationTicks;
        _effects.Advance(local, remote, _network.GameWorld.LocalParticipant?.ControlledShip?.ShipRuntime);
    }

    public override void _ExitTree()
    {
        if (_network == null) return;
        _network.ConsumableUseReceived -= Receive;
        _network.ShotPresentationCleared -= Clear;
    }
}
