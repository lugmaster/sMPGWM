using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.StatSystem;
using sMPGWM.Scripts.UiSystem.Items;

namespace sMPGWM.Tests.UiSystem;

[Category("Godot")]
public sealed class ShipStatOverviewTests
{
    private static GameplayCatalogues Data => GameplayDefinitions.Current;

    [Test]
    public void MassClassRefreshesHandlingAndShowsTheLastThreshold()
    {
        var ship = Data.Ships.GetById("fighter_m");
        var slots = new ItemEntity?[EquipmentSlotDefinition.Defaults.Count];
        slots[Slot("engine")] = new(ItemEntityId.Create(), Data.Items.GetById("ion_thruster"), 1);
        var snapshot = new EquipmentSnapshot(1, slots);
        using var runtime = CreateRuntime(ship, snapshot);
        var view = new ShipStatOverview();
        view.Refresh(ship, runtime, snapshot, default);
        Assert.That(view.Rows[Find(view, "mass_class")].Value, Is.EqualTo("Very Light"));
        Assert.That(view.Rows[Find(view, "next_mass_class")].Value, Is.EqualTo("Light"));
        Assert.That(view.Rows[Find(view, "rotation_speed")].Value, Is.EqualTo("9.6"));
        var initialMass = runtime.ResolvedShipStats.Mass;
        var source = new StatContributionSource(StatContributionKind.Player, 1);
        runtime.SetStatModifiers(source, [new(ShipStat.Mass, StatModifierOperation.Flat, 460 - initialMass)]);
        Assert.That(view.Refresh(ship, runtime, snapshot, default), Is.True);
        Assert.That(view.Rows[Find(view, "mass_class")].Value, Is.EqualTo("Light"));
        Assert.That(view.Rows[Find(view, "mass_to_next_class")].Value, Is.EqualTo("40"));
        Assert.That(view.Rows[Find(view, "rotation_speed")].Value, Is.EqualTo("8.8"));
        runtime.SetStatModifiers(source, [new(ShipStat.Mass, StatModifierOperation.Flat, 579.5 - initialMass)]);
        Assert.That(view.Refresh(ship, runtime, snapshot, default), Is.True);
        Assert.That(view.Rows[Find(view, "mass_class")].Value, Is.EqualTo("Heavy"));
        Assert.That(view.Rows[Find(view, "next_mass_class")].Value, Is.EqualTo("Very Heavy"));
        Assert.That(view.Rows[Find(view, "mass_to_next_class")].Value, Is.EqualTo("0.5"));
        Assert.That(view.Rows[Find(view, "acceleration")].Value, Is.EqualTo("1.09 (1.51)"));
        Assert.That(view.Rows[Find(view, "rotation_speed")].Value, Is.EqualTo("6.72"));
        Assert.That(view.Tooltip(Find(view, "mass")), Does.Contain("Braking   ×0.9").And.Contain("Very Heavy starts at 580"));
        runtime.SetStatModifiers(source, [new(ShipStat.Mass, StatModifierOperation.Flat, 580 - initialMass)]);
        Assert.That(view.Refresh(ship, runtime, snapshot, default), Is.True);
        Assert.That(view.Rows[Find(view, "mass_class")].Value, Is.EqualTo("Very Heavy"));
        Assert.That(view.Rows[Find(view, "next_mass_class")].Value, Is.EqualTo("—"));
        Assert.That(view.Tooltip(Find(view, "mass_class")), Does.Contain("Highest mass class"));
    }

