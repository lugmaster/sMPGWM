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
        { Mass = 0, CategoryId = "engine", ItemKind = "engine", Speed = 0, AfterBurnerSpeed = 0, RotationSpeed = 0,
            Acceleration = 0, AfterBurnerAcceleration = 0, EnergyConsumption = 10, AfterBurnerEnergyConsumption = 0 }, 1);

    private static ItemEntity Generator() => new(ItemEntityId.FromNetwork(2),
        new ShieldGeneratorItemDefinition("shield", "Shield", "shield_generator", "", false, 1, null!)
        { Mass = 0, CategoryId = "shield_generator", ItemKind = "shield_generator", ShieldCapacity = 100, ShieldRegenerationPerSecond = 100,
            ShieldRecoveryPerSecond = 200, EnergyPerShieldPoint = 0,
            DownTime = 1000, EnergyConsumption = 0 }, 1);

    private static void Install(ShipRuntime ship, ItemEntity?[] equipment)
    {
        var slots = new[] { new EquipmentSlotDefinition("engine", "Engine", "engine"),
            new EquipmentSlotDefinition("shield", "Shield", "shield_generator") };
        ship.ApplyConfiguration(EquipmentStatCalculator.Calculate(new(), 1, equipment, slots),
            InstalledShipConfiguration.FromEquipment(equipment));
    }

    [Test]
    public void StrippingALoadoutClearsHardwareCapabilitiesAndBatteryIdentity()
    {
        var items = GameplayTestData.Load().Items;
        string[] ids = ["ion_thruster", "steel_hull", "electromagnetic_deflector", "neutron_reactor", "lithium_graphite_battery"];
        var slots = new EquipmentSlotDefinition[ids.Length];
        var equipment = new ItemEntity?[ids.Length];
        for (var index = 0; index < ids.Length; index++)
        {
            var definition = items.GetById(ids[index]);
            var kind = definition.ItemKind;
            slots[index] = new EquipmentSlotDefinition(kind, kind, kind);
            equipment[index] = new ItemEntity(ItemEntityId.FromNetwork(index + 1), definition, 1);
        }

        using var ship = new ShipRuntime();
        Apply();
        var installed = ship.InstalledShipConfiguration;
        Assert.That(installed.HasEngine && installed.HasHull && installed.HasShieldGenerator, Is.True);
        Assert.That(installed.HasReactor && installed.HasBattery, Is.True);
        Assert.That(installed.BatteryIdentity, Is.EqualTo(5UL));
        equipment[4] = null;
        Apply();
        Assert.That(ship.InstalledShipConfiguration, Is.EqualTo(installed with { HasBattery = false, BatteryIdentity = 0 }));
        Array.Clear(equipment);
        Apply();

        void Apply() => ship.ApplyConfiguration(EquipmentStatCalculator.Calculate(new(), 10, equipment, slots),
            InstalledShipConfiguration.FromEquipment(equipment));

        Assert.That(ship.InstalledShipConfiguration, Is.EqualTo(default(InstalledShipConfiguration)));
        Assert.That(ship.ResolvedShipStats.Mass, Is.EqualTo(10));
        Assert.That(ship.PoweredSystemsAvailable, Is.True);
        Assert.That(ship.MovementAvailable, Is.False);
        Assert.That(ship.WeaponsAvailable, Is.True);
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
        Assert.That(ship.Shield.Current, Is.Zero);
        ship.ApplyTestStats(ship.BaseStats with { EnergyProduction = 1 }, 0);
        ship.AdvanceResources(deadline + 1);
        Assert.That(ship.Shield.Current, Is.GreaterThan(0));
    }

    [Test]
    public void RemovingHardwareDoesNotRemoveOwnedModifiersOrEffectDeadlines()
    {
        using var abilities = new AbilityRuntime(GameplayTestData.Load());
        using var ship = new ShipRuntime();
        Install(ship, [null, Generator()]);
        ship.InitializeResources();
        Assert.That(abilities.Execute(ship, abilities.GameplayCatalogues.Effects.GetById("shieldCapacityBoost"),
            1, abilities.NextIdentity(), null, 0), Is.EqualTo(AbilityActivationResult.Accepted));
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
}
