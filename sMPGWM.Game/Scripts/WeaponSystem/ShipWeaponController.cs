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
        for (var i = 0; i < snapshot.Slots.Count; i++)
            if (snapshot.Slots[i]?.ItemDefinition is WeaponItemDefinition weaponDefinition)
                _values[i] = ship.ShipRuntime.ResolveWeaponValues(weaponDefinition);
        _modifierRevision = modifiers;
        _effectiveRevision++;
        System.Array.Clear(_bindings);
        _snapshot = snapshot;
        Count = 0;
        foreach (var group in snapshot.WeaponGroupConfiguration.Bindings)
        {
            var item = snapshot.Slots[group.Slot];
            if (item?.ItemDefinition is not WeaponItemDefinition weapon || item.Id != group.Item ||
                item.WeaponExecutionPlan is not { } plan || item.WeaponRuntimeState == null) continue;
            if (Count == _bindings.Length) throw new System.InvalidOperationException("Weapon binding capacity exceeded.");
            _bindings[Count++] = new(item, weapon, _values[group.Slot], plan, (byte)((group.Primary ? 1 : 0) | (group.Secondary ? 2 : 0)));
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
