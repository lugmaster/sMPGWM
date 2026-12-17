using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.StatSystem;

namespace sMPGWM.Tests;

public sealed class HightechStatTests
{
    private static readonly EquipmentSlotDefinition[] Slots =
    [
        new("hull", "Hull", "hull"), new("reactor", "Reactor", "reactor"), new("battery", "Battery", "battery"),
        new("hightech_slot_1", "High-tech 1", "hightech_slot"), new("hightech_slot_2", "High-tech 2", "hightech_slot")
    ];

    [Test]
    public void ModuleBonusesRequireHardwareAndTakeEffectWithoutRefillingTheBattery()
    {
        var items = GameplayTestData.Load().Items;
        var equipment = new ItemEntity?[Slots.Length];
        using var ship = new ShipRuntime();
        void Set(int slot, string id)
        {
            equipment[slot] = new(ItemEntityId.FromNetwork(slot + 1), items.GetById(id), 1);
            ship.ApplyConfiguration(EquipmentStatCalculator.Calculate(new(), 10, equipment, Slots),
                InstalledShipConfiguration.FromEquipment(equipment));
        }

        Set(3, "armore_reinforcement");
        Assert.That(ship.ResolvedShipStats.Mass, Is.EqualTo(100));
        Assert.That(ship.EnergyConsumption, Is.Zero);
        Set(4, "energy_balancer");
        Assert.That(ship.EnergyConsumption, Is.EqualTo(5));
        Assert.That(ship.ResolvedShipStats.Armor, Is.Zero);
        Assert.That(ship.ResolvedShipStats.EnergyProduction, Is.Zero);
        Assert.That(ship.Energy.Capacity, Is.Zero);
        Set(4, "psyionic_amplifier");
        Set(0, "iron_hull");
        Set(1, "neutron_reactor");
        Set(2, "lithium_graphite_battery");
        ship.InitializeResources();
        ship.AdvanceResources(1);
        var before = ship.Energy.Current;
        Assert.That(before, Is.Positive);
        Assert.That(ship.ResolvedShipStats.Armor, Is.EqualTo((10 + 5) * 1.2));
        Assert.That(ship.Energy.Capacity, Is.EqualTo(100));
        Assert.That(ship.ResolvedShipStats.EnergyProduction, Is.EqualTo(225));
        Set(4, "energy_balancer");
        Assert.That(ship.Energy.Current, Is.EqualTo(before));
        Assert.That(ship.Energy.Capacity, Is.EqualTo(132).Within(1e-8));
        Assert.That(ship.ResolvedShipStats.EnergyProduction, Is.EqualTo(258.5).Within(1e-8));
        Assert.That(ship.EnergyConsumption, Is.EqualTo(30));
        Assert.That(ship.ResolvedShipStats.Mass, Is.EqualTo(240));
        for (var tick = 2; tick < 60; tick++) ship.AdvanceResources(tick);
        Assert.That(ship.Energy.Current, Is.GreaterThan(100));
        Set(4, "heavy_weapon_upgrade");
        Assert.That(ship.Energy.Current, Is.EqualTo(100));
        Assert.That(ship.EnergyConsumption, Is.EqualTo(33));
    }
}
