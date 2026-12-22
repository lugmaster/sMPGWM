using System;
using Godot;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.CollisionSystem;
using sMPGWM.Scripts.CombatSystem;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.ProjectileSystem;
using sMPGWM.Scripts.SensorSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.SpaceStationSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Scripts.WeaponSystem;

/// <summary>Runs after authoritative movement, never from prediction replay.</summary>
public sealed class WeaponSimulation : IDisposable
{
    private readonly GameWorld _world;
    private readonly AbilityRuntime _abilities;
    private readonly ShipController[] _recipients = new ShipController[NetworkSystem.WorldTopology.MaxEntities];
    private readonly HitscanQuery _query = new();
    private readonly ShipController[] _shooters = new ShipController[NetworkSystem.WorldTopology.MaxEntities];
    private long _shooterTopologyRevision = -1;
    private PendingHit[] _hits = new PendingHit[NetworkSystem.WorldTopology.MaxEntities * WeaponSlotPolicy.MaxSlots + ProjectilePool.Capacity];
    private readonly Action<ProjectileFlight, HitscanContact> _completeFlight;
    private Guid _session;
    private long _tick;
    private int _hitCount;
    public Func<string, int>? EntityIndex { get; set; }
    public Func<int, string?>? ResolveEntity { get; set; }
    public Action<AcceptedShot>? Accepted { get; set; }
    public Action<ProjectileEvent>? ProjectileChanged { get; set; }
    internal Action<ShipController, ShipController>? WeaponHit { get; set; }
    public Func<Guid>? Session { get; set; }
    public long AcceptedCount { get; private set; }

    public WeaponSimulation(GameWorld world, AbilityRuntime abilities)
    {
        _world = world;
        _abilities = abilities;
        _completeFlight = CompleteFlight;
    }

    public void MaintainReloads(long tick)
    {
        foreach (var ship in _world.Ships) ship.ShipRuntime.MaintainReloads(tick);
    }

    public void Step(long tick, Func<int, bool> ready)
    {
        if (EntityIndex == null || Session == null) return;
        var session = Session();
        if (session == Guid.Empty) return;
        var shooters = _shooters.AsSpan(0, _world.Ships.Count);
        if (_shooterTopologyRevision != _world.TopologyRevision)
        {
            _world.Ships.CopyTo(_shooters, 0);
            _shooters.AsSpan(shooters.Length).Clear();
            shooters.Sort(static (left, right) => string.CompareOrdinal(left.EntityId, right.EntityId));
            _shooterTopologyRevision = _world.TopologyRevision;
        }
        foreach (var ship in shooters) ship.ForceUpdateTransform();
        _session = session;
        _tick = tick;
        _hitCount = 0;
        var pool = _world.Projectiles;
        pool.Advance(_world, _query, tick, _completeFlight);
        var completed = _hitCount;
        var firstLaunch = pool.Count;
        while (firstLaunch > 0 && pool.Active[firstLaunch - 1].LaunchTick == tick) firstLaunch--;
        foreach (var ship in shooters)
        {
            if (ship.ControllingPlayer is { } player && !ready(player.ControllingPeerId)) continue;
            if (ship.ControllingPlayer != null || _world.AuthoritativeItems && ship.Agent != null)
                Fire(ship, tick, session);
            if (_world.AuthoritativeItems && ship.ShipRuntime is { Turrets: { } turrets, WeaponsAvailable: true, IsOnStandby: false })
                FireTurrets(turrets, ship.GlobalTransform, ship.ShipRuntime.FactionId, ship, null);
        }
        if (_world.AuthoritativeItems)
        {
            var stations = _world.SpaceStations;
            for (var i = 0; i < stations.Count; i++)
            {
                var station = stations[i];
                if (!station.Active || station.Turrets is not { } turrets || station.Runtime.Destroyed) continue;
                FireTurrets(turrets, new Transform2D(0, station.Position), station.Definition.FactionId, null, station);
            }
        }
        ResolveContacts(tick);
        PresentShots(session, tick, completed, firstLaunch);
        Array.Clear(_hits, 0, _hitCount);
    }