    [TestCase(0, "0 (0%)")]
    [TestCase(15, "15 (13.04%)")]
    [TestCase(100, "100 (50%)")]
    [TestCase(300, "300 (75%)")]
    public void ArmorDisplaysRatingAndActualDamageReduction(int armor, string expected)
    {
        var ship = Data.Ships.GetById("fighter");
        var slots = new ItemEntity?[EquipmentSlotDefinition.Defaults.Count];
        var hull = (HullItemDefinition)Data.Items.GetById("steel_hull") with { Armor = armor };
        slots[Slot("hull")] = new(ItemEntityId.Create(), hull, 1);
        var snapshot = new EquipmentSnapshot(1, slots);
        using var runtime = CreateRuntime(ship, snapshot);
        var view = new ShipStatOverview();
        view.Refresh(ship, runtime, snapshot, default);
        var index = Find(view, "armor");
        Assert.That(view.Rows[index].Value, Is.EqualTo(expected));
        Assert.That(view.Tooltip(index), Does.Contain("Total   " + expected).And.Contain("percentage points"));
        var health = new Scripts.HealthSystem.HealthSystem();
        health.Install(100);
        Assert.That(Scripts.HealthSystem.HealthSystem.ArmorReductionPercent(armor),
            Is.EqualTo(health.PreviewDamage(100, armor)).Within(1e-10));
    }

    [Test]
    public void ShipValuesAreBaseAndOnlyInstalledUpgradesAreModifiers()
    {
        var ship = new ShipDefinition("Fighter", "", Data.ShipPresentations.GetById("fighter"),
            new() { Speed = 50, ShieldCapacity = 30 }, 1, 150);
        var slots = new ItemEntity?[EquipmentSlotDefinition.Defaults.Count];
        slots[Slot("engine")] = new(ItemEntityId.Create(), Data.Items.GetById("ion_thruster"), 1);
        slots[Slot("shield_generator")] = Upgraded("plasma_field_deflector", "cyan_white_shard", "shield_flat");
        var snapshot = new EquipmentSnapshot(1, slots);
        using var runtime = CreateRuntime(ship, snapshot);
        var view = new ShipStatOverview();
        Assert.That(view.Refresh(ship, runtime, snapshot, default), Is.True);
        var speed = view.Tooltip(Find(view, "speed"));
        Assert.That(view.Rows[Find(view, "speed")].Value, Is.EqualTo("500 (525)"));
        Assert.That(view.Rows[Find(view, "acceleration")].Value, Is.EqualTo("1.2 (1.7)"));
        Assert.That(speed, Does.Contain("Afterburner").And.Contain("Base   525"));
        Assert.That(view.Tooltip(Find(view, "acceleration")), Does.Contain("Afterburner").And.Contain("Base   1.7"));
        Assert.That(speed, Does.Contain("Base   500").And.Contain("Fighter   50").And.Contain("Ion Thruster   450")
            .And.Not.Contain("Modifiers"));
        var shield = Find(view, "shield");
        Assert.That(view.Rows[shield].Value, Is.EqualTo("200"));
        Assert.That(view.Tooltip(shield), Does.Contain("Base   150").And.Contain("Fighter   30")
            .And.Contain("Plasma Field Deflector   120").And.Contain("Modifiers").And.Contain("+50")
            .And.Not.Contain("Buffs / Debuffs"));
        var effect = new SupportedBehaviour(Data.Behaviours.GetById("shieldCapacityBoost"), 1800) { Modifiers = [new(ShipStat.ShieldCapacity, StatModifierOperation.Increased, .5)] };
        Assert.That(runtime.ApplyBehaviour(effect, 0, 1, out _), Is.True);
        Assert.That(view.Refresh(ship, runtime, snapshot, default), Is.True);
        Assert.That(view.Tooltip(shield), Does.Contain("Base   150").And.Contain("Buffs / Debuffs")
            .And.Contain(effect.Definition.DisplayName).And.Contain("+50%").And.Contain("Total   300"));
    }

