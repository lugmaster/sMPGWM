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
        // Apply confirmed shots after the coordinator interpolates ships and aims idle turrets.
        ProcessPriority = 1;
        _network = network;
        _effects = effects;
        effects.TurretFired += AimTurret;
        effects.ShieldHit += RippleShield;
        network.ShotReceived += Receive;
        network.ProjectileReceived += ReceiveProjectile;
        network.ShotPresentationCleared += Clear;
    }

    private void AimTurret(long owner, int mount, float angle)
    {
        var world = _network.GameWorld;
        if (owner < 0) world.StationPool?.AimShot(-owner, mount, angle);
        else if (_network.ResolveNetworkEntity((int)owner) is { } id && world.Entities.TryGetValue(id, out var ship))
            ship.ShipPresentation.Turrets?.AimShot(mount, angle);
    }

    private void RippleShield(ShieldImpact impact)
    {
        if (_network.ResolveNetworkEntity(impact.Entity) is { } id &&
            _network.GameWorld.Entities.TryGetValue(id, out var ship))
            ship.ShipPresentation.PresentShieldContact(new(impact.Revision, impact.LocalPoint));
    }

    // Both timelines coincide on the host. Only the player's own shots get local audio priority.
    private void Receive(AcceptedShot shot, ShipController? ship, double tick) =>
        _effects.Enqueue(shot, ship, ship?.LocallyControlled == true);

    private void ReceiveProjectile(ProjectileEvent flight, ShipController? ship, double tick) =>
        _effects.EnqueueProjectile(flight, ship, ship?.LocallyControlled == true);

    private void Clear(long cutoff) => _effects.Clear(cutoff, _network.SynchronizationCoordinator?.Session ?? default);

    public override void _Process(double delta)
    {
        if (_network.SynchronizationCoordinator is not { } synchronization) return;
        var (local, remote) = synchronization.EffectPresentationTicks;
        _effects.Advance(local, remote);
    }

    public override void _ExitTree()
    {
        if (_network == null) return;
        _effects.TurretFired -= AimTurret;
        _effects.ShieldHit -= RippleShield;
        _network.ShotReceived -= Receive;
        _network.ProjectileReceived -= ReceiveProjectile;
        _network.ShotPresentationCleared -= Clear;
    }
}
