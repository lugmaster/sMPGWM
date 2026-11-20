using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.StatSystem;

namespace sMPGWM.Tests;

public sealed class ShipEquipmentLifecycleTests
{
    private static ItemEntity Engine() => new(ItemEntityId.FromNetwork(1),
        new EngineItemDefinition("engine", "Engine", "engine", "", false, 1, null!)
        { Mass = 0, CategoryId = "engine", Speed = 0, AfterBurnerSpeed = 0, RotationSpeed = 0,
            Acceleration = 0, AfterBurnerAcceleration = 0, EnergyConsumption = 10 }, 1);

    private static ItemEntity Generator() => new(ItemEntityId.FromNetwork(2),
        new ShieldGeneratorItemDefinition("shield", "Shield", "shield_generator", "", false, 1, null!)
        { Mass = 0, CategoryId = "shield_generator", ShieldCapacity = 100, RechargeTime = 1000,
            DownTime = 1000, EnergyConsumption = 0 }, 1);

    private static void Install(ShipRuntime ship, ItemEntity?[] equipment)
    {
        var slots = new[] { new EquipmentSlotDefinition("engine", "Engine", "engine"),
            new EquipmentSlotDefinition("shield", "Shield", "shield_generator") };
        ship.ApplyConfiguration(EquipmentStatCalculator.Calculate(new(), 1, equipment, slots),
            InstalledShipConfiguration.FromEquipment(equipment));
    }

    [TestCase("engine")]
    [TestCase("hull")]
    [TestCase("shield_generator")]
    [TestCase("reactor")]
    [TestCase("battery")]
    [TestCase("weapon_fixture")]
    public void InstalledEquipmentDeterminesCapabilitiesAndRemovalReturnsToBareShip(string category)
    {
        var definitionId = category switch
        {
            "engine" => "ion_thruster",
            "hull" => "iron_hull",
            "shield_generator" => "electromagnetic_deflector",
            "reactor" => "neutron_reactor",
            "battery" => "lithium_graphite_battery",
            "weapon_fixture" => "basic_weapon_fixture",
            _ => throw new ArgumentOutOfRangeException(nameof(category))
        };
        var definition = GameplayTestData.Load().Items.GetById(definitionId);
        Assert.That(definition.CategoryId, Is.EqualTo(category));
        var item = new ItemEntity(ItemEntityId.FromNetwork(42), definition, 1);
        var slots = new[] { new EquipmentSlotDefinition(category, category, category) };
        var equipment = new ItemEntity?[] { item };
        using var ship = new ShipRuntime();
        ship.ApplyConfiguration(EquipmentStatCalculator.Calculate(new(), 10, equipment, slots),
            InstalledShipConfiguration.FromEquipment(equipment));
        var installed = ship.InstalledShipConfiguration;
        Assert.That(installed.HasEngine, Is.EqualTo(category == "engine"));
        Assert.That(installed.HasHull, Is.EqualTo(category == "hull"));
        Assert.That(installed.HasShieldGenerator, Is.EqualTo(category == "shield_generator"));
        Assert.That(installed.HasReactor, Is.EqualTo(category == "reactor"));
        Assert.That(installed.HasBattery, Is.EqualTo(category == "battery"));
        Assert.That(installed.HasWeaponFixture, Is.EqualTo(category == "weapon_fixture"));
        Assert.That(installed.BatteryIdentity, Is.EqualTo(category == "battery" ? 42UL : 0UL));
        equipment[0] = null;
        ship.ApplyConfiguration(EquipmentStatCalculator.Calculate(new(), 10, equipment, slots),
            InstalledShipConfiguration.FromEquipment(equipment));
        Assert.That(ship.InstalledShipConfiguration, Is.EqualTo(default(InstalledShipConfiguration)));
        Assert.That(ship.ResolvedShipStats.Mass, Is.EqualTo(10));
        Assert.That(ship.PoweredSystemsAvailable, Is.True);
        Assert.That(ship.MovementAvailable, Is.False);
        Assert.That(ship.WeaponsAvailable, Is.False);
    }