    [Test]
    public void ShieldRatesAndEnergyDrawRefreshAcrossDamageDowntimeAndRecovery()
    {
        var ship = Data.Ships.GetById("fighter");
        var slots = new ItemEntity?[EquipmentSlotDefinition.Defaults.Count];
        var generator = (ShieldGeneratorItemDefinition)Data.Items.GetById("shield_blocker") with { ShieldRecoveryPerSecond = 3 };
        slots[Slot("shield_generator")] = new(ItemEntityId.Create(), generator, 1);
        slots[Slot("reactor")] = new(ItemEntityId.Create(), Data.Items.GetById("neutron_reactor"), 1);
        var snapshot = new EquipmentSnapshot(1, slots);
        using var runtime = CreateRuntime(ship, snapshot);
        var view = new ShipStatOverview();
        view.Refresh(ship, runtime, snapshot, default);
        var regen = Find(view, "shield_regeneration_per_second");
        var recovery = Find(view, "shield_recovery_per_second");
        var consumption = Find(view, "energy_consumption");
        var passive = runtime.EnergyConsumption;
        Assert.That(view.Rows[regen].Value, Is.EqualTo("5/s"));
        Assert.That(view.Rows[recovery].Value, Is.EqualTo("3/s"));
        Assert.That(view.Tooltip(recovery), Does.Contain("Shield Blocker Mk1   3/s"));
        Assert.That(ItemDisplayFormatter.Create(slots[Slot("shield_generator")]).Tooltip, Does.Contain("Shield recovery: 3 /s"));
        Assert.That(view.Rows[Find(view, "energy_per_shield_point")].Value, Is.EqualTo("1"));
        Assert.That(view.Rows[consumption].Value, Is.EqualTo($"{passive}/s"));

        runtime.SetShieldCurrent(50);
        Assert.That(view.Refresh(ship, runtime, snapshot, default), Is.True);
        Assert.That(view.Rows[consumption].Value, Is.EqualTo($"{passive + 5}/s"));
        Assert.That(view.Tooltip(consumption), Does.Contain("Shield regeneration   +5/s").And.Not.Contain("(idle)"));
        runtime.SetShieldCurrent(0);
        Assert.That(view.Refresh(ship, runtime, snapshot, default), Is.True);
        Assert.That(view.Rows[regen].Value, Is.EqualTo("0/s"));
        Assert.That(view.Rows[consumption].Value, Is.EqualTo($"{passive}/s"));
        runtime.AdvanceResources(runtime.ShieldDowntimeDeadline);
        Assert.That(view.Refresh(ship, runtime, snapshot, default), Is.True);
        Assert.That(view.Rows[regen].Value, Is.EqualTo("3/s"));
        Assert.That(view.Tooltip(regen), Does.Contain("Recovery after downtime").And.Contain("no extra energy cost"));
        Assert.That(view.Rows[consumption].Value, Is.EqualTo($"{passive}/s"));
        Assert.That(view.Rows[Find(view, "energy_per_shield_point")].Value, Is.EqualTo("0"));
        Assert.That(view.Refresh(ship, runtime, snapshot, default), Is.False);
    }

    [Test]
    public void RecoveryTooltipRefreshesWhenNormalAndRecoveryRatesAndCostsMatch()
    {
        var ship = Data.Ships.GetById("fighter");
        var slots = new ItemEntity?[EquipmentSlotDefinition.Defaults.Count];
        var generator = (ShieldGeneratorItemDefinition)Data.Items.GetById("shield_blocker");
        slots[Slot("shield_generator")] = new(ItemEntityId.Create(), generator with
            { ShieldRecoveryPerSecond = generator.ShieldRegenerationPerSecond, EnergyPerShieldPoint = 0 }, 1);
        slots[Slot("reactor")] = new(ItemEntityId.Create(), Data.Items.GetById("neutron_reactor"), 1);
        var snapshot = new EquipmentSnapshot(1, slots);
        using var runtime = CreateRuntime(ship, snapshot);
        var view = new ShipStatOverview();
        runtime.SetShieldCurrent(0);
        runtime.AdvanceResources(runtime.ShieldDowntimeDeadline);
        view.Refresh(ship, runtime, snapshot, default);
        var regen = Find(view, "shield_regeneration_per_second");
        Assert.That(view.Tooltip(regen), Does.Contain("Recovery after downtime"));
        runtime.SetShieldCurrent(runtime.Shield.Capacity);
        Assert.That(view.Refresh(ship, runtime, snapshot, default), Is.True);
        Assert.That(view.Tooltip(regen), Does.Not.Contain("Recovery after downtime"));
    }

