using System;
using System.Collections.Generic;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.ProjectileSystem;
using sMPGWM.Scripts.StatSystem;
using sMPGWM.Scripts.WeaponSystem;

namespace sMPGWM.Scripts.ItemSystem;

public static class EquipmentUpgradeRules
{
    public static DefinitionSet<IngredientQualityDefinition> Qualities(IngredientItemDefinition ingredient,
        GameplayCatalogues? data = null)
    {
        data ??= GameplayDefinitions.Current;
        return ingredient is ShardItemDefinition ? data.ShardQualities : data.StardustQualities;
    }

    public static int ModifierCount(IngredientQualityDefinition quality)
    {
        var count = 0;
        for (var i = 0; i < quality.ModifierSlots.Count; i++) count += quality.ModifierSlots[i].Slots;
        return count;
    }

    public static int ModifierTier(IngredientQualityDefinition quality, int index)
    {
        for (var i = 0; i < quality.ModifierSlots.Count; i++)
        {
            var group = quality.ModifierSlots[i];
            if ((uint)index < group.Slots) return group.Tier;
            index -= group.Slots;
        }
        throw new ArgumentOutOfRangeException(nameof(index));
    }

    public static bool IsCompatible(ItemDefinition equipment, EquipmentModifierDefinition modifier,
        GameplayCatalogues? data = null)
    {
        data ??= GameplayDefinitions.Current;
        if (!data.ItemCategories.TryGetById(equipment.CategoryId, out var category) ||
            category.EquipmentCategoryId is not { } id) return false;
        if (modifier.StatId == "armor_penetration" && equipment is WeaponItemDefinition weapon)
            return weapon.AllowArmorPenetrationModifiers;
        return IsNative(equipment, modifier.StatId) ||
               Contains(data.EquipmentCategories.GetById(id).AdditionalModifierIds, modifier.Id);
    }

    private static bool Contains(IReadOnlyList<string> ids, string id)
    {
        for (var i = 0; i < ids.Count; i++)
            if (ids[i] == id) return true;
        return false;
    }

    // The station can apply native stats only. Category bonuses still need ship-wide consumers.
    internal static bool IsNative(ItemDefinition equipment, string stat) => stat switch
    {
        "mass" => equipment.Tier.HasValue,
        "energy_consumption" => equipment is EngineItemDefinition or ShieldGeneratorItemDefinition or
            BatteryItemDefinition or RadarScannerItemDefinition or WeaponItemDefinition or ToolItemDefinition or HightechItemDefinition,
        "speed" or "afterburner_speed" or "rotation_speed" or "acceleration" or "afterburner_acceleration" =>
            equipment is EngineItemDefinition,
        "armor" => equipment is HullItemDefinition,
        "shield" or "shield_regeneration_per_second" or "shield_recovery_per_second" or "energy_per_shield_point" or
            "shield_down_time" => equipment is ShieldGeneratorItemDefinition,
        "energy_production" => equipment is ReactorItemDefinition,
        "energy_storage" => equipment is BatteryItemDefinition,
        "radar_range" => equipment is RadarScannerItemDefinition,
        "tool_slots" => equipment is ToolFixtureItemDefinition,
        "tool_energy_consumption" => equipment is ToolItemDefinition,
        "mining_impact" or "mining_efficiency" => equipment is MiningLaserItemDefinition,
        "repair_rate" => equipment is RepairingLaserItemDefinition,
        "attack_speed" or "weapon_damage" or "shield_damage" => equipment is WeaponItemDefinition,
        "armor_penetration" => equipment is WeaponItemDefinition { AllowArmorPenetrationModifiers: true },
        "projectile_speed" or "projectile_max_lifetime" => equipment is WeaponItemDefinition { Projectile: not null },
        "projectile_mobility" => equipment is WeaponItemDefinition { Projectile.Flight.Guidance: not null },
        "blast_radius" => equipment is WeaponItemDefinition { Projectile.BlastRadius: > 0 },
        "ammo_capacity" or "reload_duration" => equipment is WeaponItemDefinition { Supply: AmmunitionSupplyDefinition },
        "energy_per_shot" => equipment is WeaponItemDefinition { Supply: EnergySupplyDefinition },
        _ => false
    };

    public static bool TryApply(ItemDefinition baseDefinition, IReadOnlyList<AppliedIngredient> upgrades,
        out ItemDefinition effective, GameplayCatalogues? data = null) =>
        TryResolve(baseDefinition, upgrades, out effective, data, preview: false);

    public static bool TryPreview(ItemDefinition baseDefinition, IReadOnlyList<AppliedIngredient> upgrades,
        out ItemDefinition effective, GameplayCatalogues? data = null) =>
        TryResolve(baseDefinition, upgrades, out effective, data, preview: true);

