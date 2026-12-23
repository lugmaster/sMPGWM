using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.ProjectileSystem;
using sMPGWM.Scripts.WeaponSystem;

namespace sMPGWM.Tests.ItemSystem;

public sealed class EquipmentUpgradeRulesTests
{
    private GameplayCatalogues _data = null!;

    [OneTimeSetUp]
    public void Load() => _data = GameplayTestData.Load();

    [Test]
    public void UpgradeCompatibilityDependsOnSupplyAndSupportedStats()
    {
        bool Allows(string item, string modifier) =>
            EquipmentUpgradeRules.IsCompatible(_data.Items.GetById(item), _data.Modifiers.GetById(modifier), _data);

        Assert.That(Allows("laser_mk2", "energy_per_shot_flat"), Is.True);
        Assert.That(Allows("laser_mk2", "ammo_capacity_flat"), Is.False);
        Assert.That(Allows("vulcan_mk2", "reload_duration_decreased"), Is.True);
        Assert.That(Allows("vulcan_mk2", "energy_per_shot_flat"), Is.False);
        Assert.That(Allows("hercules_mk3", "projectile_mobility_increased"), Is.False);
        Assert.That(Allows("rocket_launcher_mk3", "projectile_mobility_increased"), Is.True);
        Assert.That(Allows("advanced_tool_fixture", "tool_slots_flat"), Is.True);
        Assert.That(Allows("mining_laser_mk1", "tool_slots_flat"), Is.False);
        Assert.That(Allows("red_stardust", "mass_flat"), Is.False);
    }

    [Test]
    public void EngineEfficiencyUpgradeLeavesAfterburnerCostUnchanged()
    {
        var engine = (EngineItemDefinition)_data.Items.GetById("impuls_thruster");
        var shard = Ingredient("pitch_violet_shard", "fractured", "energy_consumption_flat");
        Assert.That(EquipmentUpgradeRules.TryApply(engine, [shard], out var result, _data), Is.True);
        var upgraded = (EngineItemDefinition)result;
        Assert.That(upgraded.EnergyConsumption, Is.EqualTo(35));
        Assert.That(upgraded.AfterBurnerEnergyConsumption, Is.EqualTo(9));
    }

    [Test]
    public void GeneratorUpgradesCombineFlatAndPercentageRegenerationAndReduceEnergyCost()
    {
        var generator = (ShieldGeneratorItemDefinition)_data.Items.GetById("shield_blocker_mk5");
        var shard = Ingredient("cyan_white_shard", "fractured", "shield_regeneration_per_second_flat");
        var regen = Ingredient("purple_stardust", "impure", "shield_regeneration_per_second_increased");
        var efficiency = Ingredient("yellow_stardust", "impure", "energy_per_shield_point_decreased");
        Assert.That(EquipmentUpgradeRules.TryApply(generator, [shard, regen, efficiency], out var result, _data), Is.True);
        var upgraded = (ShieldGeneratorItemDefinition)result;
        Assert.That(upgraded.ShieldRegenerationPerSecond, Is.EqualTo(17.51).Within(1e-10));
        Assert.That(upgraded.ShieldRecoveryPerSecond, Is.EqualTo(generator.ShieldRecoveryPerSecond));
        Assert.That(upgraded.EnergyPerShieldPoint, Is.EqualTo(.97).Within(1e-10));
        Assert.That(upgraded.ShieldCapacity, Is.EqualTo(generator.ShieldCapacity));
        Assert.That(EquipmentUpgradeRules.IsCompatible(_data.Items.GetById("lithium_graphite_battery"),
            _data.Modifiers.GetById("shield_regeneration_per_second_flat"), _data), Is.False);
    }

    [Test]
    public void LauncherUpgradeChangesEffectiveDamageWithoutChangingSharedProjectile()
    {
        var launcher = (WeaponItemDefinition)_data.Items.GetById("rocket_launcher_mk2");
        var shard = Ingredient("pale_cyan_shard", "fractured", "weapon_damage_flat");
        Assert.That(EquipmentUpgradeRules.TryPreview(launcher, [shard], out var preview, _data), Is.True);
        Assert.That(EquipmentUpgradeRules.TryApply(launcher, [shard], out var result, _data), Is.True);
        var upgraded = (WeaponItemDefinition)result;
        Assert.That(((WeaponItemDefinition)preview).Damage, Is.EqualTo(192));
        Assert.That(WeaponValueResolver.Resolve(upgraded).Damage, Is.EqualTo(192));
        Assert.That(upgraded.Projectile, Is.SameAs(launcher.Projectile));
        Assert.That(launcher.Damage, Is.EqualTo(190));
    }