    private void ResolveContacts(long tick)
    {
        // Admit every shot before damage so lethal hits cannot suppress same-tick trades.
        for (var i = 0; i < _hitCount; i++)
        {
            var pending = _hits[i];
            var impact = default(ShieldImpact);
            var previousRevision = 0L;
            if (pending.Target is { } target && !target.ShipRuntime.StationProtectionAvailable &&
                target.ShipRuntime.ShieldProtectionAvailable)
            {
                var index = EntityIndex!(target.EntityId);
                previousRevision = target.ShipRuntime.Revision;
                if (index > 0) impact = new(index, target.ToLocal(pending.Shot.Endpoint));
            }
            bool shieldContact;
            if (pending.Projectile != null)
                shieldContact = ResolveImpact(pending, tick);
            else
            {
                var damage = pending.StationId > 0
                    ? _world.DamageSpaceStation(pending.StationId, pending.Damage,
                        tick * GamePlaySystem.SimulationTiming.DeltaSeconds, pending.AttackerAccountId)
                    : pending.Target?.ShipRuntime.ResolveDamage(pending.Damage, tick, attackerInstance: pending.ShooterInstanceId) ?? default;
                shieldContact = damage.ShieldContact;
            }
            if (!shieldContact) impact = default;
            else if (impact.Entity > 0)
                impact = pending.Target!.RecordShieldImpact(impact.Entity, impact.LocalPoint, previousRevision);
            _hits[i] = pending with
            {
                Shot = pending.Shot with { ShieldContact = shieldContact, ShieldImpact = impact }
            };
            if (pending.Target is { } hit && !pending.Shot.IsTurret && pending.Shot.Generation > 0 &&
                (pending.Shot.Item & ProjectileEvent.AbilityFlag) == 0 &&
                pending.ShooterId != null && _world.Entities.TryGetValue(pending.ShooterId, out var shooter) &&
                shooter.ShipInstanceId == pending.ShooterInstanceId &&
                shooter.ControllingPlayer?.ControlGeneration == pending.Shot.Generation)
                WeaponHit?.Invoke(shooter, hit);
        }
    }

    private bool ResolveImpact(in PendingHit hit, long tick)
    {
        var projectile = hit.Projectile!;
        var shieldContact = ProjectileBlast.Apply(_world, hit.Shot.Endpoint, projectile.BlastRadius, hit.ShooterId!,
            hit.FactionId, hit.Targets, hit.AffectedTargets, hit.Target, hit.StationId, hit.Damage, tick, _recipients, out var count,
            hit.AttackerAccountId, hit.ShooterInstanceId);
        if (count == 0) return shieldContact;
        var targets = _recipients.AsSpan(0, count);
        // First contact retires the flight. Its entries each receive exactly one activation.
        foreach (var entry in projectile.Abilities)
        {
            var caster = _world.Entities.TryGetValue(hit.ShooterId!, out var ship) &&
                ship.ShipInstanceId == hit.ShooterInstanceId && ship.ShipRuntime.IsAlive ? ship.ShipRuntime : null;
            _abilities.ActivateImpact(entry, caster, hit.ShooterId!, hit.FactionId, targets, tick, hit.SourceId);
        }
        targets.Clear();
        return shieldContact;
    }

    private void PresentShots(Guid session, long tick, int completed, int firstLaunch)
    {
        if (ProjectileChanged != null)
        {
            for (var i = 0; i < completed; i++)
            {
                var shot = _hits[i].Shot;
                ProjectileChanged(new(session, tick, shot.Item, shot.Sequence, shot.Entity, shot.Generation,
                    shot.Muzzle, shot.Profile, shot.Origin, default, 0, shot.Endpoint, shot.Normal,
                    shot.ShieldContact, shot.Hit ? ProjectileEventKind.Impact : ProjectileEventKind.Expire)
                    { TargetContact = shot.TargetContact, ShieldImpact = shot.ShieldImpact });
            }
            foreach (ref readonly var flight in _world.Projectiles.Active[..firstLaunch])
                if (flight.CorrectionDue(tick))
                    ProjectileChanged(flight.StartEvent(session, EntityIndex!(flight.ShooterId), ProjectileEventKind.Correction));
            foreach (ref readonly var flight in _world.Projectiles.Active[firstLaunch..])
                ProjectileChanged(flight.StartEvent(session, EntityIndex!(flight.ShooterId), ProjectileEventKind.Launch));
        }
        for (var i = completed; i < _hitCount; i++) Accepted?.Invoke(_hits[i].Shot);
    }

