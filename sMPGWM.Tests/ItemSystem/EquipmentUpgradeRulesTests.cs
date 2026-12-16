using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.WeaponSystem;

namespace sMPGWM.Tests.ItemSystem;

public sealed class EquipmentUpgradeRulesTests
{
    private GameplayCatalogues _data = null!;

    [OneTimeSetUp]
    public void Load() => _data = GameplayTestData.Load();

    [TestCase("laser_mk2", "energy_per_shot_flat", true)]
    [TestCase("laser_mk2", "ammo_capacity_flat", false)]
    [TestCase("plasma_mk2", "energy_per_shot_flat", true)]
    [TestCase("plasma_mk2", "reload_duration_flat", false)]
    [TestCase("vulcan_mk2", "reload_duration_decreased", true)]
    [TestCase("vulcan_mk2", "energy_per_shot_flat", false)]
    [TestCase("mining_laser_mk1", "tool_slots_flat", false)]
    [TestCase("advanced_tool_fixture", "tool_slots_flat", true)]
    [TestCase("steel_hull", "health_flat", true)]
    [TestCase("steel_hull", "mass_decreased", true)]
    [TestCase("steel_hull", "attack_speed_flat", false)]
    [TestCase("steel_hull", "armor_penetration_flat", false)]
    [TestCase("steel_hull", "shield_damage_flat", false)]
    [TestCase("red_stardust", "mass_flat", false)]
    public void CompatibilityUsesLocalStatsSupplyAndCategory(string itemId, string modifierId, bool expected)
    {
        var item = _data.Items.GetById(itemId);
        var modifier = _data.Modifiers.GetById(modifierId);
        Assert.That(EquipmentUpgradeRules.IsCompatible(item, modifier, _data), Is.EqualTo(expected));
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

    [TestCase("laser_mk2", 1)]
    [TestCase("vulcan_mk2", 1)]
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

    [TestCase("laser_mk2", 0)]
    [TestCase("vulcan_mk2", 0)]
    [TestCase("hercules_mk2", 15)]
    [TestCase("plasma_mk2", 0)]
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
        Assert.That(upgraded.EnergyConsumption, Is.EqualTo(3.88));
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