    [Test]
    public void RocketUpgradesCombineShardAndStardustValuesOnTheInstalledLauncherOnly()
    {
        var launcher = (WeaponItemDefinition)_data.Items.GetById("rocket_launcher_mk5");
        var shard = Ingredient("pale_cyan_shard", "ordinary", "projectile_speed_flat", "projectile_max_lifetime_flat",
            "blast_radius_flat");
        var orange = Ingredient("orange_stardust", "faint", "projectile_speed_increased", "projectile_mobility_increased");
        var yellow = Ingredient("yellow_stardust", "impure", "projectile_max_lifetime_increased");
        AppliedIngredient[] upgrades = [shard, orange, yellow];
        Assert.That(EquipmentUpgradeRules.TryPreview(launcher, upgrades, out var preview, _data), Is.True);
        Assert.That(EquipmentUpgradeRules.TryApply(launcher, upgrades, out var result, _data), Is.True);
        Assert.That(result, Is.EqualTo(preview));
        var plan = WeaponDefinitionCompiler.Prepare(result)!;
        var rocket = plan.Definition.Projectile!;
        Assert.That(plan.ProjectileSpeed, Is.EqualTo(824));
        Assert.That(rocket.Flight.MaxLifetimeMs, Is.EqualTo(3193));
        Assert.That(plan.FlightDurationTicks, Is.EqualTo(191.58).Within(1e-10));
        Assert.That(rocket.Flight.Guidance, Is.EqualTo(new ProjectileGuidance(92.7f, 61.8f)));
        Assert.That(rocket.BlastRadius, Is.EqualTo(110));
        Assert.That(launcher.Projectile, Is.SameAs(_data.Projectiles.GetById("standard_rocket")));
        Assert.That(launcher.Projectile!.Flight.Guidance, Is.EqualTo(new ProjectileGuidance(90, 60)));
        Assert.That(launcher.Projectile.BlastRadius, Is.EqualTo(100));
        Assert.That(WeaponDefinitionCompiler.Prepare(launcher)!.FlightDurationTicks, Is.EqualTo(180));
    }

    [Test]
    public void StackedProjectileMobilityCapsOnlyTheLockBreakAngle()
    {
        var launcher = (WeaponItemDefinition)_data.Items.GetById("rocket_launcher_mk5");
        launcher = launcher with { Projectile = launcher.Projectile! with { Flight = launcher.Projectile.Flight with { Guidance = new(90, 179) } } };
        const string mobility = "projectile_mobility_increased";
        var orange = Ingredient("orange_stardust", "crude", mobility, mobility, mobility);
        var red = Ingredient("red_stardust", "faint", "blast_radius_increased", "weapon_damage_increased");
        Assert.That(EquipmentUpgradeRules.TryApply(launcher, [orange, red], out var result, _data), Is.True);
        var weapon = (WeaponItemDefinition)result;
        Assert.That(weapon.Projectile!.Flight.Guidance, Is.EqualTo(new ProjectileGuidance(99.9f, 180)));
        Assert.That(weapon.Projectile.BlastRadius, Is.EqualTo(103));
        Assert.That(WeaponValueResolver.Resolve(weapon).Damage, Is.EqualTo(510.88));
    }

    [Test]
    public void HeavyCannonSpeedDoesNotShortenFlightAndMaxLifetimeExtendsIt()
    {
        var cannon = _data.Items.GetById("hercules_mk3");
        var speed = Ingredient("pale_cyan_shard", "fractured", "projectile_speed_flat");
        var lifetime = Ingredient("yellow_stardust", "impure", "projectile_max_lifetime_increased");
        Assert.That(EquipmentUpgradeRules.TryApply(cannon, [speed], out var faster, _data), Is.True);
        Assert.That(WeaponDefinitionCompiler.Prepare(faster)!.FlightDurationTicks, Is.EqualTo(300));
        Assert.That(EquipmentUpgradeRules.TryApply(cannon, [speed, lifetime], out var result, _data), Is.True);
        var plan = WeaponDefinitionCompiler.Prepare(result)!;
        Assert.That(plan.ProjectileSpeed, Is.EqualTo(850));
        Assert.That(plan.FlightDurationTicks, Is.EqualTo(309));
        Assert.That(plan.Definition.Projectile!.Flight.Guidance, Is.Null);
        Assert.That(plan.Definition.Projectile.BlastRadius, Is.Zero);
        var shared = _data.Projectiles.GetById("heavy_canon_standard");
        Assert.That(shared.Flight.Speed, Is.EqualTo(800));
        Assert.That(shared.Flight.MaxLifetimeMs, Is.EqualTo(5000));
    }

