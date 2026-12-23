using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.UiSystem.Items;
using sMPGWM.Scripts.UiSystem.OverlayMenuSystem.InventoryMenu;
using sMPGWM.Scripts.UtilitySystem.UiComponents;

namespace sMPGWM.Tests.UiSystem;

[TestFixture]
public class ItemDisplayTests
{
    [Test]
    public void QuantityTruncatesAcrossSuffixBoundariesAndRejectsNegativeValues()
    {
        (long Quantity, string Text)[] cases =
        [
            (0, "0"), (999, "999"), (1000, "1K"), (1199, "1.1K"), (1200, "1.2K"),
            (999999, "999.9K"), (1000000, "1M"), (int.MaxValue, "2.1B"),
            (1000000000000, "1T"), (1000000000000000, "1Q"), (long.MaxValue, "9.2E")
        ];
        foreach (var (quantity, text) in cases)
            Assert.That(IconDisplayData.FormatQuantity(quantity), Is.EqualTo(text), $"Quantity {quantity}");
        Assert.Throws<ArgumentOutOfRangeException>(() => IconDisplayData.FormatQuantity(-1));
    }

    [Test]
    public void EngineTooltipShowsPassiveAndAdditionalAfterburnerDemand()
    {
        var engine = GameplayTestData.Load().Items.GetById("ion_thruster");
        var display = ItemDisplayFormatter.Create(new ItemEntity(ItemEntityId.FromNetwork(1), engine, 1));
        Assert.That(display.Tooltip.Split('\n'), Does.Contain("Passive energy: 110 /s").And.Contain("Extra afterburner energy: 25 /s"));
    }

    [Test]
    public void WeaponTooltipsShowOnlyTheirTypedSupplyFields()
    {
        var definitions = GameplayTestData.Load().Items;
        var ammunition = ItemDisplayFormatter.Create(new ItemEntity(ItemEntityId.FromNetwork(1), definitions.GetById("vulcan_mk1"), 1));
        var energy = ItemDisplayFormatter.Create(new ItemEntity(ItemEntityId.FromNetwork(2), definitions.GetById("laser_mk1"), 1));
        var ammunitionLines = ammunition.Tooltip.Split('\n');
        var energyLines = energy.Tooltip.Split('\n');

        Assert.That(ammunition.Tooltip, Does.Contain("\n" + definitions.GetById("vulcan_mk1").Description + "\n"));
        Assert.That(energy.Tooltip, Does.Contain("\n" + definitions.GetById("laser_mk1").Description + "\n"));

        Assert.That(ammunitionLines, Does.Contain("Mass: 3").And.Contain("Supply: Ammunition")
            .And.Contain("AmmoCapacity: 80").And.Contain("ReloadDuration: 1500 ms")
            .And.Contain("Damage: 2.8").And.Contain("SpreadDegrees: 0 degrees")
            .And.Contain("EnergyConsumption: 5 /s").And.Contain("Range: 655")
            .And.Contain("Matching set damage bonus: 10%"));
        Assert.That(ammunition.Tooltip, Does.Not.Contain("EnergyPerShot:"));
        Assert.That(ammunitionLines, Does.Contain("Targets: Allied, Neutral, Enemy"));
        Assert.That(ammunition.Tooltip, Does.Not.Contain("Area affects:"));
        Assert.That(energyLines, Does.Contain("Mass: 3").And.Contain("Supply: Energy")
            .And.Contain("EnergyPerShot: 2").And.Contain("Damage: 4.15").And.Contain("SpreadDegrees: 0 degrees")
            .And.Contain("EnergyConsumption: 5 /s"));
        Assert.That(energy.Tooltip, Does.Not.Contain("AmmoCapacity:").And.Not.Contain("ReloadDuration:"));
        var cannon = ItemDisplayFormatter.Create(new ItemEntity(ItemEntityId.FromNetwork(4), definitions.GetById("hercules_mk1"), 1));
        Assert.That(cannon.Tooltip, Does.Not.Contain("Matching set damage bonus"));
        var launcher = ItemDisplayFormatter.Create(new ItemEntity(ItemEntityId.FromNetwork(3), definitions.GetById("rocket_launcher_mk1"), 1));
        Assert.That(launcher.Tooltip, Does.Not.Contain("Range:"));
        Assert.That(launcher.Tooltip.Split('\n'), Does.Contain("Supply: Ammunition").And.Contain("Damage: 120")
            .And.Contain("Targets: Allied, Neutral, Enemy").And.Contain("Area affects: Allied, Neutral, Enemy")
            .And.Contain("Projectile speed: 750 /s").And.Contain("Max lifetime: 3000 ms").And.Contain("Blast radius: 100")
            .And.Contain("Turn rate: 90 degrees/s").And.Contain("Lock break angle: 60 degrees"));

        var weapon = (WeaponItemDefinition)definitions.GetById("laser_mk1") with
        {
            Damage = 34.980000000000004,
            AttackSpeed = 10.356
        };
        var display = ItemDisplayFormatter.Create(new ItemEntity(ItemEntityId.FromNetwork(1), weapon, 1));
        Assert.That(display.Tooltip.Split('\n'), Does.Contain("Damage: 34.98").And.Contain("AttackSpeed: 10.36 /s"));
    }