    [Test]
    public void MassBreakdownIncludesRuntimesInstalledInAnAmplifier()
    {
        var ship = Data.Ships.GetById("fighter");
        var slots = new ItemEntity?[EquipmentSlotDefinition.Defaults.Count];
        var amplifier = new ItemEntity(ItemEntityId.Create(), Data.Items.GetById("psionic_amplifier"), 1);
        amplifier.RuntimeSlots[0] = new(ItemEntityId.Create(), Data.Items.GetById("psionic_runtime_infection"), 1);
        slots[Slot("hightech_slot_1")] = amplifier;
        var snapshot = new EquipmentSnapshot(1, slots);
        using var runtime = CreateRuntime(ship, snapshot);
        var view = new ShipStatOverview();
        view.Refresh(ship, runtime, snapshot, default);
        Assert.That(view.Tooltip(Find(view, "mass")), Does.Contain("Infection Runtime   1"));
    }

    [Test]
    public void MiningEfficiencyBuffDisplaysTheFlatIncreaseInPercentagePoints()
    {
        var ship = Data.Ships.GetById("fighter");
        var slots = new ItemEntity?[EquipmentSlotDefinition.Defaults.Count];
        slots[Slot("tool_fixture")] = new(ItemEntityId.Create(), Data.Items.GetById("basic_tool_fixture"), 1);
        var laser = slots[Slot("tool_1")] = new ItemEntity(ItemEntityId.Create(), Data.Items.GetById("mining_laser_mk1"), 1);
        var snapshot = new EquipmentSnapshot(1, slots);
        using var runtime = CreateRuntime(ship, snapshot);
        Assert.That(Data.AbilityDefinitions.TryGetBehaviour("miningEfficiencyBoost", out var boost), Is.True);
        Assert.That(runtime.ApplyBehaviour(boost, 0, 1, out _), Is.True);
        var view = new ShipStatOverview();
        view.Refresh(ship, runtime, snapshot, default);
        Assert.That(view.Tooltip(Find(view, "mining_efficiency", laser)),
            Does.Contain("Base   65%").And.Contain("+20 pp").And.Contain("Total   85%"));
    }

    [Test]
    public void LocalUpgradesAndPerWeaponEffectsUseTheCorrectSourceAndBaseline()
    {
        var ship = Data.Ships.GetById("fighter");
        var slots = new ItemEntity?[EquipmentSlotDefinition.Defaults.Count];
        slots[Slot("weapon_1")] = Upgraded("laser_mk3", "orange_stardust", "mass_decreased");
        slots[Slot("weapon_2")] = Upgraded("vulcan_mk2", "pale_cyan_shard", "weapon_damage_flat");
        var snapshot = new EquipmentSnapshot(1, slots);
        using var runtime = CreateRuntime(ship, snapshot);
        var view = new ShipStatOverview();
        view.Refresh(ship, runtime, snapshot, default);
        var mass = view.Tooltip(Find(view, "mass"));
        Assert.That(mass, Does.Contain("Laser Mk3   3").And.Contain("Orange Stardust").And.Contain("-3%")
            .And.Not.Contain("Pale-Cyan Shard"));
        var damage = Find(view, "weapon_damage", slots[Slot("weapon_2")]);
        Assert.That(view.Tooltip(damage), Does.Contain("Base   3.5").And.Contain("Pale-Cyan Shard").And.Contain("Total   5.5"));
        var effect = new SupportedBehaviour(Data.Behaviours.GetById("shieldCapacityBoost"), 30)
            { Modifiers = [new(ShipStat.WeaponDamage, StatModifierOperation.Increased, .2)] };
        runtime.ApplyBehaviour(effect, 0, 1, out _);
        Assert.That(view.Refresh(ship, runtime, snapshot, default), Is.True);
        Assert.That(view.Rows[damage].Value, Is.EqualTo("6.6"));
        var laser = Find(view, "weapon_damage", slots[Slot("weapon_1")]);
        Assert.That(view.Tooltip(laser), Does.Contain("Total   12").And.Contain("+20%").And.Not.Contain("Modifiers"));
        Assert.That(view.Rows[Find(view, "firing", slots[Slot("weapon_1")])].Value, Is.EqualTo("14/s"));
        for (var i = 0; i < view.Rows.Count; i++)
            Assert.That(view.Tooltip(i), Is.Not.Empty);
    }