    [Test]
    public void ShieldDamageShardRequiresAnAvailableSlotAndAddsTwoPoints()
    {
        var shard = Ingredient("pale_cyan_shard", "fractured", "shield_damage_flat");
        Assert.That(EquipmentUpgradeRules.TryApply(_data.Items.GetById("plasma_mk1"), [shard], out _, _data), Is.False);
        Assert.That(EquipmentUpgradeRules.TryApply(_data.Items.GetById("plasma_mk2"), [shard], out var result, _data), Is.True);
        var upgraded = (WeaponItemDefinition)result;
        Assert.That(upgraded.ShieldDamageMultiplier, Is.EqualTo(1.27).Within(1e-12));
        Assert.That(upgraded.Damage, Is.EqualTo(19));
    }

    [TestCase("hercules_mk2", .8)]
    [TestCase("plasma_mk2", 1.25)]
    public void ShieldDamagePreviewAndUpgradeAddFivePointsToEachWeaponsBaseline(string id, double baseline)
    {
        var weapon = (WeaponItemDefinition)_data.Items.GetById(id);
        var shard = Ingredient("pale_cyan_shard", "ordinary", "weapon_damage_flat", "attack_speed_flat", "shield_damage_flat");
        Assert.That(EquipmentUpgradeRules.TryPreview(weapon, [shard], out var preview, _data), Is.True);
        Assert.That(EquipmentUpgradeRules.TryApply(weapon, [shard], out var result, _data), Is.True);
        Assert.That(((WeaponItemDefinition)preview).ShieldDamageMultiplier, Is.EqualTo(baseline + .05).Within(1e-12));
        Assert.That(((WeaponItemDefinition)result).ShieldDamageMultiplier, Is.EqualTo(baseline + .05).Within(1e-12));
        Assert.That(weapon.ShieldDamageMultiplier, Is.EqualTo(baseline));
    }

    [Test]
    public void PenetrationRequiresAnAvailableShardSlot()
    {
        var shard = Ingredient("pale_cyan_shard", "fractured", "armor_penetration_flat");
        Assert.That(EquipmentUpgradeRules.TryApply(_data.Items.GetById("hercules_mk1"), [shard], out _, _data), Is.False);
        Assert.That(EquipmentUpgradeRules.TryApply(_data.Items.GetById("hercules_mk2"), [shard], out var result, _data), Is.True);
        Assert.That(((WeaponItemDefinition)result).ArmorPenetrationPercent, Is.EqualTo(17));
    }

    [TestCase("rocket_launcher_mk2")]
    [TestCase("hazardous_rocket_launcher_mk2")]
    public void ExplosiveLaunchersRejectPenetrationShardsButAllowShieldDamage(string id)
    {
        var launcher = _data.Items.GetById(id);
        var penetration = Ingredient("pale_cyan_shard", "fractured", "armor_penetration_flat");
        Assert.That(EquipmentUpgradeRules.IsCompatible(launcher, penetration.Modifiers[0], _data), Is.False);
        Assert.That(EquipmentUpgradeRules.TryPreview(launcher, [penetration], out _, _data), Is.False);
        Assert.That(EquipmentUpgradeRules.TryApply(launcher, [penetration], out _, _data), Is.False);
        var shield = Ingredient("pale_cyan_shard", "fractured", "shield_damage_flat");
        Assert.That(EquipmentUpgradeRules.TryApply(launcher, [shield], out var upgraded, _data), Is.True);
        Assert.That(((WeaponItemDefinition)upgraded).ShieldDamageMultiplier, Is.EqualTo(.82).Within(1e-12));
    }

