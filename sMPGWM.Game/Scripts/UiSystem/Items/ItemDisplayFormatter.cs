using System;
using System.Globalization;
using sMPGWM.Scripts.AbilitySystem;
using System.Text;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.UtilitySystem.UiComponents;

namespace sMPGWM.Scripts.UiSystem.Items;

internal static class ItemDisplayFormatter
{
    internal static IconDisplayData Create(ItemEntity? entity)
    {
        if (entity == null) return new IconDisplayData();
        return Create(entity.ItemDefinition, entity.Count, entity);
    }

    internal static IconDisplayData Create(string definitionId, long? quantity)
    {
        return Create(GameplayDefinitions.Current.Items.GetById(definitionId), quantity);
    }

    internal static string FormatStat(double value, bool signed = false) =>
        value.ToString(signed ? "+0.##;-0.##;0" : "0.##", CultureInfo.InvariantCulture);

    internal static string AbilityCost(AbilityDefinition ability, in AbilitySourceEntry entry, bool active = false,
        bool compact = false)
    {
        if (ability.Activation != ActivationKind.Hold || GameplayDefinitions.Current.Effects.GetById(ability.EffectId) is not ShieldBlockEffect block)
            return $"{(active ? 0 : entry.EnergyCost):0.##} energy    {entry.CooldownMs / 1000:0.##} s";

        var cost = $"Hold to reduce damage by {FormatStat(block.Reduction * 100)}%    {FormatStat(block.EnergyPerSec)} energy/s";
        return compact ? cost : $"{cost}\n{BlockHandling(block)}";
    }

    private static string BlockHandling(ShieldBlockEffect block) =>
        $"Acceleration and braking    {FormatStat(block.AccelerationFactor * 100)}% of normal\n" +
        $"Turn speed    {FormatStat(block.RotationFactor * 100)}% of normal\n" +
        "Cannot fire or use other abilities while blocking.";

    internal static string FormatMassChange(double current, double proposed)
    {
        var classes = GameplayDefinitions.Current.MassClasses;
        return $"Mass {FormatStat(current)} ({classes.Resolve((float)current).DisplayName}) → " +
               $"{FormatStat(proposed)} ({classes.Resolve((float)proposed).DisplayName})";
    }

    internal static string FormatArmor(double armor) =>
        $"{FormatStat(armor)} ({FormatStat(HealthSystem.HealthSystem.ArmorReductionPercent(armor))}%)";

    internal static string ModifierDescription(EquipmentModifierDefinition modifier, int tier)
    {
        var amount = Math.Abs(modifier.TierValues[tier - 1]);
        if (modifier.Operation == EquipmentModifierOperation.Increased) amount *= 100;
        return modifier.Description.Replace("<TierValue>", FormatStat(amount));
    }

    internal static string InstalledIngredient(AppliedIngredient upgrade)
    {
        var text = new StringBuilder(upgrade.Quality.DisplayName).Append(' ').Append(upgrade.Ingredient.DisplayName);
        for (var i = 0; i < upgrade.Modifiers.Count; i++)
        {
            var tier = EquipmentUpgradeRules.ModifierTier(upgrade.Quality, i);
            text.Append("\nT").Append(tier).Append("  ").Append(ModifierDescription(upgrade.Modifiers[i], tier));
        }
        return text.ToString();
    }

