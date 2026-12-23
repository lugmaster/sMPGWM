using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Scripts.StatSystem;

public static class EquipmentStatCalculator
{
    private static readonly ConditionalWeakTable<ItemDefinition, Values> Cache = new();

    private sealed class Values
    {
        internal readonly double Speed, AfterBurnerSpeed, RotationSpeed, Acceleration, AfterBurnerAcceleration, AfterBurnerEnergyConsumption;
        internal readonly double Mass, Armor, EnergyProduction, EnergyConsumption, EnergyStorage;
        internal readonly double ShieldCapacity, ShieldRegenerationPerSecond, ShieldRecoveryPerSecond, EnergyPerShieldPoint, DownTime;
        internal Values(ItemDefinition item)
        {
            Mass = item.Mass;
            switch (item)
            {
                case EngineItemDefinition engine:
                    Speed = engine.Speed;
                    AfterBurnerSpeed = engine.AfterBurnerSpeed;
                    RotationSpeed = engine.RotationSpeed;
                    Acceleration = engine.Acceleration;
                    AfterBurnerAcceleration = engine.AfterBurnerAcceleration;
                    EnergyConsumption = engine.EnergyConsumption;
                    AfterBurnerEnergyConsumption = engine.AfterBurnerEnergyConsumption;
                    break;
                case HullItemDefinition hull:
                    Armor = hull.Armor;
                    break;
                case ShieldGeneratorItemDefinition shield:
                    ShieldCapacity = shield.ShieldCapacity;
                    ShieldRegenerationPerSecond = shield.ShieldRegenerationPerSecond;
                    ShieldRecoveryPerSecond = shield.ShieldRecoveryPerSecond;
                    EnergyPerShieldPoint = shield.EnergyPerShieldPoint;
                    DownTime = shield.DownTime;
                    EnergyConsumption = shield.EnergyConsumption;
                    break;
                case ReactorItemDefinition reactor:
                    EnergyProduction = reactor.EnergyProduction;
                    break;
                case BatteryItemDefinition battery:
                    EnergyStorage = battery.EnergyStorage;
                    EnergyConsumption = battery.EnergyConsumption;
                    break;
                case WeaponItemDefinition weapon:
                    EnergyConsumption = weapon.EnergyConsumption;
                    break;
                case ToolItemDefinition tool:
                    EnergyConsumption = tool.EnergyConsumption;
                    break;
                case HightechItemDefinition module:
                    EnergyConsumption = module.EnergyConsumption;
                    break;
                case RadarScannerItemDefinition radar:
                    EnergyConsumption = radar.EnergyConsumption;
                    break;
            }
        }
    }

    private static Values GetValues(ItemDefinition definition) => Cache.GetValue(definition, static item => new Values(item));

    internal static void Precompile(ItemDefinition definition) => GetValues(definition);

    internal static double PassiveDemand(ItemDefinition definition) => GetValues(definition).EnergyConsumption;

    public static ResolvedShipStats Calculate(ShipStatModifiersDefinition modifiers, double intrinsicMass,
        EquipmentSnapshot equipment, IReadOnlyList<EquipmentSlotDefinition> slots)
        => Calculate(modifiers, intrinsicMass, equipment.Slots, slots);