    [Test]
    public void WeaponDetailsShowLocalInteractionAndOverviewIncludesActivePenetrationEffects()
    {
        var ship = Data.Ships.GetById("fighter");
        var slots = new ItemEntity?[EquipmentSlotDefinition.Defaults.Count];
        slots[Slot("hightech_slot_1")] = new(ItemEntityId.Create(), Data.Items.GetById("heavy_weapon_upgrade"), 1);
        var launcher = slots[Slot("weapon_1")] = new ItemEntity(ItemEntityId.Create(), Data.Items.GetById("rocket_launcher_mk2"), 1);
        var weapon = slots[Slot("weapon_2")] = Upgraded("hercules_mk2", "pale_cyan_shard", "armor_penetration_flat");
        var snapshot = new EquipmentSnapshot(1, slots);
        using var runtime = CreateRuntime(ship, snapshot);
        var effect = new SupportedBehaviour(Data.Behaviours.GetById("shieldCapacityBoost"), 30)
        {
            Modifiers = [new(ShipStat.WeaponArmorPenetration, StatModifierOperation.Flat, 5),
                new(ShipStat.WeaponShieldDamage, StatModifierOperation.Flat, 5)]
        };
        runtime.ApplyBehaviour(effect, 0, 1, out _);
        var view = new ShipStatOverview();
        view.Refresh(ship, runtime, snapshot, default);
        var index = Find(view, "armor_penetration", weapon);
        Assert.That(view.Rows[index].Value, Is.EqualTo("22%"));
        Assert.That(view.Tooltip(index), Does.Contain("Base   15%").And.Contain("Pale-Cyan Shard").And.Contain("Total   22%"));
        Assert.That(ItemDisplayFormatter.Create(weapon).Tooltip, Does.Contain("Shield damage: 80%").And.Contain("Armor penetration: 17%"));
        var rocketPenetration = Find(view, "armor_penetration", launcher);
        Assert.That(view.Rows[rocketPenetration].Value, Is.EqualTo("0%"));
        Assert.That(view.Tooltip(rocketPenetration), Does.Contain("Base   0%").And.Not.Contain("Buffs / Debuffs"));
        Assert.That(view.Tooltip(Find(view, "shield_damage", launcher)), Does.Contain("+5%").And.Contain("Total   85%"));
    }

    [Test]
    public void RocketDetailsAttributeBothGuidanceValuesToTheSameMobilityUpgrade()
    {
        var ship = Data.Ships.GetById("fighter");
        var slots = new ItemEntity?[EquipmentSlotDefinition.Defaults.Count];
        slots[Slot("hightech_slot_1")] = new(ItemEntityId.Create(), Data.Items.GetById("heavy_weapon_upgrade"), 1);
        var launcher = slots[Slot("weapon_1")] = Upgraded("rocket_launcher_mk2", "pale_cyan_shard", "blast_radius_flat");
        var guided = slots[Slot("weapon_2")] = Upgraded("rocket_launcher_mk3", "orange_stardust", "projectile_mobility_increased");
        var snapshot = new EquipmentSnapshot(1, slots);
        using var runtime = CreateRuntime(ship, snapshot);
        var view = new ShipStatOverview();
        view.Refresh(ship, runtime, snapshot, default);
        foreach (var row in view.Rows)
            if (row.Item == launcher) Assert.That(row.Id, Is.Not.EqualTo("range"));
        Assert.That(view.Rows[Find(view, "projectile_speed", launcher)].Value, Is.EqualTo("750/s"));
        Assert.That(view.Rows[Find(view, "projectile_max_lifetime", launcher)].Value, Is.EqualTo("3000 ms"));
        Assert.That(view.Tooltip(Find(view, "projectile_mobility", guided, "Turn rate")), Does.Contain("Base   90°/s")
            .And.Contain("Orange Stardust").And.Contain("+3%").And.Contain("Total   92.7°/s"));
        Assert.That(view.Tooltip(Find(view, "projectile_mobility", guided, "Lock break angle")), Does.Contain("Base   60°")
            .And.Contain("Orange Stardust").And.Contain("+3%").And.Contain("Total   61.8°"));
        Assert.That(view.Tooltip(Find(view, "projectile_speed", guided)), Does.Not.Contain("Orange Stardust"));
        Assert.That(view.Tooltip(Find(view, "projectile_mobility", launcher, "Turn rate")), Does.Not.Contain("Orange Stardust"));
        Assert.That(view.Tooltip(Find(view, "blast_radius", launcher)), Does.Contain("Base   100")
            .And.Contain("Pale-Cyan Shard").And.Contain("+5").And.Contain("Total   105"));
        Assert.That(ItemDisplayFormatter.Create(launcher).Tooltip, Does.Contain("Blast radius: 105"));
    }