    [TestCase("laser_mk2", 0)]
    [TestCase("hercules_mk2", 15)]
    public void TierTwoPenetrationAddsFivePointsToOnlyTheUpgradedItem(string id, int baseline)
    {
        var weapon = (WeaponItemDefinition)_data.Items.GetById(id);
        var shard = Ingredient("pale_cyan_shard", "ordinary", "weapon_damage_flat", "attack_speed_flat", "armor_penetration_flat");
        Assert.That(EquipmentUpgradeRules.TryPreview(weapon, [shard], out var preview, _data), Is.True);
        Assert.That(EquipmentUpgradeRules.TryApply(weapon, [shard], out var result, _data), Is.True);
        Assert.That(((WeaponItemDefinition)preview).ArmorPenetrationPercent, Is.EqualTo(baseline + 5));
        Assert.That(((WeaponItemDefinition)result).ArmorPenetrationPercent, Is.EqualTo(baseline + 5));
        Assert.That(weapon.ArmorPenetrationPercent, Is.EqualTo(baseline));
    }

    [Test]
    public void CombinedResultUsesEachSlotsTierAndSumsPercentagesAfterFlats()
    {
        var weapon = (WeaponItemDefinition)_data.Items.GetById("laser_mk2") with { Tier = 5 };
        var first = Ingredient("pale_cyan_shard", "ordinary", "weapon_damage_flat", "attack_speed_flat", "weapon_damage_flat");
        var second = Ingredient("pitch_violet_shard", "fractured", "energy_per_shot_flat");
        var red = Ingredient("red_stardust", "crude", "weapon_damage_increased", "weapon_damage_increased", "weapon_damage_increased");
        var yellow = Ingredient("yellow_stardust", "faint", "energy_per_shot_decreased", "energy_consumption_decreased");
        AppliedIngredient[] upgrades = [first, second, red, yellow];
        Assert.That(EquipmentUpgradeRules.TryApply(weapon, upgrades, out var result, _data), Is.True);
        var upgraded = (WeaponItemDefinition)result;
        Assert.That(upgraded.Damage, Is.EqualTo(16.65));
        Assert.That(upgraded.AttackSpeed, Is.EqualTo(6.5));
        Assert.That(upgraded.EnergyConsumption, Is.EqualTo(24.25));
        Assert.That(((EnergySupplyDefinition)upgraded.Supply).EnergyPerShot, Is.EqualTo(1.84));
        Assert.That(WeaponDefinitionCompiler.Prepare(upgraded)!.Definition, Is.SameAs(upgraded));
        Assert.That(weapon.Damage, Is.EqualTo(8));
        Assert.That(((EnergySupplyDefinition)weapon.Supply).EnergyPerShot, Is.EqualTo(2));
    }

    [Test]
    public void PreviewAndGameplayRoundDamageAfterCombiningAllModifiers()
    {
        var weapon = (WeaponItemDefinition)_data.Items.GetById("laser_mk5") with { Damage = 14 };
        const string damage = "weapon_damage_flat";
        var shard = Ingredient("pale_cyan_shard", "pristine", damage, damage, damage, damage, damage);
        var dust = Ingredient("red_stardust", "faint", "weapon_damage_increased", "weapon_damage_increased");
        Assert.That(EquipmentUpgradeRules.TryPreview(weapon, [shard, dust], out var preview, _data), Is.True);
        Assert.That(EquipmentUpgradeRules.TryApply(weapon, [shard, dust], out var applied, _data), Is.True);
        Assert.That(((WeaponItemDefinition)preview).Damage, Is.EqualTo(34.98));
        Assert.That(((WeaponItemDefinition)applied).Damage, Is.EqualTo(34.98));
    }

    [Test]
    public void DamageRoundsMidpointsAwayFromZero()
    {
        var weapon = (WeaponItemDefinition)_data.Items.GetById("vulcan_mk3") with { Damage = 3.5 };
        var dust = Ingredient("red_stardust", "impure", "weapon_damage_increased");
        Assert.That(EquipmentUpgradeRules.TryApply(weapon, [dust], out var applied, _data), Is.True);
        Assert.That(((WeaponItemDefinition)applied).Damage, Is.EqualTo(3.61));
    }

    [Test]
    public void PreviewSkipsUnallocatedSlotsWithoutMovingTheRemainingChoicesToAnotherTier()
    {
        var weapon = _data.Items.GetById("vulcan_mk2");
        var upgrade = Ingredient("pale_cyan_shard", "ordinary", "ammo_capacity_flat", null, "reload_duration_flat");
        Assert.That(EquipmentUpgradeRules.TryPreview(weapon, [upgrade], out var preview, _data), Is.True);
        var ammo = (AmmunitionSupplyDefinition)((WeaponItemDefinition)preview).Supply;
        Assert.That(ammo.AmmoCapacity, Is.EqualTo(85));
        Assert.That(ammo.ReloadDurationMs, Is.EqualTo(1100));
        Assert.That(EquipmentUpgradeRules.TryApply(weapon, [upgrade], out var result, _data), Is.False);
        Assert.That(result, Is.SameAs(weapon));
    }