    public static ResolvedShipStats Calculate(ShipStatModifiersDefinition modifiers, double intrinsicMass,
        IReadOnlyList<ItemEntity?> equipment, IReadOnlyList<EquipmentSlotDefinition> slots, bool weaponsEnabled = true)
    {
        if (!double.IsFinite(intrinsicMass) || intrinsicMass < 0) throw new ArgumentOutOfRangeException(nameof(intrinsicMass));
        if (equipment.Count != slots.Count) throw new ArgumentException("Equipment slot count mismatch.");
        Values? engine = null, hull = null, shield = null, reactor = null, battery = null;
        var armorFlat = modifiers.Armor;
        var productionFlat = modifiers.EnergyProduction;
        var storageFlat = modifiers.EnergyStorage;
        var armorFraction = 0d;
        var productionFraction = 0d;
        var storageFraction = 0d;
        var mass = intrinsicMass;
        var demand = weaponsEnabled ? modifiers.TurretEnergyConsumption : 0;
        var afterburnerDemand = 0d;
        for (var i = 0; i < slots.Count; i++)
        {
            if (equipment[i] is not { } item) continue;
            var value = GetValues(item.ItemDefinition);
            mass += value.Mass;
            foreach (var runtime in item.RuntimeSlots)
                if (runtime != null) mass += runtime.ItemDefinition.Mass;
            if (weaponsEnabled || item.ItemDefinition is not WeaponItemDefinition) demand += value.EnergyConsumption;
            switch (slots[i].ComponentCategory)
            {
                case "engine": engine = value; afterburnerDemand += value.AfterBurnerEnergyConsumption; break;
                case "hull": hull = value; break;
                case "shield_generator": shield = value; break;
                case "reactor": reactor = value; break;
                case "battery": battery = value; break;
                case "hightech_slot" when item.ItemDefinition is HightechItemDefinition module:
                    armorFlat += module.ArmorFlat;
                    armorFraction += module.ArmorFraction;
                    productionFlat += module.EnergyProductionFlat;
                    productionFraction += module.EnergyProductionFraction;
                    storageFlat += module.EnergyStorageFlat;
                    storageFraction += module.EnergyStorageFraction;
                    break;
            }
        }
        var result = new ResolvedShipStats(
            Movement(engine, engine?.Speed ?? 0, modifiers.Speed),
            Movement(engine, engine?.AfterBurnerSpeed ?? 0, modifiers.AfterBurnerSpeed),
            Movement(engine, engine?.RotationSpeed ?? 0, modifiers.RotationSpeed),
            Movement(engine, engine?.Acceleration ?? 0, modifiers.Acceleration),
            Movement(engine, engine?.AfterBurnerAcceleration ?? 0, modifiers.AfterBurnerAcceleration),
            mass, Resolve(hull, hull?.Armor ?? 0, armorFlat, armorFraction),
            shield?.ShieldCapacity ?? 0,
            Resolve(shield, shield?.ShieldRegenerationPerSecond ?? 0, modifiers.ShieldRegenerationPerSecond),
            Resolve(shield, shield?.ShieldRecoveryPerSecond ?? 0, modifiers.ShieldRecoveryPerSecond),
            Resolve(shield, shield?.DownTime ?? 0, modifiers.DownTime),
            Resolve(reactor, reactor?.EnergyProduction ?? 0, productionFlat, productionFraction), demand,
            Resolve(battery, battery?.EnergyStorage ?? 0, storageFlat, storageFraction))
        {
            EnergyPerShieldPoint = Resolve(shield, shield?.EnergyPerShieldPoint ?? 0, modifiers.EnergyPerShieldPoint),
            AfterBurnerEnergyConsumption = afterburnerDemand,
            ShieldFlatModifier = shield == null ? 0 : modifiers.ShieldCapacity
        };
        if (!InstalledShipConfiguration.FromEquipment(equipment).Allows(result)) throw new ArgumentException("Equipment resolves to invalid stats, shield regeneration, or overflowing movement values.");
        return result;
    }

