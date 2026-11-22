using Godot;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.ToolSystem;

namespace sMPGWM.Scripts.VfxSystem;

public partial class ToolPresentationBinding : Node
{
    private NetworkManager _network = null!;
    private ToolPresentationController _effects = null!;

    public void Initialize(NetworkManager network, ToolPresentationController effects)
    {
        _network = network;
        _effects = effects;
        network.ToolPulseReceived += Receive;
        network.ShotPresentationCleared += Clear;
    }

    private void Receive(AcceptedToolPulse pulse)
    {
        var local = _network.IsHost();
        if (_network.ResolveNetworkEntity(pulse.Shooter) is { } identity &&
            _network.GameWorld.Entities.TryGetValue(identity, out var ship)) local |= ship.LocallyControlled;
        _effects.Enqueue(pulse, local);
    }

    private void Clear(long cutoff) => _effects.Clear(cutoff, _network.SynchronizationCoordinator?.Session ?? default);

    public override void _Process(double delta)
    {
        if (_network.SynchronizationCoordinator is not { } synchronization) return;
        var fraction = _network.IsHost() ? Engine.GetPhysicsInterpolationFraction() : 0;
        _effects.Advance(synchronization.WeaponLocalPresentationTick + fraction, synchronization.PresentationTick + fraction);
    }

    public override void _ExitTree()
    {
        if (_network == null) return;
        _network.ToolPulseReceived -= Receive;
        _network.ShotPresentationCleared -= Clear;
    }
}