    private static IconDisplayData Create(ItemDefinition data, long? quantity, ItemEntity? entity = null)
    {
        var tooltip = new StringBuilder(data.DisplayName).Append('\n').Append(data.CategoryName);
        if (data.Tier is { } tier) tooltip.Append("  ·  Tier ").Append(tier);
        if (entity?.Quality is { } quality)
        {
            tooltip.Append('\n').Append(quality.DisplayName);
            foreach (var group in quality.ModifierSlots)
                tooltip.Append("\nTier ").Append(group.Tier).Append(" modifier slots: ").Append(group.Slots);
        }
        tooltip.Append('\n').Append(data.Description);
        if (data is ConsumableItemDefinition consumable)
            AppendTargets(tooltip, consumable.Targets, consumable.AffectedTargets);
        AppendNumber(tooltip, nameof(data.Mass), data.Mass);
        if (data.RuntimeSlots != null) AppendNumber(tooltip, "Runtime slots", data.RuntimeSlots.Count);
        for (var index = 0; index < (entity?.AbilityCount ?? data.Abilities.Length); index++)
        {
            var entry = entity?.GetAbility(index) ?? data.Abilities[index];
            if (data is ConsumableItemDefinition)
            {
                AppendNumber(tooltip, "Activation energy", entry.EnergyCost);
                AppendNumber(tooltip, "Cooldown", entry.CooldownMs / 1000, " s");
                continue;
            }
            var ability = GameplayDefinitions.Current.AbilityDefinitions.GetById(entry.AbilityId);
            if (data is not PsionicRuntimeItemDefinition) tooltip.Append('\n').Append(ability.DisplayName);
            AppendTargets(tooltip, ability.Targets, ability.AffectedTargets);
            if (data is PsionicRuntimeItemDefinition || entry.Costs.Count != 0)
                AppendNumber(tooltip, "Activation energy", entry.EnergyCost);
            if (ability.Activation != ActivationKind.Hold)
                AppendNumber(tooltip, "Cooldown", entry.CooldownMs / 1000, " s");
            switch (GameplayDefinitions.Current.Effects.GetById(ability.EffectId))
            {
                case CloakEffect cloak:
                    AppendNumber(tooltip, "Additional cloak energy", cloak.EnergyPerSec, " /s");
                    break;
                case ShieldBlockEffect block:
                    AppendNumber(tooltip, "Damage reduction", block.Reduction * 100, "%");
                    AppendNumber(tooltip, "Battery drain while held", block.EnergyPerSec, " /s");
                    tooltip.Append('\n').Append(BlockHandling(block));
                    break;
                case TeleportEffect jump:
                    AppendNumber(tooltip, "Range", jump.Range);
                    break;
            }
        }
        switch (data)
        {
            case EngineItemDefinition engine:
                AppendNumber(tooltip, nameof(engine.Speed), engine.Speed);
                AppendNumber(tooltip, nameof(engine.AfterBurnerSpeed), engine.AfterBurnerSpeed);
                AppendNumber(tooltip, nameof(engine.RotationSpeed), engine.RotationSpeed);
                AppendNumber(tooltip, nameof(engine.Acceleration), engine.Acceleration);
                AppendNumber(tooltip, nameof(engine.AfterBurnerAcceleration), engine.AfterBurnerAcceleration);
                AppendNumber(tooltip, "Passive energy", engine.EnergyConsumption, " /s");
                AppendNumber(tooltip, "Extra afterburner energy", engine.AfterBurnerEnergyConsumption, " /s");
                break;
            case HullItemDefinition hull:
                AppendNumber(tooltip, nameof(hull.Armor), hull.Armor);
                break;
            case ShieldGeneratorItemDefinition shield:
                AppendNumber(tooltip, nameof(shield.ShieldCapacity), shield.ShieldCapacity);
                AppendNumber(tooltip, "Shield regeneration", shield.ShieldRegenerationPerSecond, " /s");
                AppendNumber(tooltip, "Shield recovery", shield.ShieldRecoveryPerSecond, " /s");
                AppendNumber(tooltip, "Energy per shield point", shield.EnergyPerShieldPoint);
                AppendNumber(tooltip, nameof(shield.DownTime), shield.DownTime, " ms");
                AppendNumber(tooltip, nameof(shield.EnergyConsumption), shield.EnergyConsumption, " /s");
                break;
            case ReactorItemDefinition reactor:
                AppendNumber(tooltip, nameof(reactor.EnergyProduction), reactor.EnergyProduction, " /s");
                break;
            case BatteryItemDefinition battery:
                AppendNumber(tooltip, nameof(battery.EnergyStorage), battery.EnergyStorage);
                AppendNumber(tooltip, nameof(battery.EnergyConsumption), battery.EnergyConsumption, " /s");
                break;
            case RadarScannerItemDefinition radar:
                AppendNumber(tooltip, nameof(radar.Range), radar.Range);
                AppendNumber(tooltip, nameof(radar.EnergyConsumption), radar.EnergyConsumption, " /s");
                break;
            case HightechItemDefinition module:
                AppendNumber(tooltip, "Equipped energy", module.EnergyConsumption, " /s");
                if (module.ArmorFlat != 0) AppendNumber(tooltip, "Armor bonus", module.ArmorFlat);
                if (module.ArmorFraction != 0) AppendNumber(tooltip, "Increased armor", module.ArmorFraction * 100, "%");
                if (module.EnergyStorageFlat != 0) AppendNumber(tooltip, "Storage bonus", module.EnergyStorageFlat);
                if (module.EnergyStorageFraction != 0) AppendNumber(tooltip, "Increased storage", module.EnergyStorageFraction * 100, "%");
                if (module.EnergyProductionFlat != 0) AppendNumber(tooltip, "Production bonus", module.EnergyProductionFlat, " /s");
                if (module.EnergyProductionFraction != 0) AppendNumber(tooltip, "Increased production", module.EnergyProductionFraction * 100, "%");
                break;
            case ToolFixtureItemDefinition toolFixture:
                AppendNumber(tooltip, nameof(toolFixture.ToolSlots), toolFixture.ToolSlots);
                break;
            case ToolItemDefinition tool:
                AppendTargets(tooltip, tool.Targets);
                AppendNumber(tooltip, nameof(tool.Range), tool.Range);
                AppendNumber(tooltip, nameof(tool.PulseInterval), tool.PulseInterval, " s");
                AppendNumber(tooltip, "Equipped energy", tool.EnergyConsumption, " /s");
                AppendNumber(tooltip, "Additional firing energy", tool.EnergyPerSec, " /s");
                if (tool is RepairingLaserItemDefinition repairing)
                    AppendNumber(tooltip, "Repair", repairing.Repaired, " health/s");
                if (tool is MiningLaserItemDefinition mining)
                {
                    AppendNumber(tooltip, nameof(mining.Impact), mining.Impact);
                    AppendNumber(tooltip, "Efficiency", mining.EfficiencyPercent, "%");
                }
                break;
            case WeaponItemDefinition weapon:
                AppendTargets(tooltip, weapon.Targets, weapon.Projectile is { BlastRadius: > 0 } ? weapon.AffectedTargets : null);
                AppendText(tooltip, nameof(weapon.Archetype), weapon.Archetype);
                if (weapon.CategoryId is "light_weapon" or "medium_weapon")
                    AppendNumber(tooltip, "Matching set damage bonus", weapon.SetBonusPercent, "%");
                AppendText(tooltip, nameof(weapon.DeliveryType), weapon.DeliveryType.ToString());
                AppendText(tooltip, nameof(weapon.DamageSource), weapon.DamageSource);
                AppendNumber(tooltip, nameof(weapon.Damage), weapon.Damage);
                AppendNumber(tooltip, "Shield damage", weapon.ShieldDamageMultiplier * 100, "%");
                AppendNumber(tooltip, "Hull damage", weapon.HullDamageMultiplier * 100, "%");
                AppendNumber(tooltip, "Armor penetration", Math.Min(100, weapon.ArmorPenetrationPercent), "%");
                AppendNumber(tooltip, nameof(weapon.AttackSpeed), weapon.AttackSpeed, " /s");
                if (weapon.DeliveryType == WeaponDeliveryType.HitScan)
                    AppendNumber(tooltip, nameof(weapon.Range), weapon.Range);
                if (weapon.Projectile is { } projectile)
                {
                    AppendNumber(tooltip, "Projectile speed", projectile.Flight.Speed, " /s");
                    AppendNumber(tooltip, "Max lifetime", projectile.Flight.MaxLifetimeMs, " ms");
                    if (projectile.BlastRadius > 0) AppendNumber(tooltip, "Blast radius", projectile.BlastRadius);
                    if (projectile.Flight.Guidance is { } guidance)
                    {
                        AppendNumber(tooltip, "Turn rate", guidance.TurnRateDegreesPerSecond, " degrees/s");
                        AppendNumber(tooltip, "Lock break angle", guidance.BreakAngleDegrees, " degrees");
                    }
                }
                AppendNumber(tooltip, nameof(weapon.SpreadDegrees), weapon.SpreadDegrees, " degrees");
                AppendNumber(tooltip, nameof(weapon.EnergyConsumption), weapon.EnergyConsumption, " /s");
                switch (weapon.Supply)
                {
                    case AmmunitionSupplyDefinition ammunition:
                        AppendText(tooltip, "Supply", "Ammunition");
                        AppendNumber(tooltip, nameof(ammunition.AmmoCapacity), ammunition.AmmoCapacity);
                        AppendNumber(tooltip, "ReloadDuration", ammunition.ReloadDurationMs, " ms");
                        break;
                    case EnergySupplyDefinition energy:
                        AppendText(tooltip, "Supply", "Energy");
                        AppendNumber(tooltip, nameof(energy.EnergyPerShot), energy.EnergyPerShot);
                        break;
                }
                break;
        }
        if (entity != null)
            foreach (var upgrade in entity.Upgrades) tooltip.Append("\n\n").Append(InstalledIngredient(upgrade));
        if (data.CanStack)
        {
            var limit = data.StackLimit == int.MaxValue ? "Unlimited" : data.StackLimit.ToString(CultureInfo.InvariantCulture);
            AppendText(tooltip, "Quantity", quantity.GetValueOrDefault().ToString(CultureInfo.InvariantCulture));
            AppendText(tooltip, "Stack limit", limit);
        }
        return new IconDisplayData(tooltip.ToString(), data.CanStack ? quantity : null);
    }

    private static void AppendTargets(StringBuilder tooltip, TargetCategories targets, TargetCategories? affected = null)
    {
        if (targets == TargetCategories.None) AppendText(tooltip, "Placement", "Anywhere in range");
        else AppendText(tooltip, "Targets", targets.DisplayName());
        if (affected.HasValue) AppendText(tooltip, "Area affects", affected.Value.DisplayName());
    }

    private static void AppendNumber(StringBuilder tooltip, string name, double value, string unit = "") =>
        tooltip.Append('\n').Append(name).Append(": ").Append(FormatStat(value)).Append(unit);

    private static void AppendText(StringBuilder tooltip, string name, string value) =>
        tooltip.Append('\n').Append(name).Append(": ").Append(value);
}