    internal static EquipmentStatContribution[] CaptureContributions(IReadOnlyList<ItemEntity?> equipment,
        bool baseValues = false, ShipStatModifiersDefinition? modifiers = null, bool weaponsEnabled = true)
    {
        var armor = modifiers?.Armor ?? 0;
        var storage = modifiers?.EnergyStorage ?? 0;
        var production = modifiers?.EnergyProduction ?? 0;
        var configuration = InstalledShipConfiguration.FromEquipment(equipment);
        for (var i = 0; i < equipment.Count; i++)
        {
            if (equipment[i] is not { } item) continue;
            switch (baseValues ? item.BaseDefinition : item.ItemDefinition)
            {
                case HullItemDefinition hull: armor += hull.Armor; break;
                case BatteryItemDefinition battery: storage += battery.EnergyStorage; break;
                case ReactorItemDefinition reactor: production += reactor.EnergyProduction; break;
                case HightechItemDefinition module:
                    armor += module.ArmorFlat;
                    storage += module.EnergyStorageFlat;
                    production += module.EnergyProductionFlat;
                    break;
            }
        }
        var result = new List<EquipmentStatContribution>();
        for (var i = 0; i < equipment.Count; i++)
        {
            if (equipment[i] is not { } item) continue;
            var value = GetValues(baseValues ? item.BaseDefinition : item.ItemDefinition);
            void Add(ShipStat stat, double amount) => result.Add(new(item.Id.Value, item.ItemDefinition.Id, stat, amount));
            Add(ShipStat.Mass, value.Mass);
            foreach (var runtime in item.RuntimeSlots)
                if (runtime != null) result.Add(new(runtime.Id.Value, runtime.DefinitionId, ShipStat.Mass, runtime.ItemDefinition.Mass));
            if (weaponsEnabled || item.ItemDefinition is not WeaponItemDefinition)
                Add(ShipStat.EnergyConsumption, value.EnergyConsumption);
            switch (item.ItemDefinition)
            {
                case EngineItemDefinition:
                    Add(ShipStat.Speed, value.Speed);
                    Add(ShipStat.AfterBurnerSpeed, value.AfterBurnerSpeed);
                    Add(ShipStat.RotationSpeed, value.RotationSpeed);
                    Add(ShipStat.Acceleration, value.Acceleration);
                    Add(ShipStat.AfterBurnerAcceleration, value.AfterBurnerAcceleration);
                    Add(ShipStat.AfterBurnerEnergyConsumption, value.AfterBurnerEnergyConsumption);
                    break;
                case HightechItemDefinition module:
                    if (configuration.HasHull && (module.ArmorFlat != 0 || module.ArmorFraction != 0))
                        Add(ShipStat.Armor, module.ArmorFlat + armor * module.ArmorFraction);
                    if (configuration.HasBattery && (module.EnergyStorageFlat != 0 || module.EnergyStorageFraction != 0))
                        Add(ShipStat.EnergyStorage, module.EnergyStorageFlat + storage * module.EnergyStorageFraction);
                    if (configuration.HasReactor && (module.EnergyProductionFlat != 0 || module.EnergyProductionFraction != 0))
                        Add(ShipStat.EnergyProduction, module.EnergyProductionFlat + production * module.EnergyProductionFraction);
                    break;
                case HullItemDefinition: Add(ShipStat.Armor, value.Armor); break;
                case ShieldGeneratorItemDefinition:
                    Add(ShipStat.ShieldCapacity, value.ShieldCapacity);
                    Add(ShipStat.ShieldRegenerationPerSecond, value.ShieldRegenerationPerSecond);
                    Add(ShipStat.ShieldRecoveryPerSecond, value.ShieldRecoveryPerSecond);
                    Add(ShipStat.EnergyPerShieldPoint, value.EnergyPerShieldPoint);
                    Add(ShipStat.DownTime, value.DownTime);
                    break;
                case ReactorItemDefinition: Add(ShipStat.EnergyProduction, value.EnergyProduction); break;
                case BatteryItemDefinition: Add(ShipStat.EnergyStorage, value.EnergyStorage); break;
            }
        }
        return result.ToArray();
    }

    private static double Resolve(Values? component, double baseline, double flat, double fraction = 0) =>
        component == null ? 0 : StatValueCalculator.Calculate(baseline, flat, fraction);

    private static float Movement(Values? component, double baseline, double flat)
    {
        var value = Resolve(component, baseline, flat);
        if (value > float.MaxValue) throw new ArgumentException("Movement stat exceeds finite float range.");
        return (float)value;
    }
}
