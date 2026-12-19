using Godot;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WeaponSystem;

namespace sMPGWM.Scripts.VfxSystem;

public partial class WeaponPresentationBinding : Node
{
    private NetworkManager _network = null!;
    private ShotPresentationController _effects = null!;

    public void Initialize(NetworkManager network, ShotPresentationController effects)
    {
        _network = network;
        _effects = effects;
        effects.ShieldHit += RippleShield;
        network.ShotReceived += Receive;
        network.ProjectileReceived += ReceiveProjectile;
        network.ShotPresentationCleared += Clear;
    }

    private void RippleShield(ShieldImpact impact)
    {
        if (_network.ResolveNetworkEntity(impact.Entity) is { } id &&
            _network.GameWorld.Entities.TryGetValue(id, out var ship))
            ship.ShipPresentation.RippleShield(impact.LocalPoint);
    }

    private void Receive(AcceptedShot shot, ShipController? ship, double tick)
    {
        _effects.Enqueue(shot, ship, _network.IsHost() || ship?.LocallyControlled == true);
    }

    private void ReceiveProjectile(ProjectileEvent flight, ShipController? ship, double tick) =>
        _effects.EnqueueProjectile(flight, ship, _network.IsHost() || ship?.LocallyControlled == true);

    private void Clear(long cutoff) => _effects.Clear(cutoff, _network.SynchronizationCoordinator?.Session ?? default);

    private void Advance()
    {
        if (_network.SynchronizationCoordinator is not { } synchronization) return;
        var fraction = _network.IsHost() ? Engine.GetPhysicsInterpolationFraction() : 0;
        _effects.Advance(synchronization.WeaponLocalPresentationTick + fraction, synchronization.PresentationTick + fraction);
    }

    public override void _Process(double delta) => Advance();

    public override void _ExitTree()
    {
        if (_network == null) return;
        _effects.ShieldHit -= RippleShield;
        _network.ShotReceived -= Receive;
        _network.ProjectileReceived -= ReceiveProjectile;
        _network.ShotPresentationCleared -= Clear;
    }
}