    private static bool TryResolve(ItemDefinition baseDefinition, IReadOnlyList<AppliedIngredient> upgrades,
        out ItemDefinition effective, GameplayCatalogues? data, bool preview)
    {
        effective = baseDefinition;
        if (upgrades.Count == 0) return true;
        data ??= GameplayDefinitions.Current;
        if (baseDefinition.Tier is not { } tier || !data.EquipmentTiers.TryGetByTier(tier, out var slots) ||
            baseDefinition.CanStack || upgrades.Count > (long)slots.ShardSlots + slots.StardustSlots) return false;

        var totals = new Dictionary<string, (double Flat, double Increased)>(StringComparer.Ordinal);
        var shards = 0;
        var dust = 0;
        for (var i = 0; i < upgrades.Count; i++)
        {
            var upgrade = upgrades[i];
            var ingredient = upgrade.Ingredient;
            if (ingredient is ShardItemDefinition ? ++shards > slots.ShardSlots : ++dust > slots.StardustSlots)
                return false;
            if (!data.Items.TryGetById(ingredient.Id, out var known) || !ReferenceEquals(ingredient, known) ||
                !Qualities(ingredient, data).TryGetById(upgrade.Quality.Id, out var quality) ||
                !ReferenceEquals(quality, upgrade.Quality) || ModifierCount(quality) != upgrade.Modifiers.Count)
                return false;
            var index = 0;
            foreach (var group in quality.ModifierSlots)
            for (var slot = 0; slot < group.Slots; slot++)
            {
                var modifier = upgrade.Modifiers[index++];
                if (modifier == null)
                {
                    if (preview) continue;
                    return false;
                }
                if (!data.Modifiers.TryGetById(modifier.Id, out var choice) || !ReferenceEquals(choice, modifier) ||
                    !Contains(ingredient.OfferedModifierIds, modifier.Id) || !IsCompatible(baseDefinition, modifier, data))
                    return false;
                var value = modifier.TierValues[group.Tier - 1];
                totals.TryGetValue(modifier.StatId, out var amount);
                if (modifier.Operation == EquipmentModifierOperation.Flat) amount.Flat += value;
                else amount.Increased += value;
                totals[modifier.StatId] = amount;
            }
        }

        if (totals.Count == 0) return true;
        try
        {
            var result = ApplyLocalValues(baseDefinition, totals);
            if (totals.Count != 0) return false;
            effective = result;
            return true;
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or OverflowException)
        {
            return false;
        }
    }