    public void VisitProjectiles(Action<ProjectileEvent> visit)
    {
        if (Session == null || EntityIndex == null) return;
        var session = Session();
        if (session == Guid.Empty) return;
        foreach (ref readonly var flight in _world.Projectiles.Active)
            visit(flight.StartEvent(session, EntityIndex(flight.ShooterId), ProjectileEventKind.Baseline));
    }

    private static bool IsTargetContact(in HitscanContact contact) =>
        contact.Target?.ShipRuntime.IsAlive == true || contact.StationInstanceId > 0;

    private void CompleteFlight(ProjectileFlight flight, HitscanContact contact)
    {
        _hits[_hitCount++] = new(new(_session, _tick, flight.Item, EntityIndex!(flight.ShooterId),
            flight.Generation, flight.Sequence, flight.Profile, flight.Muzzle, flight.Origin, contact.Position,
            contact.Normal, contact.Hit, false) { TargetContact = IsTargetContact(contact) },
            contact.Target, contact.StationInstanceId, flight.Damage,
            contact.Hit ? flight.Definition : null, flight.ShooterId, flight.FactionId, flight.ShooterInstanceId,
            flight.Targets & flight.AllowedTargets, flight.AffectedTargets & flight.AllowedTargets, flight.AttackerAccountId,
            flight.SourceId);
    }

    private bool ProtectedSelection(ShipController shooter, long selection, TargetCategories allowed, out long selectedStationId)
    {
        selectedStationId = 0;
        if (selection is > 0 and <= int.MaxValue && ResolveEntity?.Invoke((int)selection) is { } id &&
            _world.Entities.TryGetValue(id, out var target) && target.ShipRuntime.IsAlive)
            return !allowed.Allows(shooter.ShipRuntime, target.ShipRuntime);
        if (ShipSensorController.ResolveStationSelection(_world, shooter, selection) is not { } station) return false;
        selectedStationId = station.Id;
        return !allowed.Allows(shooter.ShipRuntime.FactionId, station.Definition.FactionId, false);
    }

