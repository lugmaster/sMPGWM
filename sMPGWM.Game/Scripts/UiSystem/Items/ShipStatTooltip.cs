using System;
using System.Collections.Generic;
using System.Text;
using Godot;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.StatSystem;
using sMPGWM.Scripts.UtilitySystem.UiComponents;
using static sMPGWM.Scripts.UiSystem.Items.ItemDisplayFormatter;

namespace sMPGWM.Scripts.UiSystem.Items;

internal static class ShipStatTooltip
{
    internal static string Format(ShipStatRow row, GameplayCatalogues data, ShipDefinition ship, ShipRuntime runtime,
        EquipmentSnapshot equipment, EquipmentStatContribution[] contributions, double firingDemand, List<TooltipHighlight>? highlights)
    {
        if (!row.Available) return row.Label + "\nRequired equipment missing";
        if (row.Id is "mass_class" or "next_mass_class" or "mass_to_next_class")
            return MassClassDetails(data, (float)runtime.ResolvedShipStats.Mass);
        var text = new StringBuilder(row.Label);
        if (row.Stat == ShipStat.EnergyConsumption)
        {
            AppendConsumption(text, row.Value, runtime, equipment, firingDemand, highlights);
            AppendUpgrades(text, row, equipment, highlights, runtime.WeaponSystemsEnabled);
            AppendEffects(text, runtime, data, ShipStat.EnergyConsumption, row, highlights);
            return text.ToString();
        }
        if (row.Id == "radar_range" && row.Item == null)
            text.Append("\nNo radar equipped.");
        else if (row.Id is "dps" or "firing")
            AppendWeaponRates(text, row, runtime, equipment);
        else
        {
            if (data.Stats.TryGetById(row.Id, out var definition))
                text.Append('\n').Append(definition.Description);
            if (row.Item != null)
            {
                text.Append("\n\nBase   ").Append(FormatStat(row.BaseValue)).Append(row.Unit)
                    .Append("\n  ").Append(row.Item.BaseDefinition.DisplayName);
            }
            else
                AppendShipBase(text, row, ship, data, contributions);
            AppendUpgrades(text, row, equipment, highlights);
            if (row.Stat is { } stat) AppendEffects(text, runtime, data, stat, row, highlights);
            if (row.Stat is ShipStat.Speed or ShipStat.Acceleration)
            {
                var boost = row.Stat == ShipStat.Speed
                    ? row with { Stat = ShipStat.AfterBurnerSpeed, Id = "afterburner_speed" }
                    : row with { Stat = ShipStat.AfterBurnerAcceleration, Id = "afterburner_acceleration" };
                text.Append("\n\nAfterburner (in brackets)");
                AppendShipBase(text, boost, ship, data, contributions);
                AppendUpgrades(text, boost, equipment, highlights);
                AppendEffects(text, runtime, data, boost.Stat!.Value, boost, highlights);
            }
            if (row.Stat == ShipStat.Mass)
                text.Append("\n\n").Append(MassClassDetails(data, (float)runtime.ResolvedShipStats.Mass));
            if (row.Stat == ShipStat.ShieldRegenerationPerSecond)
            {
                if (runtime.AuthoritativeTick >= runtime.ShieldDowntimeDeadline && runtime.ShieldWaitingForSurplus)
                    text.Append("\n\nWaiting for an energy surplus. Normal regeneration will resume.");
                else if (runtime.ShieldRegenerationPerSecond == 0) text.Append("\n\nRegeneration paused");
                else if (runtime.ShieldRecoveryRestored.HasValue)
                    text.Append("\n\nRecovery after downtime restores shields at no extra energy cost.");
            }
            if (row.Stat == ShipStat.EnergyPerShieldPoint)
                text.Append("\n\nApplies only to normal regeneration. Recovery after downtime is free.");
            if (row.Stat is ShipStat.Acceleration or ShipStat.RotationSpeed)
            {
                var massClass = data.MassClasses.Resolve((float)runtime.ResolvedShipStats.Mass);
                var factor = row.Stat == ShipStat.Acceleration ? massClass.AccelerationFactor : massClass.RotationFactor;
                text.Append("\n\n").Append(massClass.DisplayName).Append(" mass class   ×").Append(FormatStat(factor));
            }
            if (row.Stat == ShipStat.Armor)
            {
                var armor = runtime.ResolvedShipStats.Armor;
                var current = HealthSystem.HealthSystem.ArmorReductionPercent(armor);
                var next = HealthSystem.HealthSystem.ArmorReductionPercent(armor + 10);
                text.Append("\n\nDamage reduction   ").Append(FormatStat(current)).Append('%')
                    .Append("\nWith 10 more armor   ").Append(FormatStat(next)).Append("% (")
                    .Append(FormatStat(next - current, true)).Append(" percentage points)");
            }
            if (row.Id is "reload_duration" or "pulse") text.Append("\n\nRounded up to simulation ticks");
            if (row.Id == "attack_speed") text.Append("\n\nLimit   ").Append(SimulationTiming.StepsPerSecond).Append("/s");
        }
        if (equipment.WeaponGroupConfiguration.SharedGroups != 0 && row.Item?.ItemDefinition is WeaponItemDefinition paired &&
            row.Id is "weapon_damage" or "attack_speed" or "dps" or "firing")
        {
            text.Append("\n\nMatching ").Append(paired.Archetype).Append(" pair   +").Append(FormatStat(paired.SetBonusPercent))
                .Append("% damage\nBoth fire at the slower rate and wait for each other to reload.");
        }
        return text.Append("\n\nTotal   ").Append(row.Value).ToString();
    }