    [Test]
    public void PlasmaDisplaysUpgradedAndTemporaryShieldDamageSeparatelyFromHullDamage()
    {
        var ship = Data.Ships.GetById("fighter");
        var slots = new ItemEntity?[EquipmentSlotDefinition.Defaults.Count];
        var plasma = slots[Slot("weapon_1")] = Upgraded("plasma_mk2", "pale_cyan_shard", "shield_damage_flat");
        var snapshot = new EquipmentSnapshot(1, slots);
        using var runtime = CreateRuntime(ship, snapshot);
        var effect = new SupportedBehaviour(Data.Behaviours.GetById("shieldCapacityBoost"), 30)
            { Modifiers = [new(ShipStat.WeaponShieldDamage, StatModifierOperation.Flat, 5)] };
        Assert.That(runtime.ApplyBehaviour(effect, 0, 1, out _), Is.True);
        var view = new ShipStatOverview();
        view.Refresh(ship, runtime, snapshot, default);
        Assert.That(ItemDisplayFormatter.Create(plasma).Tooltip, Does.Contain("Shield damage: 127%").And.Contain("Hull damage: 75%"));
        var shield = Find(view, "shield_damage", plasma);
        Assert.That(view.Tooltip(shield), Does.Contain("Base   125%").And.Contain("Pale-Cyan Shard")
            .And.Contain("+2%").And.Contain("+5%").And.Contain("Total   132%"));
        Assert.That(view.Rows[Find(view, "hull_damage", plasma)].Value, Is.EqualTo("75%"));
        Assert.That(view.Rows[Find(view, "range", plasma)].Value, Is.EqualTo("800"));
        Assert.That(view.Rows[Find(view, "dps", plasma)].Value, Is.EqualTo("95"));
    }

    [Test]
    public void RadarShowsZeroWithoutScannerAndRangeWithScanner()
    {
        var ship = Data.Ships.GetById("fighter");
        var slots = new ItemEntity?[EquipmentSlotDefinition.Defaults.Count];
        var snapshot = new EquipmentSnapshot(1, slots);
        using var runtime = CreateRuntime(ship, snapshot);
        var view = new ShipStatOverview();
        view.Refresh(ship, runtime, snapshot, default);
        var radar = Find(view, "radar_range");
        Assert.That(view.Rows[radar].Available, Is.True);
        Assert.That(view.Rows[radar].Value, Is.EqualTo("0"));
        Assert.That(view.Tooltip(radar), Does.Contain("No radar equipped").And.Contain("Total   0"));
        slots[Slot("radar_scanner")] = new(ItemEntityId.Create(), Data.Items.GetById("basic_radar_scanner"), 1);
        snapshot = new EquipmentSnapshot(2, slots);
        using var equipped = CreateRuntime(ship, snapshot);
        view.Refresh(ship, equipped, snapshot, default);
        Assert.That(view.Rows[radar].Value, Is.EqualTo("3850"));
        Assert.That(view.Tooltip(radar), Does.Contain("Basic Radar Scanner").And.Contain("Total   3850"));
        Assert.That(view.Tooltip(Find(view, "energy_consumption")), Does.Contain("Basic Radar Scanner   15/s"));
    }