    private static ItemDefinition ApplyLocalValues(ItemDefinition item,
        Dictionary<string, (double Flat, double Increased)> totals)
    {
        static double Adjust(double baseline, (double Flat, double Increased) amount, int precision = 2) =>
            Math.Round(StatValueCalculator.Calculate(baseline, amount.Flat, amount.Increased),
                precision, MidpointRounding.AwayFromZero);

        double Value(string stat, double baseline, int precision = 2) => totals.Remove(stat, out var amount)
            ? Adjust(baseline, amount, precision) : baseline;

        int Count(string stat, int baseline) => checked((int)Value(stat, baseline, 0));

        ProjectileDefinition? UpgradeProjectile(ProjectileDefinition? projectile)
        {
            if (projectile == null) return null;
            var flight = projectile.Flight;
            var speed = Value("projectile_speed", flight.Speed);
            var lifetime = Value("projectile_max_lifetime", flight.MaxLifetimeMs);
            var guidance = flight.Guidance;
            var radius = projectile.BlastRadius;
            if (guidance != null && totals.Remove("projectile_mobility", out var mobility))
            {
                var rate = (float)Adjust(guidance.TurnRateDegreesPerSecond, mobility);
                var angle = (float)Math.Min(180, Adjust(guidance.BreakAngleDegrees, mobility));
                if (!float.IsFinite(rate) || rate <= 0 || angle <= 0)
                    throw new InvalidOperationException("Invalid projectile guidance.");
                if (rate != guidance.TurnRateDegreesPerSecond || angle != guidance.BreakAngleDegrees)
                    guidance = new(rate, angle);
            }
            if (radius > 0)
            {
                radius = (float)Value("blast_radius", radius);
                if (radius <= 0 || radius > MathF.Sqrt(float.MaxValue))
                    throw new InvalidOperationException("Invalid projectile blast radius.");
            }
            if (speed != flight.Speed || lifetime != flight.MaxLifetimeMs || guidance != flight.Guidance)
                flight = flight with { Speed = speed, MaxLifetimeMs = lifetime, Guidance = guidance };
            return flight == projectile.Flight && radius == projectile.BlastRadius
                ? projectile : projectile with { Flight = flight, BlastRadius = radius };
        }

        var mass = Value("mass", item.Mass);
        if (mass > float.MaxValue / 2) throw new InvalidOperationException("Equipment mass exceeds the simulation range.");
        switch (item)
        {
            case WeaponItemDefinition weapon:
                totals.Remove("armor_penetration", out var penetration);
                totals.Remove("shield_damage", out var shieldDamage);
                WeaponSupplyDefinition supply = weapon.Supply switch
                {
                    AmmunitionSupplyDefinition ammo => new AmmunitionSupplyDefinition(
                        Count("ammo_capacity", ammo.AmmoCapacity), Value("reload_duration", ammo.ReloadDurationMs)),
                    EnergySupplyDefinition energy => new EnergySupplyDefinition(Value("energy_per_shot", energy.EnergyPerShot)),
                    _ => throw new InvalidOperationException("Unsupported weapon supply.")
                };
                var result = weapon with
                {
                    Mass = mass, Supply = supply,
                    Projectile = UpgradeProjectile(weapon.Projectile),
                    EnergyConsumption = Value("energy_consumption", weapon.EnergyConsumption),
                    Damage = Value("weapon_damage", weapon.Damage),
                    ShieldDamageMultiplier = weapon.ShieldDamageMultiplier + shieldDamage.Flat / 100,
                    ArmorPenetrationPercent = weapon.ArmorPenetrationPercent + penetration.Flat,
                    AttackSpeed = Math.Min(SimulationTiming.StepsPerSecond, Value("attack_speed", weapon.AttackSpeed))
                };
                WeaponDefinitionCompiler.Prepare(result);
                WeaponValueResolver.Resolve(result);
                return result;
            case EngineItemDefinition engine:
                return engine with
                {
                    Mass = mass, EnergyConsumption = Value("energy_consumption", engine.EnergyConsumption),
                    Speed = Value("speed", engine.Speed), AfterBurnerSpeed = Value("afterburner_speed", engine.AfterBurnerSpeed),
                    RotationSpeed = Value("rotation_speed", engine.RotationSpeed),
                    Acceleration = Value("acceleration", engine.Acceleration),
                    AfterBurnerAcceleration = Value("afterburner_acceleration", engine.AfterBurnerAcceleration)
                };
            case HullItemDefinition hull:
                return hull with { Mass = mass, Armor = Value("armor", hull.Armor) };
            case ShieldGeneratorItemDefinition shield:
                return shield with
                {
                    Mass = mass, EnergyConsumption = Value("energy_consumption", shield.EnergyConsumption),
                    ShieldCapacity = Value("shield", shield.ShieldCapacity),
                    ShieldRegenerationPerSecond = Value("shield_regeneration_per_second", shield.ShieldRegenerationPerSecond),
                    ShieldRecoveryPerSecond = Value("shield_recovery_per_second", shield.ShieldRecoveryPerSecond),
                    EnergyPerShieldPoint = Value("energy_per_shield_point", shield.EnergyPerShieldPoint),
                    DownTime = Value("shield_down_time", shield.DownTime)
                };
            case ReactorItemDefinition reactor:
                return reactor with { Mass = mass, EnergyProduction = Value("energy_production", reactor.EnergyProduction) };
            case BatteryItemDefinition battery:
                return battery with
                {
                    Mass = mass, EnergyConsumption = Value("energy_consumption", battery.EnergyConsumption),
                    EnergyStorage = Value("energy_storage", battery.EnergyStorage)
                };
            case RadarScannerItemDefinition radar:
                return radar with
                {
                    Mass = mass, EnergyConsumption = Value("energy_consumption", radar.EnergyConsumption),
                    Range = Value("radar_range", radar.Range)
                };
            case HightechItemDefinition module:
                return module with { Mass = mass, EnergyConsumption = Value("energy_consumption", module.EnergyConsumption) };
            case ToolFixtureItemDefinition fixture:
                return fixture with { Mass = mass, ToolSlots = Count("tool_slots", fixture.ToolSlots) };
            case MiningLaserItemDefinition mining:
                return mining with
                {
                    Mass = mass, EnergyConsumption = Value("energy_consumption", mining.EnergyConsumption),
                    EnergyPerSec = Value("tool_energy_consumption", mining.EnergyPerSec),
                    Impact = Value("mining_impact", mining.Impact),
                    EfficiencyPercent = Math.Min(100, Value("mining_efficiency", mining.EfficiencyPercent))
                };
            case RepairingLaserItemDefinition repair:
                return repair with
                {
                    Mass = mass, EnergyConsumption = Value("energy_consumption", repair.EnergyConsumption),
                    EnergyPerSec = Value("tool_energy_consumption", repair.EnergyPerSec),
                    Repaired = Value("repair_rate", repair.Repaired)
                };
            default:
                throw new InvalidOperationException("Unsupported equipment type.");
        }
    }
}
