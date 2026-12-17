using System;
using System.Collections.Generic;
using Godot;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Scripts.WeaponSystem;

internal sealed class MountedTurrets
{
    private readonly ItemEntity[] _items;
    private readonly ShipWeaponController.Binding[] _bindings;
    private long _modifierRevision = -1;
    internal IReadOnlyList<Vector2> Points { get; }
    internal IReadOnlyList<WeaponItemDefinition> Weapons { get; }

    internal MountedTurrets(IReadOnlyList<WeaponItemDefinition> weapons, IReadOnlyList<Vector2> points)
    {
        Weapons = weapons;
        Points = points;
        _items = new ItemEntity[weapons.Count];
        _bindings = new ShipWeaponController.Binding[weapons.Count];
        for (var i = 0; i < _items.Length; i++)
            _items[i] = new ItemEntity(ItemEntityId.Create(), weapons[i], 1);
    }

    internal ReadOnlySpan<ShipWeaponController.Binding> Bind(ShipRuntime? ship)
    {
        var revision = ship?.WeaponModifierRevision ?? 0;
        if (revision == _modifierRevision) return _bindings;
        for (var i = 0; i < _items.Length; i++)
        {
            var weapon = Weapons[i];
            var values = ship?.ResolveWeaponValues(weapon) ?? WeaponValueResolver.Resolve(weapon);
            _bindings[i] = new(_items[i], weapon, values, _items[i].WeaponExecutionPlan!, 0);
        }
        _modifierRevision = revision;
        return _bindings;
    }

    internal void ResetCooldowns()
    {
        foreach (var item in _items) item.WeaponRuntimeState!.ReloadFully(resetCooldown: true);
    }

    internal ItemEntity[] Capture()
    {
        var items = new ItemEntity[_items.Length];
        for (var i = 0; i < items.Length; i++) items[i] = _items[i].Copy();
        return items;
    }

    internal void Restore(ItemEntity[] items)
    {
        if (items.Length != _items.Length) throw new ArgumentException("Restored turret count does not match mount count.");
        for (var i = 0; i < items.Length; i++)
        {
            if (!ReferenceEquals(items[i].ItemDefinition, Weapons[i]))
                throw new ArgumentException("Restored turret does not match the mounted weapon.");
            _items[i] = items[i].Copy();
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