    [Test]
    public void IngredientKindAndEquipmentTierIndependentlyLimitCapacity()
    {
        var weapon = _data.Items.GetById("vulcan_mk2");
        var shard = Ingredient("pale_cyan_shard", "fractured", "weapon_damage_flat");
        var red = Ingredient("red_stardust", "impure", "weapon_damage_increased");
        Assert.That(EquipmentUpgradeRules.TryApply(weapon, [shard], out _, _data), Is.True);
        Assert.That(EquipmentUpgradeRules.TryApply(weapon, [red], out _, _data), Is.False);
        Assert.That(EquipmentUpgradeRules.TryApply(weapon with { Tier = 3 }, [shard, shard], out _, _data), Is.False);
        Assert.That(EquipmentUpgradeRules.TryApply(weapon with { Tier = 3 }, [red, red], out _, _data), Is.False);
        Assert.That(EquipmentUpgradeRules.TryApply(weapon with { Tier = 1 }, [shard], out _, _data), Is.False);
    }

    [Test]
    public void RejectsWrongPoolSupplySlotCountQualityAndForgedTierValues()
    {
        var weapon = _data.Items.GetById("laser_mk2");
        var wrongPool = Ingredient("pale_cyan_shard", "fractured", "mass_flat");
        var wrongSupply = Ingredient("pale_cyan_shard", "fractured", "reload_duration_flat");
        var tooFew = Ingredient("pale_cyan_shard", "jagged", "weapon_damage_flat");
        var tooMany = Ingredient("pale_cyan_shard", "fractured", "attack_speed_flat", "weapon_damage_flat");
        var wrongQuality = new AppliedIngredient(tooFew.Ingredient, _data.StardustQualities.GetById("impure"), tooFew.Modifiers);
        var forged = new AppliedIngredient(tooFew.Ingredient, wrongPool.Quality,
            [tooFew.Modifiers[0] with { TierValues = [999_999d, 999_999d] }]);
        foreach (var invalid in new[] { wrongPool, wrongSupply, tooFew, tooMany, wrongQuality, forged })
        {
            Assert.That(EquipmentUpgradeRules.TryApply(weapon, [invalid], out var result, _data), Is.False);
            Assert.That(result, Is.SameAs(weapon));
        }
    }

    [Test]
    public void InvalidFinalSupplyValuesAreRejectedBeforeConsumingAnIngredient()
    {
        var weapon = (WeaponItemDefinition)_data.Items.GetById("hercules_mk2") with
        {
            Supply = new AmmunitionSupplyDefinition(1, 50)
        };
        var shard = Ingredient("pale_cyan_shard", "fractured", "reload_duration_flat");
        Assert.That(EquipmentUpgradeRules.TryApply(weapon, [shard], out var result, _data), Is.False);
        Assert.That(result, Is.SameAs(weapon));
    }

    [Test]
    public void AppliedSelectionsAreImmutableAndCompareByContent()
    {
        var original = Ingredient("pale_cyan_shard", "fractured", "attack_speed_flat");
        var list = new[] { original.Modifiers[0] };
        var copy = new AppliedIngredient(original.Ingredient, original.Quality, list);
        list[0] = _data.Modifiers.GetById("weapon_damage_flat");
        Assert.That(copy, Is.EqualTo(original));
        Assert.That(copy.GetHashCode(), Is.EqualTo(original.GetHashCode()));
        Assert.Throws<NotSupportedException>(() => ((IList<EquipmentModifierDefinition>)copy.Modifiers).Clear());
    }

    private AppliedIngredient Ingredient(string ingredientId, string qualityId, params string?[] choices)
    {
        var definition = (IngredientItemDefinition)_data.Items.GetById(ingredientId);
        var quality = EquipmentUpgradeRules.Qualities(definition, _data).GetById(qualityId);
        var modifiers = new EquipmentModifierDefinition[choices.Length];
        for (var i = 0; i < choices.Length; i++)
            modifiers[i] = choices[i] is { } id ? _data.Modifiers.GetById(id) : null!;
        return new(definition, quality, modifiers);
    }
}