    private void Fire(ShipController ship, long tick, Guid session)
    {
        var weapons = ship.ShipWeaponController;
        weapons.Refresh();
        var input = ship.WeaponInput;
        var allowed = ship.ShipRuntime.AllowedWeaponTargets();
        var selectedStationId = 0L;
        var enabled = ship.ShipRuntime.IsEnemy || input.WeaponRevision == ship.EquipmentController.Revision &&
            (input.WeaponTarget == 0 || !ProtectedSelection(ship, input.WeaponTarget, allowed, out selectedStationId));
        TargetCategories? preparedTargets = null;
        var fixtures = ship.ShipRuntime.WeaponFixturePoints;
        var assigned = weapons.Groups?.AssignedCount ?? 1;
        var paired = weapons.Groups is { } groups && (groups.SharedGroups & input.FireMask) != 0;
        if (paired && !TryFirePair(ship.ShipRuntime, weapons, tick, enabled && fixtures.Count != 0, allowed)) return;
        for (var i = 0; i < weapons.Count; i++)
        {
            var binding = paired ? weapons.GetPairedBinding(i) : weapons.GetBinding(i);
            var targets = binding.Targets & allowed;
            if (!paired)
            {
                var requested = enabled && fixtures.Count != 0 && targets != TargetCategories.None && (input.FireMask & binding.Groups) != 0;
                if (!ship.ShipRuntime.PrepareShotAdmission(binding, tick, requested, out var admission) ||
                    binding.ProjectileSpeed > 0 && !_world.Projectiles.CanLaunch() ||
                    !ship.ShipRuntime.CommitShotAdmission(admission)) continue;
            }
            var sequence = binding.State.Sequence;
            var muzzle = WeaponSlotPolicy.MuzzleIndex(assigned, i, sequence, fixtures.Count);
            var selfOnly = binding.Targets == TargetCategories.Self;
            var origin = selfOnly ? ship.GlobalPosition : ship.GlobalTransform * fixtures[muzzle];
            var direction = ship.GlobalTransform.X.Normalized().Rotated(Spread(binding.Id, sequence, binding.SpreadDegrees));
            if (binding.ProjectileSpeed > 0)
            {
                _world.Projectiles.Launch(new(ship.EntityId, ship.ShipRuntime.FactionId,
                    ship.ControllingPlayer?.ControlGeneration ?? 0, binding.Id, sequence, muzzle, binding.Profile,
                    tick, origin, direction * binding.ProjectileSpeed, binding.FlightDurationTicks, binding.Values.DamageRequest,
                    binding.Targets, binding.AffectedTargets)
                {
                    Definition = binding.Projectile,
                    ShooterInstanceId = ship.ShipInstanceId,
                    AttackerAccountId = ship.ControllingPlayer?.Account?.RuntimeId ?? 0,
                    AllowedTargets = allowed,
                    SelectedStationId = selectedStationId,
                    IgnoreShooterUntilClear = !selfOnly && (binding.Targets & TargetCategories.Self) != 0,
                    Target = binding.Projectile?.Flight.Guidance == null ? default :
                        ProjectileTarget.Select(_world, ship, input.WeaponTarget, ResolveEntity, targets)
                });
                AcceptedCount++;
                continue;
            }
            if (!selfOnly) targets &= ~TargetCategories.Self;
            if (preparedTargets != targets)
            {
                _query.Prepare(_world, ship, targets, selectedStationId);
                preparedTargets = targets;
            }
            var contact = _query.Cast(origin, origin + direction * (float)binding.Range);
            var target = contact.Target;
            QueueHitscan(binding, EntityIndex!(ship.EntityId), ship.ControllingPlayer?.ControlGeneration ?? 0,
                muzzle, origin, contact, target != null && targets.Allows(ship.ShipRuntime, target.ShipRuntime) ? target : null,
                ship);
        }
    }

    private bool TryFirePair(ShipRuntime runtime, ShipWeaponController weapons, long tick, bool enabled, TargetCategories allowed)
    {
        var left = weapons.GetPairedBinding(0);
        var right = weapons.GetPairedBinding(1);
        var requested = enabled && (left.Targets & allowed) != 0 && (right.Targets & allowed) != 0;
        var leftReady = runtime.PrepareShotAdmission(left, tick, requested, out var first);
        var rightReady = runtime.PrepareShotAdmission(right, tick, requested, out var second);
        if (!leftReady || !rightReady)
        {
            if (leftReady) left.State.WaitForPartner(tick);
            if (rightReady) right.State.WaitForPartner(tick);
            return false;
        }
        var flights = (left.ProjectileSpeed > 0 ? 1 : 0) + (right.ProjectileSpeed > 0 ? 1 : 0);
        return (flights == 0 || _world.Projectiles.CanLaunch(flights)) && runtime.CommitShotAdmission(first, second);
    }

