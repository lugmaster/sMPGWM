using System;
using System.Collections.Generic;
using Godot;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.CollisionSystem;
using sMPGWM.Scripts.CombatSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WeaponSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Scripts.ProjectileSystem;

public sealed class ProjectilePool
{
    public const int Capacity = 512;
    private readonly ProjectileFlight[] _flights = new ProjectileFlight[Capacity];
    private long _lastTick = -1;
    public int Count { get; private set; }
    public int HighWater { get; private set; }
    public long Rejected { get; private set; }
    public ReadOnlySpan<ProjectileFlight> Active => _flights.AsSpan(0, Count);

    internal bool CanLaunch(int count = 1)
    {
        if (Count <= Capacity - count) return true;
        Rejected += count;
        return false;
    }

    internal void Launch(in ProjectileFlight flight)
    {
        _flights[Count++] = flight;
        HighWater = Math.Max(HighWater, Count);
    }

    internal void LaunchAbility(GameWorld world, ShipController ship, ShipController target, LaunchProjectileEffect effect,
        long instance, long tick, GameplayCatalogues data, TargetCategories targets, TargetCategories affectedTargets,
        EffectSource sourceId = EffectSource.None)
    {
        if (!world.AuthoritativeItems || world.Projectiles != this || Count == Capacity)
            throw new InvalidOperationException("Ability flight requires a free authoritative projectile slot.");
        var projectile = data.Projectiles.GetById(effect.ProjectileId);
        var profile = data.WeaponPresentations.GetById(effect.PresentationId).Index;
        var direction = ship.GlobalPosition.DirectionTo(target.GlobalPosition);
        if (direction == Vector2.Zero) direction = ship.GlobalTransform.X.Normalized();
        Launch(new(ship.EntityId, ship.ShipRuntime.FactionId, ship.ControllingPlayer?.ControlGeneration ?? 0,
            ProjectileEvent.AbilityFlag | (ulong)instance, 1, 0, profile, tick, ship.GlobalPosition,
            direction * (float)projectile.Flight.Speed, projectile.Flight.DurationTicks, DamageRequest.Neutral(0), targets, affectedTargets)
        {
            ShooterInstanceId = ship.ShipInstanceId,
            SourceId = sourceId,
            IgnoreShooterUntilClear = (targets & TargetCategories.Self) != 0 && !ReferenceEquals(target, ship),
            Definition = projectile,
            Target = projectile.Flight.Guidance == null ? default : new(target.EntityId, 0, target.DiscontinuityRevision)
        });
    }

    internal void Advance(GameWorld world, HitscanQuery query, long tick,
        Action<ProjectileFlight, HitscanContact> complete)
    {
        if (tick <= _lastTick) return;
        var kept = 0;
        string? shooter = null;
        var faction = 0;
        var preparedTargets = TargetCategories.None;
        var selectedStationId = 0L;
        for (var i = 0; i < Count; i++)
        {
            ref var flight = ref _flights[i];
            if (tick <= flight.LaunchTick)
            {
                if (kept != i) _flights[kept] = flight;
                kept++;
                continue;
            }
            var previous = Math.Max(_lastTick, flight.LaunchTick);
            var origin = flight.PositionAt(previous);
            if ((flight.Item & ProjectileEvent.AbilityFlag) == 0 &&
                world.Entities.TryGetValue(flight.ShooterId, out var owner) && owner.ShipInstanceId == flight.ShooterInstanceId &&
                (owner.ControllingPlayer?.Account?.RuntimeId ?? 0) == flight.AttackerAccountId)
            {
                var allowed = owner.ShipRuntime.AllowedWeaponTargets();
                if (flight.AllowedTargets != allowed) flight = flight with { AllowedTargets = allowed };
            }
            var targets = flight.Targets & flight.AllowedTargets;
            if (flight.IgnoreShooterUntilClear)
            {
                if (world.Entities.TryGetValue(flight.ShooterId, out var source) &&
                    ShipPreparation.Get(source.Definition.Presentation).ColliderBounds.HasPoint(source.ToLocal(origin)))
                    targets &= ~TargetCategories.Self;
                else flight = flight with { IgnoreShooterUntilClear = false };
            }
            if (shooter != flight.ShooterId || faction != flight.FactionId || preparedTargets != targets ||
                selectedStationId != flight.SelectedStationId)
            {
                shooter = flight.ShooterId;
                faction = flight.FactionId;
                preparedTargets = targets;
                selectedStationId = flight.SelectedStationId;
                query.Prepare(world, shooter, faction, targets, selectedStationId);
            }
            if (flight.Target != default) flight = flight.Steer(world, origin, previous, tick);
            var contact = query.Cast(origin, flight.PositionAt(tick));
            if (contact.Hit || tick - flight.LaunchTick >= flight.DurationTicks)
                complete(flight, contact);
            else
            {
                // Compact in launch order so simultaneous contacts keep a stable damage order.
                if (kept != i) _flights[kept] = flight;
                kept++;
            }
        }
        if (kept < Count) Array.Clear(_flights, kept, Count - kept);
        Count = kept;
        _lastTick = tick;
    }

    internal void Restore(IReadOnlyList<ProjectileFlight> active, long tick)
    {
        Clear();
        _lastTick = tick;
        for (var i = 0; i < active.Count; i++) Launch(active[i]);
    }

    internal void Clear()
    {
        Array.Clear(_flights, 0, Count);
        Count = HighWater = 0;
        Rejected = 0;
        _lastTick = -1;
    }
}