    internal static string MassClassDetails(GameplayCatalogues data, float mass)
    {
        var current = data.MassClasses.Resolve(mass, out var next);
        var threshold = next == null ? "Highest mass class" :
            $"{next.DisplayName} starts at {FormatStat(next.MinMass)} ({FormatStat(next.MinMass - mass)} more)";
        return $"Mass class   {current.DisplayName} from {FormatStat(current.MinMass)}\n{threshold}\n\n" +
               $"Turning   ×{FormatStat(current.RotationFactor)}\n" +
               $"Acceleration (normal and boost)   ×{FormatStat(current.AccelerationFactor)}\n" +
               $"Braking   ×{FormatStat(current.BrakingFactor)}\nTop speeds are unchanged.";
    }

    private static void AppendShipBase(StringBuilder text, ShipStatRow row, ShipDefinition ship, GameplayCatalogues data,
        EquipmentStatContribution[] contributions)
    {
        var intrinsic = InitialValue(ship, row.Stat!.Value);
        var total = intrinsic;
        foreach (var source in contributions)
            if (source.Stat == row.Stat) total += source.Value;
        text.Append("\n\nBase   ").Append(FormatStat(total)).Append(row.Unit);
        if (intrinsic != 0) text.Append("\n  ").Append(ship.DisplayName).Append("   ").Append(FormatStat(intrinsic)).Append(row.Unit);
        foreach (var source in contributions)
        {
            if (source.Stat != row.Stat || source.Value == 0) continue;
            var item = data.Items.GetById(source.DefinitionId);
            text.Append("\n  ").Append(item.DisplayName).Append("   ").Append(FormatStat(source.Value)).Append(row.Unit);
        }
    }

