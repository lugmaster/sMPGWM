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
    [TestCase(0L, "0")]
    [TestCase(1L, "1")]
    [TestCase(999L, "999")]
    [TestCase(1000L, "1K")]
    [TestCase(1199L, "1.1K")]
    [TestCase(1200L, "1.2K")]
    [TestCase(999999L, "999.9K")]
    [TestCase(1000000L, "1M")]
    [TestCase(2147483647L, "2.1B")]
    [TestCase(4294967294L, "4.2B")]
    [TestCase(1000000000000L, "1T")]
    [TestCase(1000000000000000L, "1Q")]
    [TestCase(long.MaxValue, "9.2E")]
    public void Quantity_AbbreviatesWithoutRoundingUp(long quantity, string expected) =>
        Assert.That(IconDisplayData.FormatQuantity(quantity), Is.EqualTo(expected));

    [Test]
    public void NegativeQuantity_IsRejected() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => IconDisplayData.FormatQuantity(-1));

    [Test]
    public void WeaponTooltipsShowOnlyTheirTypedSupplyFields()
    {
        var categories = ItemTestData.ParseCategories(
            GameplayTestData.Read("items/item_category_definitions.yml", "items/item_category_schema.yml"), _ => null!);
        var definitions = ItemTestData.ParseItems(
            GameplayTestData.ReadItems(), categories, _ => null!);
        var ammunition = ItemDisplayFormatter.Create(new ItemEntity(ItemEntityId.FromNetwork(1), definitions["vulcan_mk1"], 1));
        var energy = ItemDisplayFormatter.Create(new ItemEntity(ItemEntityId.FromNetwork(2), definitions["laser_mk1"], 1));
        var ammunitionLines = ammunition.Tooltip.Split('\n');
        var energyLines = energy.Tooltip.Split('\n');

        Assert.That(ammunition.Tooltip, Does.Contain("\n" + definitions["vulcan_mk1"].Description + "\n"));
        Assert.That(energy.Tooltip, Does.Contain("\n" + definitions["laser_mk1"].Description + "\n"));

        Assert.That(ammunitionLines, Does.Contain("Mass: 3").And.Contain("Supply: Ammunition")
            .And.Contain("AmmoCapacity: 60").And.Contain("ReloadDuration: 1500 ms")
            .And.Contain("Damage: 2.8").And.Contain("SpreadDegrees: 6 degrees")
            .And.Contain("EnergyConsumption: 5 /s").And.Contain("Range: 800"));
        Assert.That(ammunition.Tooltip, Does.Not.Contain("EnergyPerShot:"));
        Assert.That(ammunitionLines, Does.Contain("Targets: Enemy"));
        Assert.That(ammunition.Tooltip, Does.Not.Contain("Area affects:"));
        Assert.That(energyLines, Does.Contain("Mass: 3").And.Contain("Supply: Energy")
            .And.Contain("EnergyPerShot: 2").And.Contain("Damage: 6").And.Contain("SpreadDegrees: 0 degrees")
            .And.Contain("EnergyConsumption: 5 /s"));
        Assert.That(energy.Tooltip, Does.Not.Contain("AmmoCapacity:").And.Not.Contain("ReloadDuration:"));
        var launcher = ItemDisplayFormatter.Create(new ItemEntity(ItemEntityId.FromNetwork(3), definitions["rocket_launcher_mk1"], 1));
        Assert.That(launcher.Tooltip, Does.Not.Contain("Range:"));
        Assert.That(launcher.Tooltip.Split('\n'), Does.Contain("Supply: Ammunition").And.Contain("Damage: 120")
            .And.Contain("Targets: Enemy").And.Contain("Area affects: Enemy")
            .And.Contain("Projectile speed: 750 /s").And.Contain("Max lifetime: 3000 ms").And.Contain("Blast radius: 100")
            .And.Contain("Turn rate: 90 degrees/s").And.Contain("Lock break angle: 60 degrees"));
    }

    [Test]
    public void TooltipRoundsStatsToAtMostTwoDecimalPlaces()
    {
        var weapon = (WeaponItemDefinition)GameplayTestData.Load().Items.GetById("laser_mk1") with
        {
            Damage = 34.980000000000004,
            AttackSpeed = 10.356
        };
        var display = ItemDisplayFormatter.Create(new ItemEntity(ItemEntityId.FromNetwork(1), weapon, 1));
        Assert.That(display.Tooltip.Split('\n'), Does.Contain("Damage: 34.98").And.Contain("AttackSpeed: 10.36 /s"));
    }

    [TestCase("basic_radar_scanner", "Range: 1500")]
    [TestCase("advanced_radar_scanner", "Range: 2500")]
    public void SensorTooltipsShowTheirTypedFields(string id, string? range)
    {
        var definition = GameplayTestData.Load().Items.GetById(id);
        var display = ItemDisplayFormatter.Create(new ItemEntity(ItemEntityId.FromNetwork(1), definition, 1));
        var lines = display.Tooltip.Split('\n');
        Assert.That(lines, Does.Contain("Mass: 20").And.Contain("EnergyConsumption: 50 /s"));
        Assert.That(display.Quantity, Is.Null);
        Assert.That(lines, Does.Contain(range));
        Assert.That(display.Tooltip, Does.Not.Contain("Radius:"));
    }

    [TestCase("lithium_ore", 10)]
    [TestCase("repair_drone", 1)]
    public void StackableItemTooltipsShowPerItemMassAndQuantity(string id, int mass)
    {
        var categories = ItemTestData.ParseCategories(
            GameplayTestData.Read("items/item_category_definitions.yml", "items/item_category_schema.yml"), _ => null!);
        var definitions = ItemTestData.ParseItems(
            GameplayTestData.ReadItems(), categories, _ => null!);
        var display = ItemDisplayFormatter.Create(new ItemEntity(ItemEntityId.FromNetwork(1), definitions[id], 3));

        Assert.That(display.Quantity, Is.EqualTo(3));
        Assert.That(display.Tooltip.Split('\n'), Does.Contain($"Mass: {mass}").And.Contain("Quantity: 3"));
        Assert.That(display.Tooltip, Does.Not.Contain("Supply:"));
    }

    [Test]
    [Category("Godot")]
    public void Tooltip_PreservesExactAggregateQuantityBeyondIndividualStackLimit()
    {
        var definition = GameplayDefinitions.Current.Items.GetById("iron_ore");
        var display = ItemDisplayFormatter.Create(definition.Id, int.MaxValue);
        Assert.That(display.Tooltip, Does.Contain("2147483647"));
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

    [TestCase("weapon_kit", "Targets: Self")]
    [TestCase("psionic_runtime_delayed_explosion", "Targets: Enemy")]
    [TestCase("psionic_runtime_delayed_explosion", "Area affects: Enemy")]
    [TestCase("psionic_runtime_psionic_drain", "Targets: world point")]
    [TestCase("mining_kit", "Targets: Self")]
    [TestCase("salvage_drones", "Targets: all ships")]
    [TestCase("disrupter_drone", "Targets: all ships")]
    [TestCase("mining_laser_mk1", "Targets: Neutral")]
    [TestCase("repairing_laser_mk1", "Targets: Allied, Neutral, Enemy")]
    [Category("Godot")]
    public void InventoryAndHotbarShowItemTargetRestrictions(string itemId, string hint)
    {
        var definition = GameplayDefinitions.Current.Items.GetById(itemId);
        var item = new ItemEntity(ItemEntityId.Create(), definition, 1);
        Assert.That(ItemDisplayFormatter.Create(item).Tooltip.Split('\n'), Does.Contain(hint));
        Assert.That(ItemDisplayFormatter.Create(itemId, 1).Tooltip.Split('\n'), Does.Contain(hint));
    }

    [TestCase(0L)]
    [TestCase(4294967294L)]
    [Category("Godot")]
    public void HotbarTooltipSupportsZeroAndAggregateQuantities(long quantity)
    {
        var definition = GameplayDefinitions.Current.Items.GetById("repair_drone");
        var display = ItemDisplayFormatter.Create( definition.Id, quantity);
        Assert.That(display.Quantity, Is.EqualTo(quantity));
        Assert.That(display.Tooltip, Does.Contain($"Quantity: {quantity}").And.Contain("Stack limit: 10"));
    }
}
