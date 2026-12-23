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
    private readonly (int Slot, EffectiveWeaponValues Grouped)[] _values =
        ship.Definition?.Enemy == null ? new (int, EffectiveWeaponValues)[WeaponSlotPolicy.MaxSlots] : [];
    public long EffectiveRevision { get { Refresh(); return _effectiveRevision; } }

    public EffectiveWeaponValues GetEffectiveValues(int slot)
    {
        Refresh();
        for (var i = 0; i < Count; i++)
            if (_snapshot != null && _values[i].Slot == slot) return _values[i].Grouped;
        throw new System.ArgumentOutOfRangeException(nameof(slot));
    }

    private readonly Binding[] _bindings = new Binding[ship.Definition?.Enemy == null ? WeaponSlotPolicy.MaxSlots : 1];
    internal int Count { get; private set; }
    internal Binding GetBinding(int index) => _bindings[index];
    internal WeaponGroupConfiguration? Groups => _snapshot?.WeaponGroupConfiguration;
    internal Binding GetPairedBinding(int index) =>
        _bindings[index] with { Values = _values[index].Grouped };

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
        _modifierRevision = modifiers;
        _effectiveRevision++;
        System.Array.Clear(_bindings);
        _snapshot = snapshot;
        Count = 0;
        var groups = snapshot.WeaponGroupConfiguration;
        for (var i = 0; i < groups.Bindings.Count; i++)
        {
            var group = groups.Bindings[i];
            var item = snapshot.Slots[group.Slot];
            if (item?.ItemDefinition is not WeaponItemDefinition weapon || item.Id != group.Item ||
                item.WeaponExecutionPlan is not { } plan || item.WeaponRuntimeState == null) continue;
            if (Count == _bindings.Length) throw new System.InvalidOperationException("Weapon binding capacity exceeded.");
            ref readonly var values = ref ship.ShipRuntime.GetEquippedWeapon(snapshot, item);
            _values[Count] = (group.Slot, values.Grouped);
            _bindings[Count++] = new(item, weapon, values.Solo, plan, group.Mask);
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
