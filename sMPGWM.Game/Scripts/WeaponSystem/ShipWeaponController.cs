using GodotAdvancedLogger.addons.godot_advanced_logger.core;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.ProjectileSystem;
using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Scripts.WeaponSystem;

public sealed class ShipWeaponController(ShipController ship)
{
    private static readonly ContextLogger Log = new(nameof(ShipWeaponController));

    public static void ValidateDefinition(ItemDefinition definition) => WeaponDefinitionCompiler.Prepare(definition);

    private EquipmentSnapshot? _snapshot;
    private long _modifierRevision = -1;
    private long _effectiveRevision;
    private EffectiveWeaponValues[] _values = System.Array.Empty<EffectiveWeaponValues>();
    public long EffectiveRevision { get { Refresh(); return _effectiveRevision; } }

    public EffectiveWeaponValues GetEffectiveValues(int slot)
    {
        Refresh();
        if ((uint)slot >= _values.Length || ship.EquipmentController.EquipmentSnapshot.Slots[slot]?.ItemDefinition is not WeaponItemDefinition)
            throw new System.ArgumentOutOfRangeException(nameof(slot));
        return _values[slot];
    }

    private readonly Binding[] _bindings = new Binding[ship.Definition?.Enemy == null ? WeaponSlotPolicy.MaxSlots : 1];
    internal int Count { get; private set; }
    internal Binding GetBinding(int index) => _bindings[index];
    internal WeaponGroupConfiguration? Groups => _snapshot?.WeaponGroupConfiguration;
    internal Binding GetPairedBinding(int index) =>
        _bindings[index] with { Values = _values[_snapshot!.WeaponGroupConfiguration.Bindings[index].Slot] };

    internal void Refresh()
    {
        if (ship.Definition.Enemy is { } enemy)
        {
            if (_bindings[0].Id == ship.ShipRuntime.EnemyWeaponId) return;
            _bindings[0] = ship.ShipRuntime.BindEnemyWeapon(enemy.Weapon);
            Count = 1;
            _effectiveRevision++;
            return;
        }
        var snapshot = ship.EquipmentController.EquipmentSnapshot;
        var modifiers = ship.ShipRuntime.WeaponModifierRevision;
        if (ReferenceEquals(snapshot, _snapshot) && modifiers == _modifierRevision) return;
        if (_values.Length != snapshot.Slots.Count) _values = new EffectiveWeaponValues[snapshot.Slots.Count];
        else System.Array.Clear(_values);
        _modifierRevision = modifiers;
        _effectiveRevision++;
        System.Array.Clear(_bindings);
        _snapshot = snapshot;
        Count = 0;
        var groups = snapshot.WeaponGroupConfiguration;
        var bonusPercent = 0d;
        for (var i = 0; i < groups.Bindings.Count; i++)
        {
            var group = groups.Bindings[i];
            var item = snapshot.Slots[group.Slot];
            if (item?.ItemDefinition is not WeaponItemDefinition weapon || item.Id != group.Item ||
                item.WeaponExecutionPlan is not { } plan || item.WeaponRuntimeState == null) continue;
            if (Count == _bindings.Length) throw new System.InvalidOperationException("Weapon binding capacity exceeded.");
            var values = ship.ShipRuntime.ResolveWeaponValues(weapon);
            _bindings[Count++] = new(item, weapon, values, plan, group.Mask);
            _values[group.Slot] = values;
            bonusPercent = weapon.SetBonusPercent;
        }
        if (groups.SharedGroups != 0)
        {
            var first = _bindings[0].Values;
            var second = _bindings[1].Values;
            _values[groups.Bindings[0].Slot] = first.PairedWith(second, bonusPercent);
            _values[groups.Bindings[1].Slot] = second.PairedWith(first, bonusPercent);
        }
        if (Log.IsEnabled(LogLevel.Debug)) Log.Debug($"Weapon bindings rebuilt: entity={ship.EntityId}, equipmentRevision={snapshot.Revision}, modifierRevision={modifiers}, weapons={Count}.");
    }

    internal readonly record struct Binding(ulong Id, WeaponRuntimeState State, EffectiveWeaponValues Values,
        double Range, double SpreadDegrees, double EnergyPerShot, int Profile, byte Groups,
        TargetCategories Targets, TargetCategories AffectedTargets,
        float ProjectileSpeed = 0, double FlightDurationTicks = 0, ProjectileDefinition? Projectile = null)
    {
        internal Binding(ItemEntity item, WeaponItemDefinition weapon, EffectiveWeaponValues values, WeaponExecutionPlan plan, byte groups)
            : this(item.Id.Value, item.WeaponRuntimeState!, values, weapon.Range, weapon.SpreadDegrees,
                weapon.Supply is EnergySupplyDefinition energy ? energy.EnergyPerShot : 0, plan.Profile, groups,
                weapon.Targets, weapon.AffectedTargets, plan.ProjectileSpeed, plan.FlightDurationTicks, weapon.Projectile) { }
    }
}