    [Test]
    public void ConsumptionIncludesEachItemAndCountsOnlyAcceptedShotsOnceAcrossGroups()
    {
        var ship = Data.Ships.GetById("fighter");
        var slots = new ItemEntity?[EquipmentSlotDefinition.Defaults.Count];
        slots[Slot("reactor")] = new(ItemEntityId.Create(), Data.Items.GetById("fusion_reactor"), 1);
        var laser = slots[Slot("weapon_1")] = Upgraded("laser_mk3", "yellow_stardust", "energy_consumption_decreased");
        var slower = (WeaponItemDefinition)Data.Items.GetById("laser_mk1");
        var other = slots[Slot("weapon_2")] = new ItemEntity(ItemEntityId.Create(), slower with { AttackSpeed = 5 }, 1);
        var snapshot = new EquipmentSnapshot(1, slots, new WeaponGroupConfiguration([
            new(Slot("weapon_1"), laser.Id, true, true), new(Slot("weapon_2"), other.Id, false, true)
        ]));
        using var runtime = CreateRuntime(ship, snapshot);
        var view = new ShipStatOverview();
        var input = new ShipInputState { FireMask = 3, WeaponRevision = 1 };
        view.Refresh(ship, runtime, snapshot, input);
        var index = Find(view, "energy_consumption");
        Assert.That(view.Rows[index].Value, Is.EqualTo("48.65/s"));
        var tooltip = view.Tooltip(index);
        Assert.That(tooltip, Does.Contain("Passive draw   48.65/s").And.Contain("base 50/s")
            .And.Contain("Fusion Reactor   0/s").And.Contain("Medium weapon · Laser Mk3   45 → 43.65/s (+10/s paired, +14/s solo)")
            .And.Contain("Light weapon · Laser Mk1   5/s (+10/s secondary)")
            .And.Contain("Yellow Stardust").And.Contain("-3%"));
        Assert.That(tooltip, Does.Contain("Primary   62.65/s").And.Contain("Secondary   68.65/s").And.Contain("Both groups   68.65/s"));
        Assert.That(view.Rows[Find(view, "weapon_damage", laser)].Value, Is.EqualTo("11"));
        Assert.That(view.Tooltip(Find(view, "dps", laser)), Does.Contain("Matching Laser pair   +10%").And.Contain("Total   55"));
        Assert.That(laser.WeaponRuntimeState!.TryAccept(0, 7, true), Is.True);
        Assert.That(view.Refresh(ship, runtime, snapshot, input with { FireMask = 1 }), Is.True);
        Assert.That(view.Rows[index].Value, Is.EqualTo("62.65/s"));
        Assert.That(view.Tooltip(index), Does.Contain("Firing (estimated)   +14/s"));
        Assert.That(other.WeaponRuntimeState!.TryAccept(0, 5, true), Is.True);
        view.Refresh(ship, runtime, snapshot, input);
        Assert.That(view.Rows[index].Value, Is.EqualTo("68.65/s"));
        view.Refresh(ship, runtime, snapshot, input with { FireMask = 1 });
        Assert.That(view.Rows[index].Value, Is.EqualTo("62.65/s"));
        view.Refresh(ship, runtime, snapshot, input with { FireMask = 0 });
        Assert.That(view.Rows[index].Value, Is.EqualTo("48.65/s"));
        view.Refresh(ship, runtime, snapshot, input with { WeaponRevision = 0 });
        Assert.That(view.Rows[index].Value, Is.EqualTo("48.65/s"));
        runtime.Expire(20);
        view.Refresh(ship, runtime, snapshot, input);
        Assert.That(view.Rows[index].Value, Is.EqualTo("48.65/s"));
        var effect = new SupportedBehaviour(Data.Behaviours.GetById("shieldCapacityBoost"), 30)
        {
            Modifiers = [new(ShipStat.EnergyConsumption, StatModifierOperation.Flat, 2),
                new(ShipStat.WeaponAttackSpeed, StatModifierOperation.Increased, .5)]
        };
        Assert.That(runtime.ApplyBehaviour(effect, 20, 1, out _), Is.True);
        Assert.That(view.Refresh(ship, runtime, snapshot, default), Is.True);
        Assert.That(view.Rows[index].Value, Is.EqualTo("50.65/s"));
        Assert.That(view.Tooltip(index), Does.Contain("Buffs / Debuffs").And.Contain("+2/s").And.Contain("Primary   71.65/s"));
    }

