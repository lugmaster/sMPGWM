using System;
using Godot;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WorldSystem;
using sMPGWM.Scripts.CollisionSystem;

namespace sMPGWM.Scripts.WeaponSystem;

/// <summary>Runs after authoritative movement, never from prediction replay.</summary>
public sealed class WeaponSimulation : IDisposable
{
    private readonly GameWorld _world;
    private readonly HitscanQuery _query = new();
    private readonly ShipController?[] _shooters = new ShipController[NetworkSystem.WorldTopology.MaxEntities];
    private readonly PendingHit[] _hits = new PendingHit[NetworkSystem.WorldTopology.MaxEntities * 9];
    private int _hitCount;
    public ReloadCommandProcessor ReloadCommandProcessor { get; }
    public Func<string, int>? EntityIndex { get; set; }
    public Action<AcceptedShot>? Accepted { get; set; }
    public Func<Guid>? Session { get; set; }
    public long AcceptedCount { get; private set; }

    public WeaponSimulation(GameWorld world)
    {
        _world = world;
        ReloadCommandProcessor = new(world);
    }

    public void MaintainReloads(long tick, Func<int, bool> ready)
    {
        foreach (var ship in _world.Ships) ship.ShipRuntime.MaintainReloads(tick);
        ReloadCommandProcessor.Step(tick, ready);
        foreach (var ship in _world.Ships) ship.ShipRuntime.MaintainReloads(tick);
    }

    public void Step(long tick, Func<int, bool> ready)
    {
        if (EntityIndex == null || Session == null) return;
        var session = Session();
        if (session == Guid.Empty) return;
        var count = 0;
        foreach (var entity in _world.Ships) entity.ForceUpdateTransform();
        foreach (var ship in _world.Ships) { if (ship.ControllingPlayer is { } player ? !ready(player.ControllingPeerId) : !_world.AuthoritativeItems || ship.Agent == null) continue;
            if (count == _shooters.Length) throw new InvalidOperationException("Weapon shooter capacity exceeded.");
            var at = count++;
            while (at > 0 && string.CompareOrdinal(_shooters[at - 1]!.EntityId, ship.EntityId) > 0)
            { _shooters[at] = _shooters[at - 1]; at--; }
            _shooters[at] = ship;
        }
        _hitCount = 0;
        for (var i = 0; i < count; i++) Fire(_shooters[i]!, tick, session);
        // Admit every shot before damage so lethal hits cannot suppress same-tick trades.
        for (var i = 0; i < _hitCount; i++)
        {
            var pending = _hits[i];
            var damage = pending.StationId > 0
                ? _world.DamageSpaceStation(pending.StationId, pending.Damage,
                    tick * GamePlaySystem.SimulationTiming.DeltaSeconds)
                : pending.Target?.ShipRuntime.ResolveDamage(pending.Damage) ?? default;
            _hits[i] = pending with { Shot = pending.Shot with { ShieldContact = damage.ShieldContact } };
        }
        for (var i = 0; i < _hitCount; i++) Accepted?.Invoke(_hits[i].Shot);
        Array.Clear(_hits, 0, _hitCount);
        Array.Clear(_shooters);
    }

    private void Fire(ShipController ship, long tick, Guid session)
    {
        var weapons = ship.ShipWeaponController;
        weapons.Refresh();
        var input = ship.ShipInputState;
        var enabled = input.ActiveFixture == EquipmentSystem.FixtureKind.Weapons && input.WeaponRevision == ship.EquipmentController.Revision;
        var queryPrepared = false;
        var fixtures = ship.ShipRuntime.WeaponFixturePoints;
        for (var i = 0; i < weapons.Count; i++)
        {
            var binding = weapons.GetBinding(i);
            var state = binding.Item.WeaponRuntimeState!;
            var requested = enabled && (input.FireMask & binding.Groups) != 0;
            if (!ship.ShipRuntime.PrepareShotAdmission(binding, tick, requested, out var admission)) continue;
            var sequence = checked(state.Sequence + 1);
            var muzzle = (int)((sequence - 1) % fixtures.Count);
            var origin = ship.GlobalTransform * fixtures[muzzle];
            var direction = ship.GlobalTransform.X.Normalized().Rotated(Spread(binding.Item.Id.Value, sequence, binding.Definition.SpreadDegrees));
            if (!queryPrepared)
            {
                _query.Prepare(_world, ship);
                queryPrepared = true;
            }
            var contact = _query.Cast(ship, origin, origin + direction * (float)binding.Definition.Range);
            var target = contact.Target;
            if (!ship.ShipRuntime.CommitShotAdmission(admission)) continue;
            AcceptedCount++;
            _hits[_hitCount++] = new(new(session, tick, binding.Item.Id.Value, EntityIndex!(ship.EntityId),
                ship.ControllingPlayer?.ControlGeneration ?? 0, sequence, binding.Profile, muzzle, origin, contact.Position, contact.Normal, contact.Hit, false),
                target != null && !ship.ShipRuntime.IsAllyOf(target.ShipRuntime) ? target : null, contact.StationInstanceId, binding.Values.Damage);
        }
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
        Accepted = null; EntityIndex = null; Session = null;
        Array.Clear(_shooters);
        Array.Clear(_hits);
        ReloadCommandProcessor.Clear();
        _query.Dispose();
    }

    private readonly record struct PendingHit(AcceptedShot Shot, ShipController? Target, long StationId, double Damage);
}