    [Test]
    public void ScannerAndStackableTooltipsDistinguishEquipmentFromQuantities()
    {
        var items = GameplayTestData.Load().Items;
        var scanner = ItemDisplayFormatter.Create(new ItemEntity(ItemEntityId.FromNetwork(1),
            items.GetById("basic_radar_scanner"), 1));
        Assert.That(scanner.Quantity, Is.Null);
        Assert.That(scanner.Tooltip.Split('\n'), Does.Contain("Mass: 8").And.Contain("EnergyConsumption: 15 /s")
            .And.Contain("Range: 3850"));
        Assert.That(scanner.Tooltip, Does.Not.Contain("Radius:"));

        foreach (var (id, mass) in new[] { ("lithium_ore", 10), ("repair_drone", 1) })
        {
            var display = ItemDisplayFormatter.Create(new ItemEntity(ItemEntityId.FromNetwork(2), items.GetById(id), 3));
            Assert.That(display.Quantity, Is.EqualTo(3), id);
            Assert.That(display.Tooltip.Split('\n'), Does.Contain($"Mass: {mass}").And.Contain("Quantity: 3"), id);
            Assert.That(display.Tooltip, Does.Not.Contain("Supply:"), id);
        }
    }

    [Test]
    public void DroneTooltipDistinguishesDirectTargetsAndEmptyAreaSelection()
    {
        var data = GameplayTestData.Load(edit: (file, document) =>
        {
            if (file != "consumable.yml") return;
            var drone = GameplayTestData.Find((JArray)document["Items"]!, "disrupter_drone");
            drone["Abilities"]![0]!["AbilityId"] = "delayedExplosion";
            drone["Targets"] = new JArray("Allied", "Neutral");
            drone["AffectedTargets"] = new JArray();
        });
        var display = ItemDisplayFormatter.Create(new ItemEntity(ItemEntityId.FromNetwork(1), data.Items.GetById("disrupter_drone"), 1));
        Assert.That(display.Tooltip.Split('\n'), Does.Contain("Targets: Allied, Neutral").And.Contain("Area affects: none"));
    }

    [Test, Category("Godot")]
    public void InventoryAndHotbarShowTheSameTargetRestrictions()
    {
        (string Item, string Hint)[] cases =
        [
            ("health_kit", "Targets: Self"),
            ("shield_kit", "Targets: Self"),
            ("energy_kit", "Targets: Self"),
            ("weapon_kit", "Targets: Self"),
            ("mining_kit", "Targets: Self"),
            ("psionic_runtime_delayed_explosion", "Targets: Enemy"),
            ("psionic_runtime_delayed_explosion", "Area affects: Enemy"),
            ("psionic_runtime_disruptive_explosion", "Placement: Anywhere in range"),
            ("psionic_runtime_disruptive_explosion", "Area affects: Enemy"),
            ("psionic_runtime_psionic_drain", "Placement: Anywhere in range"),
            ("salvage_drones", "Targets: all ships"),
            ("mining_laser_mk1", "Targets: Neutral"),
            ("repairing_laser_mk1", "Targets: Allied, Neutral, Enemy")
        ];
        foreach (var (id, hint) in cases)
        {
            var item = new ItemEntity(ItemEntityId.Create(), GameplayDefinitions.Current.Items.GetById(id), 1);
            Assert.That(ItemDisplayFormatter.Create(item).Tooltip.Split('\n'), Does.Contain(hint), id);
            Assert.That(ItemDisplayFormatter.Create(id, 1).Tooltip.Split('\n'), Does.Contain(hint), id);
        }
    }

    [Test, Category("Godot")]
    public void HotbarTooltipPreservesZeroAndAggregateQuantitiesBeyondStackLimit()
    {
        foreach (var quantity in new[] { 0L, 4294967294L })
        {
            var display = ItemDisplayFormatter.Create("repair_drone", quantity);
            Assert.That(display.Quantity, Is.EqualTo(quantity));
            Assert.That(display.Tooltip, Does.Contain($"Quantity: {quantity}").And.Contain("Stack limit: 10"));
        }
    }
}