    private static double InitialValue(ShipDefinition ship, ShipStat stat)
    {
        var values = ship.StatModifiers;
        return stat switch
        {
            ShipStat.HealthCapacity => ship.Health,
            ShipStat.Mass => ship.Mass,
            ShipStat.Speed => values.Speed,
            ShipStat.AfterBurnerSpeed => values.AfterBurnerSpeed,
            ShipStat.Acceleration => values.Acceleration,
            ShipStat.AfterBurnerAcceleration => values.AfterBurnerAcceleration,
            ShipStat.RotationSpeed => values.RotationSpeed,
            ShipStat.Armor => values.Armor,
            ShipStat.ShieldCapacity => values.ShieldCapacity,
            ShipStat.ShieldRegenerationPerSecond => values.ShieldRegenerationPerSecond,
            ShipStat.ShieldRecoveryPerSecond => values.ShieldRecoveryPerSecond,
            ShipStat.EnergyPerShieldPoint => values.EnergyPerShieldPoint,
            ShipStat.DownTime => values.DownTime,
            ShipStat.EnergyProduction => values.EnergyProduction,
            ShipStat.EnergyStorage => values.EnergyStorage,
            _ => 0
        };
    }

    private static Color ChangeColor(string id, double value)
    {
        var lowerIsBetter = id is "mass" or "energy_consumption" or "energy_per_shot" or "tool_energy_consumption"
            or "energy_per_shield_point" or "shield_down_time" or "reload_duration";
        return (value < 0) == lowerIsBetter ? new Color(0.52f, 0.94f, 0.66f) : new Color(1f, 0.58f, 0.52f);
    }

    private static void AppendUpgrades(StringBuilder text, ShipStatRow row, EquipmentSnapshot equipment,
        List<TooltipHighlight>? highlights, bool weaponsEnabled = true)
    {
        var heading = false;
        foreach (var item in equipment.Slots)
        {
            if (item == null || row.Item != null && item.Id != row.Item.Id) continue;
            if (!weaponsEnabled && item.ItemDefinition is WeaponItemDefinition) continue;
            foreach (var upgrade in item.Upgrades)
            {
                for (var i = 0; i < upgrade.Modifiers.Count; i++)
                {
                    var modifier = upgrade.Modifiers[i];
                    if (modifier.StatId != row.Id) continue;
                    if (!heading) text.Append("\n\nModifiers");
                    heading = true;
                    var tier = EquipmentUpgradeRules.ModifierTier(upgrade.Quality, i);
                    var amount = modifier.TierValues[tier - 1];
                    var percent = modifier.Operation == EquipmentModifierOperation.Increased;
                    text.Append("\n  ").Append(item.BaseDefinition.DisplayName).Append(" · ").Append(upgrade.Ingredient.DisplayName)
                        .Append(" · T").Append(tier).Append("\n    ").Append(modifier.DisplayName).Append("   ");
                    var start = text.Length;
                    text.Append(FormatStat(percent ? amount * 100 : amount, true)).Append(percent ? "%" : row.Unit);
                    highlights?.Add(new(start, text.Length, ChangeColor(row.Id, amount)));
                }
            }
        }
    }

    private static void AppendEffects(StringBuilder text, ShipRuntime runtime, GameplayCatalogues data, ShipStat stat,
        ShipStatRow row, List<TooltipHighlight>? highlights)
    {
        var heading = false;
        foreach (var entry in runtime.ExplainStat(stat).Modifiers)
        {
            if (entry.Value == 0) continue;
            if (!heading) text.Append("\n\nBuffs / Debuffs");
            heading = true;
            text.Append("\n  ");
            var named = false;
            if (entry.Source.Kind == StatContributionKind.Effect)
            {
                foreach (var behaviour in runtime.ActiveBehaviours)
                {
                    if (behaviour.RuntimeId != entry.Source.Identity) continue;
                    text.Append(data.Behaviours.TryGetById(behaviour.DefinitionId, out var definition)
                        ? definition.DisplayName : behaviour.DefinitionId);
                    if (!behaviour.IsSourceBound)
                    {
                        var ticks = Math.Max(0, behaviour.Deadline - runtime.AuthoritativeTick);
                        text.Append(" (").Append(Math.Ceiling(ticks / (double)SimulationTiming.StepsPerSecond)).Append(" s)");
                    }
                    named = true;
                    break;
                }
            }
            if (!named) text.Append(entry.Source.Kind).Append(' ').Append(entry.Source.Identity);
            text.Append("   ");
            var start = text.Length;
            if (entry.Operation == StatModifierOperation.More) text.Append('×').Append(FormatStat(1 + entry.Value));
            else if (entry.Operation == StatModifierOperation.Increased) text.Append(FormatStat(entry.Value * 100, true)).Append('%');
            else if (stat == ShipStat.MiningEfficiency) text.Append(FormatStat(entry.Value * 100, true)).Append(" pp");
            else text.Append(FormatStat(entry.Value, true)).Append(row.Unit);
            if (!entry.Active) text.Append(" (inactive)");
            highlights?.Add(new(start, text.Length, entry.Active ? ChangeColor(row.Id, entry.Value) : Colors.Gray));
        }
    }

