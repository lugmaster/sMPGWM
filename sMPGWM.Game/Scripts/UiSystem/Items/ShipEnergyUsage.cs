using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Scripts.UiSystem.Items;

internal static class ShipEnergyUsage
{
    // Shots are discrete costs. Display their sustained rate only while the group is firing.
    internal static double FiringDemand(ShipRuntime runtime, EquipmentSnapshot equipment, ShipInputState input)
    {
        if (input.FireMask == 0 || input.ActiveFixture != FixtureKind.Weapons || input.WeaponRevision != equipment.Revision ||
            runtime.StationDocked || !runtime.WeaponsAvailable) return 0;

        var demand = 0d;
        var bindings = equipment.WeaponGroupConfiguration.Bindings;
        for (var i = 0; i < bindings.Count; i++)
        {
            var binding = bindings[i];
            if (!(binding.Primary && (input.FireMask & 1) != 0 || binding.Secondary && (input.FireMask & 2) != 0)) continue;
            var item = equipment.Slots[binding.Slot];
            if (item?.Id != binding.Item || item.ItemDefinition is not WeaponItemDefinition weapon ||
                item.WeaponRuntimeState is not { LastAcceptedTick: >= 0 } state || runtime.AuthoritativeTick >= state.NextEligibleTick)
                continue;
            demand += FiringRate(runtime, weapon);
        }
        return demand;
    }

    internal static double FiringRate(ShipRuntime runtime, WeaponItemDefinition weapon) =>
        weapon.Supply is EnergySupplyDefinition supply ? supply.EnergyPerShot * runtime.ResolveWeaponValues(weapon).AttackSpeed : 0;
}
