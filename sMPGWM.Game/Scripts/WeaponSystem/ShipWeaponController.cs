using GodotAdvancedLogger.addons.godot_advanced_logger.core;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.ItemSystem;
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

    private readonly Binding[] _bindings = new Binding[9];
    internal int Count { get; private set; }
    internal Binding GetBinding(int index) => _bindings[index];

    internal void Refresh()
    {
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
            var profile = plan.Profile;
            if (Count == _bindings.Length) throw new System.InvalidOperationException("Weapon binding capacity exceeded.");
            _bindings[Count++] = new(item, weapon, _values[group.Slot], profile, (byte)((group.Primary ? 1 : 0) | (group.Secondary ? 2 : 0)));
        }
        if (Log.IsEnabled(LogLevel.Debug)) Log.Debug($"Weapon bindings rebuilt: entity={ship.EntityId}, equipmentRevision={snapshot.Revision}, modifierRevision={modifiers}, weapons={Count}.");
    }

    internal readonly record struct Binding(ItemEntity Item, WeaponItemDefinition Definition, EffectiveWeaponValues Values, int Profile, byte Groups);
}