    [Test]
    public void UnchangedFramesAllocateNothingAndLiveConsumptionTracksToolsBoostAndDocking()
    {
        var ship = Data.Ships.GetById("fighter");
        var slots = new ItemEntity?[EquipmentSlotDefinition.Defaults.Count];
        var engine = (EngineItemDefinition)Data.Items.GetById("ion_thruster");
        slots[Slot("engine")] = new(ItemEntityId.Create(), engine with { EnergyConsumption = 16, AfterBurnerEnergyConsumption = 4 }, 1);
        var snapshot = new EquipmentSnapshot(1, slots);
        using var runtime = CreateRuntime(ship, snapshot);
        var view = new ShipStatOverview();
        view.Refresh(ship, runtime, snapshot, default);
        var current = Find(view, "energy_consumption");
        Assert.That(view.Rows[current].Value, Is.EqualTo("16/s"));
        Assert.That(view.Tooltip(current), Does.Contain("Idle   16/s").And.Contain("Afterburner   20/s")
            .And.Contain("Ion Thruster   16/s (+4/s boosting)"));
        Assert.That(view.Rows[Find(view, "shield")].Available, Is.False);
        Assert.That(view.Rows[Find(view, "shield_recovery_per_second")].Available, Is.False);
        Assert.That(view.Refresh(ship, runtime, snapshot, default), Is.False);
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 1000; i++) view.Refresh(ship, runtime, snapshot, default);
        var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.That(bytes, Is.Zero);
        runtime.SetAfterburner(true);
        runtime.SetTools(true, false, 12);
        Assert.That(view.Refresh(ship, runtime, snapshot, default), Is.True);
        Assert.That(view.Rows[current].Value, Is.EqualTo("32/s"));
        Assert.That(view.Tooltip(current), Does.Contain("Active tools   +12/s").And.Contain("Afterburner   +4/s"));
        runtime.SetStationDocking(true, true, null);
        Assert.That(view.Refresh(ship, runtime, snapshot, default), Is.True);
        Assert.That(view.Rows[current].Value, Is.EqualTo("0/s"));
        Assert.That(view.Tooltip(current), Does.Contain("0/s (docked)"));
    }

    private static ShipRuntime CreateRuntime(ShipDefinition ship, EquipmentSnapshot snapshot)
    {
        var runtime = new ShipRuntime(ship);
        var inputs = EquipmentStatCalculator.Calculate(ship.StatModifiers, ship.Mass, snapshot, EquipmentSlotDefinition.Defaults);
        runtime.ApplyConfiguration(inputs with { HealthCapacity = ship.Health }, InstalledShipConfiguration.FromEquipment(snapshot.Slots));
        runtime.InitializeResources();
        return runtime;
    }

    private static ItemEntity Upgraded(string item, string ingredientId, string modifierId)
    {
        var ingredient = (IngredientItemDefinition)Data.Items.GetById(ingredientId);
        var quality = ingredient is ShardItemDefinition ? Data.ShardQualities.GetById("fractured") : Data.StardustQualities.GetById("impure");
        var upgrade = new AppliedIngredient(ingredient, quality, [Data.Modifiers.GetById(modifierId)]);
        Assert.That(ItemEntity.TryCreate(ItemEntityId.Create(), Data.Items.GetById(item), 1, null, [upgrade], out var entity), Is.True);
        return entity!;
    }

    private static int Slot(string key)
    {
        for (var i = 0; i < EquipmentSlotDefinition.Defaults.Count; i++)
            if (EquipmentSlotDefinition.Defaults[i].Key == key) return i;
        throw new AssertionException(key);
    }

    private static int Find(ShipStatOverview view, string id, ItemEntity? item = null, string? label = null)
    {
        for (var i = 0; i < view.Rows.Count; i++)
            if (view.Rows[i].Id == id && ReferenceEquals(view.Rows[i].Item, item) &&
                (label == null || view.Rows[i].Label == label)) return i;
        throw new AssertionException(id);
    }
}
