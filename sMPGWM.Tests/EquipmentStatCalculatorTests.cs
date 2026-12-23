using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.StatSystem;
using sMPGWM.Scripts.UtilitySystem.UiComponents;

namespace sMPGWM.Tests;

public sealed class EquipmentStatCalculatorTests
{
    [Test]
    public void SensorsContributeMassAndContinuousDemandWithoutAfterburnerSurcharge()
    {
        var sensor = new RadarScannerItemDefinition("sensor", "Radar Scanner", "radar_scanner", "", false, 1, null!)
        { CategoryId = "radar_scanner", ItemKind = "radar_scanner", Range = 2500, EnergyConsumption = 50, Mass = 20 };
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = sensor with { Range = double.NaN });
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = sensor with { Range = -1 });
        var slots = new[] { new EquipmentSlotDefinition("radar_scanner", "Radar Scanner", "radar_scanner") };
        var equipment = new ItemEntity?[] { new(ItemEntityId.FromNetwork(1), sensor, 1) };
        var stats = EquipmentStatCalculator.Calculate(new(), 10, equipment, slots);
        Assert.That(stats.Mass, Is.EqualTo(30));
        Assert.That(stats.EnergyConsumption, Is.EqualTo(50));
        Assert.That(stats.GetEnergyConsumption(true), Is.EqualTo(50));
        equipment[0] = null;
        stats = EquipmentStatCalculator.Calculate(new(), 10, equipment, slots);
        Assert.That(stats.EnergyConsumption, Is.Zero);
        Assert.That(stats.Mass, Is.EqualTo(10));
    }

    [Test]
    public void InstalledComponentsReceiveModifiersAndWeaponsContributeOnlyMassAndDemand()
    {
        var engine = new EngineItemDefinition("engine", "engine", "engine", "", false, 1, new IconDefinition { IconTexture = null! })
        {
            CategoryId = "engine", ItemKind = "engine", Speed = 200, Mass = 2, EnergyConsumption = 3, AfterBurnerEnergyConsumption = 9.5,
            AfterBurnerSpeed = 0, RotationSpeed = 0, Acceleration = 0, AfterBurnerAcceleration = 0
        };
        var weapon = new WeaponItemDefinition("weapon", "weapon", "light_weapon", "", false, 1, new IconDefinition { IconTexture = null! })
        {
            CategoryId = "light_weapon", ItemKind = "light_weapon", Mass = 4, EnergyConsumption = 5, Archetype = "SMG", Targets = TargetCategories.Enemy,
            DeliveryType = WeaponDeliveryType.HitScan, Presentation = GameplayTestData.LoadPresentations().Weapon("smg_standard"),
            DamageSource = "kinetic",
            AllowArmorPenetrationModifiers = true,
            Damage = 1, AttackSpeed = 1, Range = 800, Supply = new AmmunitionSupplyDefinition(60, 1500)
        };
        var slots = new[] { new EquipmentSlotDefinition("engine", "engine", "engine"), new EquipmentSlotDefinition("weapon", "weapon", "light_weapon") };
        var equipment = new EquipmentSnapshot(1, new ItemEntity?[] { new(ItemEntityId.FromNetwork(1), engine, 1), new(ItemEntityId.FromNetwork(2), weapon, 1) });
        var modifiers = new ShipStatModifiersDefinition { Speed = 50, ShieldCapacity = 100, EnergyProduction = 100, EnergyStorage = 100, Armor = 100 };
        var stats = EquipmentStatCalculator.Calculate(modifiers, 10, equipment, slots);
        Assert.That(stats.AfterBurnerEnergyConsumption, Is.EqualTo(9.5));
        Assert.That(stats.GetEnergyConsumption(true), Is.EqualTo(17.5));
        Assert.That(stats.GetEnergyConsumption(false), Is.EqualTo(8));
        Assert.That(stats.Speed, Is.EqualTo(250));
        Assert.That(stats.Mass, Is.EqualTo(16));
        Assert.That(stats.EnergyConsumption, Is.EqualTo(8));
        Assert.That(stats.ShieldCapacity, Is.Zero);
        Assert.That(stats.EnergyProduction, Is.Zero);
        Assert.That(stats.EnergyStorage, Is.Zero);
        Assert.That(stats.Armor, Is.Zero);
        Assert.That(StatValueCalculator.Calculate(200, 50, .2), Is.EqualTo(300));
        var missingEngine = new EquipmentSnapshot(2, new ItemEntity?[] { null, new(ItemEntityId.FromNetwork(2), weapon, 1) });
        var bare = EquipmentStatCalculator.Calculate(modifiers, 10, missingEngine, slots);
        Assert.That(bare.AfterBurnerEnergyConsumption, Is.Zero);
        Assert.That(bare.GetEnergyConsumption(true), Is.EqualTo(5));
        Assert.That(bare.Speed, Is.Zero);
        Assert.That(bare.Mass, Is.EqualTo(14));
    }

    [Test]
    public void EquipmentExplanationsRetainItemIdentityWithoutApplyingContributionsTwice()
    {
        var engine = new EngineItemDefinition("engine", "Engine", "engine", "", false, 1, null!)
        { CategoryId = "engine", ItemKind = "engine", Speed = 200, AfterBurnerSpeed = 0, RotationSpeed = 0,
            Acceleration = 0, AfterBurnerAcceleration = 0, EnergyConsumption = 3, AfterBurnerEnergyConsumption = 2, Mass = 2 };
        var equipment = new ItemEntity?[] { new(ItemEntityId.FromNetwork(42), engine, 1) };
        var slots = new[] { new EquipmentSlotDefinition("engine", "Engine", "engine") };
        var stats = new StatsController();
        var modifiers = new ShipStatModifiersDefinition { Speed = 50 };
        var baseline = EquipmentStatCalculator.Calculate(modifiers, 10, equipment, slots);
        var before = GC.GetAllocatedBytesForCurrentThread();
        var recalculated = EquipmentStatCalculator.Calculate(modifiers, 10, equipment, slots);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.That(allocated, Is.Zero);
        Assert.That(recalculated, Is.EqualTo(baseline));
        stats.SetBaseStats(baseline, InstalledShipConfiguration.FromEquipment(equipment));
        stats.SetEquipmentContributions(EquipmentStatCalculator.CaptureContributions(equipment));
        var explanation = stats.Explain(ShipStat.Speed);
        Assert.That(explanation.EquipmentContributions, Has.Count.EqualTo(1));
        Assert.That(explanation.EquipmentContributions[0].ItemIdentity, Is.EqualTo(42));
        Assert.That(explanation.EquipmentContributions[0].DefinitionId, Is.EqualTo("engine"));
        Assert.That(explanation.EquipmentContributions[0].Value, Is.EqualTo(200));
        Assert.That(explanation.EffectiveValue, Is.EqualTo(250));
        var boost = stats.Explain(ShipStat.AfterBurnerEnergyConsumption);
        Assert.That(boost.EquipmentContributions[0].Value, Is.EqualTo(2));
        Assert.That(boost.EffectiveValue, Is.EqualTo(2));
    }

    [Test]
    public void InvalidRegenerationAndOverflowAreRejected()
    {
        var shield = new ShieldGeneratorItemDefinition("shield", "shield", "shield_generator", "", false, 1, new IconDefinition { IconTexture = null! })
        {
            CategoryId = "shield_generator", ItemKind = "shield_generator", Mass = 0, ShieldCapacity = 100, ShieldRegenerationPerSecond = 100,
            ShieldRecoveryPerSecond = 175, EnergyPerShieldPoint = 1,
            DownTime = 0, EnergyConsumption = 0
        };
        var slots = new[] { new EquipmentSlotDefinition("shield", "shield", "shield_generator") };
        var equipment = new EquipmentSnapshot(1, new ItemEntity?[] { new(ItemEntityId.FromNetwork(1), shield, 1) });
        Assert.Throws<ArgumentException>(() => EquipmentStatCalculator.Calculate(new ShipStatModifiersDefinition { ShieldRegenerationPerSecond = -1000 }, 1, equipment, slots));
        Assert.Throws<ArgumentException>(() => EquipmentStatCalculator.Calculate(new ShipStatModifiersDefinition { ShieldRecoveryPerSecond = -175 }, 1, equipment, slots));
        Assert.Throws<InvalidOperationException>(() => StatValueCalculator.Calculate(double.MaxValue, double.MaxValue, 0));
        Assert.Throws<InvalidOperationException>(() => StatValueCalculator.Calculate(100, 0, double.MaxValue));
        var stats = EquipmentStatCalculator.Calculate(new() { ShieldRecoveryPerSecond = 5 }, 1, equipment, slots);
        Assert.That(stats.ShieldRecoveryPerSecond, Is.EqualTo(180));
        Assert.That((stats with { ShieldRecoveryPerSecond = double.PositiveInfinity }).IsValid, Is.False);
        Assert.That((stats with { ShieldRegenerationPerSecond = double.MaxValue, EnergyPerShieldPoint = 2 }).IsValid, Is.False);
    }
}