    private static void AppendConsumption(StringBuilder text, string current, ShipRuntime runtime, EquipmentSnapshot equipment,
        double firingDemand, List<TooltipHighlight>? highlights)
    {
        var stats = runtime.ResolvedShipStats;
        var idle = stats.EnergyConsumption;
        var boost = stats.GetEnergyConsumption(true);
        var shieldDraw = runtime.ShieldRechargeEnergyPerSecond;
        var accent = new Color(0.67f, 0.88f, 1);
        text.Append("   ").Append(current);
        if (runtime.StationDocked) text.Append(" (docked)");
        else if (!runtime.AfterburnerActive && runtime.ToolEnergyConsumption == 0 && !runtime.IsCloaked &&
            !runtime.IsBlocking && firingDemand == 0 && shieldDraw == 0) text.Append(" (idle)");
        highlights?.Add(new(0, text.Length, accent));
        if (shieldDraw > 0) text.Append("\n  Shield regeneration   ").Append(FormatStat(shieldDraw, true)).Append("/s");
        if (!runtime.StationDocked)
        {
            if (runtime.AfterburnerActive) text.Append("\n  Afterburner   ").Append(FormatStat(stats.AfterBurnerEnergyConsumption, true)).Append("/s");
            if (runtime.IsCloaked) text.Append("\n  Cloak   ").Append(FormatStat(runtime.Hightech.CloakEnergyConsumption, true)).Append("/s");
            if (runtime.Hightech.Block is { } block)
            {
                var diverted = Math.Max(0, stats.EnergyProduction - stats.GetEnergyConsumption(runtime.AfterburnerActive) - runtime.ToolEnergyConsumption);
                if (diverted > 0) text.Append("\n  Paused battery charging   ").Append(FormatStat(diverted, true)).Append("/s");
                text.Append("\n  Shield Block   ").Append(FormatStat(block.EnergyPerSec, true)).Append("/s");
            }
            if (runtime.ToolEnergyConsumption > 0) text.Append("\n  Active tools   ").Append(FormatStat(runtime.ToolEnergyConsumption, true)).Append("/s");
            if (firingDemand > 0) text.Append("\n  Firing (estimated)   ").Append(FormatStat(firingDemand, true)).Append("/s");
        }

        var primary = 0d;
        var secondary = 0d;
        var both = 0d;
        var baseline = 0d;
        var items = new StringBuilder();
        for (var i = 0; i < equipment.Slots.Count; i++)
        {
            if (equipment.Slots[i] is not { } item) continue;
            if (!runtime.WeaponSystemsEnabled && item.ItemDefinition is WeaponItemDefinition)
            {
                items.Append("\n  ").Append(ShipStatOverview.MountLabel(i, equipment)).Append("   0/s (off)");
                continue;
            }
            var original = EquipmentStatCalculator.PassiveDemand(item.BaseDefinition);
            var demand = EquipmentStatCalculator.PassiveDemand(item.ItemDefinition);
            baseline += original;
            items.Append("\n  ");
            if (EquipmentSlotDefinition.Defaults[i].IsWeaponSlot || EquipmentSlotDefinition.Defaults[i].IsToolSlot)
                items.Append(ShipStatOverview.MountLabel(i, equipment)).Append(" · ");
            items.Append(item.ItemDefinition.DisplayName).Append("   ");
            if (original != demand) items.Append(FormatStat(original)).Append(" → ");
            items.Append(FormatStat(demand)).Append("/s");
            if (item.ItemDefinition is EngineItemDefinition engine)
                items.Append(" (").Append(FormatStat(engine.AfterBurnerEnergyConsumption, true)).Append("/s boosting)");
            else if (item.ItemDefinition is ToolItemDefinition tool)
                items.Append(" (").Append(FormatStat(tool.EnergyPerSec, true)).Append("/s active)");
            else if (item.ItemDefinition is WeaponItemDefinition { Supply: EnergySupplyDefinition supply } &&
                     equipment.WeaponGroupConfiguration.TryGetBinding(i, item.Id, out var group) && (group.Primary || group.Secondary))
            {
                ref readonly var values = ref runtime.GetEquippedWeapon(equipment, item);
                var rate = supply.EnergyPerShot * values.Grouped.AttackSpeed;
                var shared = equipment.WeaponGroupConfiguration.SharedGroups;
                var soloRate = shared != 0 && group.Mask != shared ? supply.EnergyPerShot * values.Solo.AttackSpeed : rate;
                if (group.Primary) primary += (shared & 1) != 0 ? rate : soloRate;
                if (group.Secondary) secondary += (shared & 2) != 0 ? rate : soloRate;
                both += rate;
                var groupName = group.Primary && group.Secondary ? "either group" : group.Primary ? "primary" : "secondary";
                if (rate == soloRate)
                    items.Append(" (").Append(FormatStat(rate, true)).Append("/s ").Append(groupName).Append(')');
                else
                    items.Append(" (").Append(FormatStat(rate, true)).Append("/s paired, ").Append(FormatStat(soloRate, true)).Append("/s solo)");
            }
        }

        text.Append("\n\nIdle   ").Append(FormatStat(idle)).Append("/s");
        if (runtime.InstalledShipConfiguration.HasEngine)
            text.Append("    Afterburner   ").Append(FormatStat(boost)).Append("/s");
        if (runtime.WeaponSystemsEnabled && equipment.UsedWeaponSlots > 0)
        {
            text.Append("\n\n");
            var start = text.Length;
            text.Append("Firing from idle (estimated)");
            highlights?.Add(new(start, text.Length, accent));
            text.Append("\n  Primary   ").Append(FormatStat(idle + primary)).Append("/s")
                .Append("   Secondary   ").Append(FormatStat(idle + secondary)).Append("/s")
                .Append("\n  Both groups   ").Append(FormatStat(idle + both)).Append("/s");
        }

        text.Append("\n\n");
        var passiveStart = text.Length;
        text.Append("Passive draw   ").Append(FormatStat(idle)).Append("/s");
        if (baseline != idle) text.Append("   (base ").Append(FormatStat(baseline)).Append("/s)");
        highlights?.Add(new(passiveStart, text.Length, accent));
        text.Append(items);
    }

    private static void AppendWeaponRates(StringBuilder text, ShipStatRow row, ShipRuntime runtime, EquipmentSnapshot equipment)
    {
        var weapon = (WeaponItemDefinition)row.Item!.ItemDefinition;
        var values = runtime.ResolveEquippedWeaponValues(equipment, row.Item);
        if (row.Id == "firing")
            text.Append("\n\nEnergy per shot   ").Append(FormatStat(((EnergySupplyDefinition)weapon.Supply).EnergyPerShot));
        else
            text.Append("\n\nDamage per shot   ").Append(FormatStat(values.Damage));
        text.Append("\nAttack speed   ").Append(FormatStat(values.AttackSpeed)).Append("/s");
        if (values.MagazineCapacity > 0)
            text.Append("\nMagazine   ").Append(values.MagazineCapacity)
                .Append("\nReload   ").Append(FormatStat(values.ReloadDurationTicks * 1000d / SimulationTiming.StepsPerSecond))
                .Append(" ms\nIncludes overlap with the last shot's cooldown.");
    }
}