    private void FireTurrets(MountedTurrets turrets, Transform2D transform, int faction,
        ShipController? ship, SpaceStationInstance? station)
    {
        var bindings = turrets.Bind(ship?.ShipRuntime);
        var prepared = false;
        for (var i = 0; i < bindings.Length; i++)
        {
            ref readonly var binding = ref bindings[i];
            var pivot = transform * turrets.Points[i];
            var tracking = MountedTurrets.TryAim(_world, pivot, faction, binding.Range, false, out var target);
            if (ship != null)
            {
                if (!ship.ShipRuntime.PrepareShotAdmission(binding, _tick, tracking, out var admission) ||
                    !ship.ShipRuntime.CommitShotAdmission(admission)) continue;
            }
            else if (!AcceptStationShot(station!, binding, tracking)) continue;

            var sequence = binding.State.Sequence;
            var muzzles = turrets.Weapons[i].TurretPresentation.MuzzlePoints;
            var muzzle = (int)((sequence - 1) % muzzles.Count);
            var origin = pivot + muzzles[muzzle].Rotated((target - pivot).Angle());
            var direction = (target - origin).Normalized().Rotated(Spread(binding.Id, sequence, binding.SpreadDegrees));
            if (!prepared)
            {
                _query.Prepare(_world, ship?.EntityId ?? string.Empty, faction, TargetCategories.Enemy);
                prepared = true;
            }
            var contact = _query.Cast(origin, origin + direction * (float)binding.Range);
            var owner = ship == null ? -station!.Id : EntityIndex!(ship.EntityId);
            QueueHitscan(binding, AcceptedShot.TurretEntity - i, owner, muzzle, origin, contact, contact.Target, ship);
        }
    }

    private bool AcceptStationShot(SpaceStationInstance station, in ShipWeaponController.Binding binding, bool tracking)
    {
        var state = binding.State;
        var speed = binding.Values.AttackSpeed;
        if (!tracking || !state.CanAccept(_tick, speed)) return state.TryAccept(_tick, speed, tracking);
        state.ValidateAcceptance(_tick, speed);
        if (!station.Runtime.TrySpendEnergy(binding.EnergyPerShot)) return state.TryAccept(_tick, speed, false);
        if (binding.EnergyPerShot > 0) station.Revision = checked(station.Revision + 1);
        return state.TryAccept(_tick, speed, true);
    }

    private void QueueHitscan(in ShipWeaponController.Binding binding, int entity, long generation, int muzzle,
        Vector2 origin, in HitscanContact contact, ShipController? target, ShipController? shooter)
    {
        if (_hitCount == _hits.Length) Array.Resize(ref _hits, checked(_hits.Length * 2));
        AcceptedCount++;
        _hits[_hitCount++] = new(new(_session, _tick, binding.Id, entity, generation, binding.State.Sequence,
            binding.Profile, muzzle, origin, contact.Position, contact.Normal, contact.Hit, false)
            { TargetContact = IsTargetContact(contact) },
            target, contact.StationInstanceId, binding.Values.DamageRequest, ShooterId: shooter?.EntityId,
            ShooterInstanceId: shooter?.ShipInstanceId ?? Guid.Empty, AttackerAccountId: shooter?.ControllingPlayer?.Account?.RuntimeId ?? 0);
    }

    public static float Spread(ulong item, long sequence, double degrees)
    {
        // SplitMix64 is stable across hosts, runtimes and restores.
        var value = unchecked(item + (ulong)sequence * 0x9E3779B97F4A7C15UL);
        value = unchecked((value ^ (value >> 30)) * 0xBF58476D1CE4E5B9UL);
        value = unchecked((value ^ (value >> 27)) * 0x94D049BB133111EBUL);
        value ^= value >> 31;
        return (float)(((value >> 11) * (1.0 / 9007199254740992.0) - .5) * degrees * Math.PI / 180);
    }

    public void Dispose()
    {
        Accepted = null; ProjectileChanged = null; WeaponHit = null; EntityIndex = null; ResolveEntity = null; Session = null;
        Array.Clear(_shooters);
        Array.Clear(_hits);
        Array.Clear(_recipients);
        _query.Dispose();
    }

    private readonly record struct PendingHit(AcceptedShot Shot, ShipController? Target, long StationId, DamageRequest Damage,
        ProjectileDefinition? Projectile = null, string? ShooterId = null, int FactionId = 0, Guid ShooterInstanceId = default,
        TargetCategories Targets = TargetCategories.None, TargetCategories AffectedTargets = TargetCategories.None,
        long AttackerAccountId = 0, EffectSource SourceId = EffectSource.Weapon);
}