    [Test]
    public void ZeroValuedInstalledEngineExistsWhilePowerIsDepleted()
    {
        using var ship = new ShipRuntime();
        Install(ship, [Engine(), null]);
        ship.InitializeResources();
        Assert.That(ship.InstalledShipConfiguration.HasEngine, Is.True);
        Assert.That(ship.ResolvedShipStats.Speed, Is.Zero);
        Assert.That(ship.EnergyDepleted, Is.True);
        Assert.That(ship.MovementAvailable, Is.False);
        ship.SetAfterburner(true);
        Assert.That(ship.AfterburnerActive, Is.True);
        Install(ship, [null, null]);
        Assert.That(ship.InstalledShipConfiguration.HasEngine, Is.False);
        Assert.That(ship.AfterburnerActive, Is.False);
    }

    [Test]
    public void GeneratorRemovalClampsChargeAndReinstallationRetainsDowntime()
    {
        using var ship = new ShipRuntime();
        Install(ship, [null, Generator()]);
        ship.InitializeResources();
        ship.SetShieldCurrent(0);
        var deadline = ship.ShieldDowntimeDeadline;
        Install(ship, [null, null]);
        Assert.That(ship.InstalledShipConfiguration.HasShieldGenerator, Is.False);
        Install(ship, [null, Generator()]);
        Assert.That(ship.InstalledShipConfiguration.HasShieldGenerator, Is.True);
        Assert.That(ship.Shield.Current, Is.Zero);
        Assert.That(ship.ShieldDowntimeDeadline, Is.EqualTo(deadline));
        ship.AdvanceResources(deadline - 1);
        Assert.That(ship.Shield.Current, Is.Zero);
        ship.AdvanceResources(deadline);
        Assert.That(ship.Shield.Current, Is.GreaterThan(0));
    }

    [Test]
    public void RemovingHardwareDoesNotRemoveOwnedModifiersOrEffectDeadlines()
    {
        using var abilities = new AbilityRuntime(GameplayTestData.Load());
        using var ship = new ShipRuntime();
        Install(ship, [null, Generator()]);
        ship.InitializeResources();
        ship.AbilityGrants.SetSource("player", new[] { "shieldCapacityBoost" });
        Assert.That(abilities.Activate("shieldCapacityBoost", new(ship, ship, 0), 1), Is.EqualTo(AbilityActivationResult.Accepted));
        var deadline = ship.ActiveBehaviours[0].Deadline;
        Install(ship, [null, null]);
        Assert.That(ship.Shield.Capacity, Is.Zero);
        Assert.That(ship.ActiveBehaviours, Has.Count.EqualTo(1));
        Assert.That(ship.AbilityAdmissionAvailable, Is.True);
        Install(ship, [null, Generator()]);
        Assert.That(ship.Shield.Capacity, Is.EqualTo(150));
        ship.CommitConfiguration(deadline);
        Assert.That(ship.ActiveBehaviours, Is.Empty);
        Assert.That(ship.Shield.Capacity, Is.EqualTo(100));
        Assert.That(ship.AbilityGrants.Contains("shieldCapacityBoost"), Is.True);
    }

    [Test]
    public void InvalidConfigurationAndRepeatedInstallationDoNotPublish()
    {
        using var ship = new ShipRuntime();
        Install(ship, [null, Generator()]);
        var revision = ship.Revision;
        var notifications = 0;
        ship.Changed += () => notifications++;
        Install(ship, [null, Generator()]);
        Assert.Throws<ArgumentException>(() => ship.ApplyConfiguration(ship.BaseStats, default));
        Assert.That(ship.Revision, Is.EqualTo(revision));
        Assert.That(notifications, Is.Zero);
        ship.Dispose();
        ship.Dispose();
        Assert.That(ship.AdvanceResources(3), Is.False);
        Assert.That(ship.Expire(3), Is.False);
    }

    [Test]
    public void FixtureProvidesCapabilityWithoutMountedWeapons()
    {
        var fixture = new ItemEntity(ItemEntityId.FromNetwork(3),
            new WeaponFixtureItemDefinition("fixture", "Fixture", "weapon_fixture", "", false, 1, null!)
            { Mass = 0, CategoryId = "weapon_fixture", WeaponSlots = 3 }, 1);
        var configuration = InstalledShipConfiguration.FromEquipment(new ItemEntity?[] { fixture });
        Assert.That(configuration.HasWeaponFixture, Is.True);
        Assert.That(configuration.WeaponCapacity, Is.EqualTo(3));
        Assert.That(InstalledShipConfiguration.FromEquipment(Array.Empty<ItemEntity?>()).HasWeaponFixture, Is.False);
    }
}
