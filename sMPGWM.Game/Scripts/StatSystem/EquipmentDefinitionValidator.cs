using System;
using System.Collections.Generic;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Scripts.StatSystem;

internal static class EquipmentDefinitionValidator
{
    internal static void Validate(IReadOnlyList<ShipDefinition> ships, IReadOnlyList<ItemDefinition> items)
    {
        // Production uses this layout; custom layouts still validate their resolved runtime stats.
        var slots = EquipmentSlotDefinition.Defaults;
        var equipment = new ItemEntity?[slots.Count];
        var masses = new double[slots.Count];
        var demands = new double[slots.Count];
        var modules = new List<HightechItemDefinition>();
        var armor = 0d;
        var storage = 0d;
        var production = 0d;
        var lightMass = 0d;
        var lightDemand = 0d;
        foreach (var item in items)
        {
            switch (item)
            {
                case HightechItemDefinition module: modules.Add(module); break;
                case HullItemDefinition hull: armor = Math.Max(armor, hull.Armor); break;
                case BatteryItemDefinition battery: storage = Math.Max(storage, battery.EnergyStorage); break;
                case ReactorItemDefinition reactor: production = Math.Max(production, reactor.EnergyProduction); break;
                case WeaponItemDefinition { CategoryId: "light_weapon" } light:
                    lightMass = Math.Max(lightMass, light.Mass);
                    lightDemand = Math.Max(lightDemand, light.EnergyConsumption);
                    break;
            }
            for (var index = 0; index < slots.Count; index++)
            {
                var slot = slots[index];
                if (!slot.Accepts(item.CategoryId) || slot.IsWeaponSlot && !WeaponSlotPolicy.Accepts(slot.Key, item.CategoryId, true)) continue;
                masses[index] = Math.Max(masses[index], item.Mass);
                demands[index] = Math.Max(demands[index], EquipmentStatCalculator.PassiveDemand(item) +
                    (item is ToolItemDefinition tool ? tool.EnergyPerSec : 0));
                equipment[index] = new ItemEntity(default, item, 1);
                foreach (var ship in ships)
                {
                    if (ship.Enemy != null) continue;
                    try { EquipmentStatCalculator.Calculate(ship.StatModifiers, ship.Mass, equipment, slots); }
                    catch (Exception error) when (error is ArgumentException or InvalidOperationException)
                    {
                        throw new ArgumentException($"ship_definitions.yml: ship '{ship.Id}', item '{item.Id}': invalid equipment stats. {error.Message}", error);
                    }
                }
                equipment[index] = null;
            }
        }

        foreach (var ship in ships)
        {
            if (ship.Enemy != null) continue;
            var mass = ship.Mass;
            var demand = ship.StatModifiers.TurretEnergyConsumption;
            var secondary = 0;
            var mining = 0;
            var repair = 0;
            for (var index = 0; index < slots.Count; index++)
            {
                switch (slots[index].Key)
                {
                    case "hightech_slot_1" or "hightech_slot_2" or "tool_fixture": continue;
                    case "weapon_2": secondary = index; continue;
                    case "tool_1": mining = index; continue;
                    case "tool_2": repair = index; continue;
                    case "engine": demand += demands[index] * 0.25; break;
                }
                mass += masses[index];
                demand += demands[index];
            }

            var toolMass = 0d;
            var toolDemand = 0d;
            foreach (var item in items)
            {
                if (item is not ToolFixtureItemDefinition fixture) continue;
                toolMass = Math.Max(toolMass, fixture.Mass + ToolTotal(fixture.ToolSlots, masses[mining], masses[repair]));
                toolDemand = Math.Max(toolDemand, ToolTotal(fixture.ToolSlots, demands[mining], demands[repair]));
            }
            mass += toolMass;
            demand += toolDemand;

            // Every pair dominates its subsets for nonnegative bonuses and costs.
            for (var i = 0; i < Math.Max(1, modules.Count); i++)
            for (var j = i + 1; j < Math.Max(2, modules.Count); j++)
            {
                var first = i < modules.Count ? modules[i] : null;
                var second = j < modules.Count ? modules[j] : null;
                var heavy = first?.HeavyWeaponUpgrade == true || second?.HeavyWeaponUpgrade == true;
                var totalMass = mass + (first?.Mass ?? 0) + (second?.Mass ?? 0) + (heavy ? masses[secondary] : lightMass);
                var totalDemand = demand + (first?.EnergyConsumption ?? 0) + (second?.EnergyConsumption ?? 0) +
                                  (heavy ? demands[secondary] : lightDemand);
                Require(double.IsFinite(totalDemand), ship, "combined energy demand with afterburner");
                Require(double.IsFinite(totalMass) && totalMass <= float.MaxValue / 2, ship, "combined equipment mass");
                var modifiers = ship.StatModifiers;
                Require(double.IsFinite((armor + modifiers.Armor + (first?.ArmorFlat ?? 0) + (second?.ArmorFlat ?? 0)) *
                    (1 + (first?.ArmorFraction ?? 0) + (second?.ArmorFraction ?? 0))), ship, "combined armor");
                Require(double.IsFinite((production + modifiers.EnergyProduction + (first?.EnergyProductionFlat ?? 0) + (second?.EnergyProductionFlat ?? 0)) *
                    (1 + (first?.EnergyProductionFraction ?? 0) + (second?.EnergyProductionFraction ?? 0))), ship, "combined energy production");
                Require(double.IsFinite((storage + modifiers.EnergyStorage + (first?.EnergyStorageFlat ?? 0) + (second?.EnergyStorageFlat ?? 0)) *
                    (1 + (first?.EnergyStorageFraction ?? 0) + (second?.EnergyStorageFraction ?? 0))), ship, "combined storage");
            }
        }
    }

    private static double ToolTotal(int capacity, double mining, double repair) => capacity switch
    {
        0 => 0,
        1 => Math.Max(mining, repair),
        _ => mining + repair
    };

    private static void Require(bool valid, ShipDefinition ship, string field)
    {
        if (!valid) throw new ArgumentException($"ship_definitions.yml: ship '{ship.Id}': {field} exceeds runtime numeric bounds.");
    }
}
