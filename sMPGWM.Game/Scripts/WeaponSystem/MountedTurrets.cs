using System;
using System.Collections.Generic;
using Godot;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.UtilitySystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Scripts.WeaponSystem;

internal sealed class MountedTurrets
{
    internal readonly record struct State(ulong Id, TurretDefinition Definition, WeaponRuntimeState Weapon);

    private readonly ShipWeaponController.Binding[] _bindings;
    private long _modifierRevision = -1;
    internal IReadOnlyList<Vector2> Points { get; }
    internal IReadOnlyList<TurretDefinition> Weapons { get; }

    internal MountedTurrets(IReadOnlyList<TurretDefinition> weapons, IReadOnlyList<Vector2> points)
    {
        Weapons = weapons;
        Points = points;
        _bindings = new ShipWeaponController.Binding[weapons.Count];
        for (var i = 0; i < _bindings.Length; i++)
        {
            var turret = weapons[i];
            _bindings[i] = new(RuntimeIds.Next(), new WeaponRuntimeState(0, 0), default, turret.Range,
                turret.SpreadDegrees, turret.EnergyPerShot, turret.Presentation.Index, 0,
                TargetCategories.Enemy, TargetCategories.None);
        }
    }

    internal ReadOnlySpan<ShipWeaponController.Binding> Bind(ShipRuntime? ship)
    {
        var revision = ship?.WeaponModifierRevision ?? 0;
        if (revision == _modifierRevision) return _bindings;
        for (var i = 0; i < _bindings.Length; i++)
        {
            var weapon = Weapons[i];
            var values = ship?.ResolveWeaponValues(weapon) ?? WeaponValueResolver.Resolve(weapon);
            _bindings[i] = _bindings[i] with { Values = values };
        }
        _modifierRevision = revision;
        return _bindings;
    }

    internal void ResetCooldowns()
    {
        foreach (ref readonly var binding in _bindings.AsSpan()) binding.State.ReloadFully(resetCooldown: true);
    }

    internal State[] Capture()
    {
        var states = new State[_bindings.Length];
        for (var i = 0; i < states.Length; i++)
            states[i] = new(_bindings[i].Id, Weapons[i], _bindings[i].State.Capture());
        return states;
    }

    internal void Restore(State[] states)
    {
        if (states.Length != _bindings.Length) throw new ArgumentException("Restored turret count does not match mount count.");
        for (var i = 0; i < states.Length; i++)
        {
            var state = states[i];
            if (state.Definition != Weapons[i])
                throw new ArgumentException("Restored turret does not match the mounted weapon.");
            _bindings[i].State.Restore(state.Weapon);
            _bindings[i] = _bindings[i] with { Id = state.Id };
        }
        _modifierRevision = -1;
    }

    internal static bool TryAim(GameWorld world, Vector2 pivot, int faction, double range, bool displayed, out Vector2 target)
    {
        var closest = range * range;
        string? selected = null;
        target = default;
        foreach (var candidate in world.Ships)
        {
            var runtime = candidate.ShipRuntime;
            if (!runtime.IsAlive || runtime.IsCloaked ||
                ShipRuntime.RelationBetween(faction, runtime.FactionId) != ShipRelation.Hostile) continue;
            var position = displayed ? candidate.DisplayedPosition : candidate.GlobalPosition;
            var distance = pivot.DistanceSquaredTo(position);
            if (distance > closest || distance == closest && selected != null &&
                string.CompareOrdinal(candidate.EntityId, selected) >= 0) continue;
            selected = candidate.EntityId;
            target = position;
            closest = distance;
        }
        return selected != null;
    }
}
