using Godot;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WeaponSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Scripts.AudioSystem;

internal sealed class CombatMusic(GameWorld world)
{
    private const double CheckInterval = 0.1;
    private readonly float _radiusSquared = AudioSettings.CombatRadius * AudioSettings.CombatRadius;
    private bool _nearbyFire;
    private bool _active;
    private double _elapsed;
    private double _remaining;

    internal void OnShot(AcceptedShot shot, ShipController? ship, double tick) => ObserveFire(shot.Origin);

    internal void OnProjectile(ProjectileEvent projectile, ShipController? ship, double tick)
    {
        if (projectile.Kind == ProjectileEventKind.Launch) ObserveFire(projectile.Origin);
    }

    private void ObserveFire(Vector2 origin)
    {
        if (_active || _nearbyFire || world.LocalParticipant?.ControlledShip is not { } player) return;
        _nearbyFire = player.ShipRuntime.IsAlive && player.GlobalPosition.DistanceSquaredTo(origin) <= _radiusSquared;
    }

    internal MusicCategory Advance(double delta)
    {
        if (!_active && !_nearbyFire) return MusicCategory.Peaceful;
        _elapsed += delta;
        if (_elapsed >= CheckInterval)
        {
            _nearbyFire = false;
            if (HasNearbyHostile())
            {
                _active = true;
                _remaining = AudioSettings.CombatReleaseSeconds;
            }
            else
            {
                _remaining -= _elapsed;
                _active = _remaining > 0;
            }
            _elapsed = 0;
        }
        return _active ? MusicCategory.Combat : MusicCategory.Peaceful;
    }

    private bool HasNearbyHostile()
    {
        if (world.LocalParticipant?.ControlledShip is not { } player || !player.ShipRuntime.IsAlive) return false;
        var observer = player.ShipRuntime;
        var position = player.GlobalPosition;
        foreach (var ship in world.Ships)
        {
            var target = ship.ShipRuntime;
            if (target.IsAlive && target.IsVisibleTo(observer) && observer.RelationTo(target) == ShipRelation.Hostile &&
                position.DistanceSquaredTo(ship.GlobalPosition) <= _radiusSquared) return true;
        }
        for (var i = 0; i < world.SpaceStations.Count; i++)
        {
            var station = world.SpaceStations[i];
            if (station.Active && !station.Runtime.Destroyed &&
                ShipRuntime.RelationBetween(observer.FactionId, station.Definition.FactionId) == ShipRelation.Hostile &&
                position.DistanceSquaredTo(station.Position) <= _radiusSquared) return true;
        }
        return false;
    }
}
