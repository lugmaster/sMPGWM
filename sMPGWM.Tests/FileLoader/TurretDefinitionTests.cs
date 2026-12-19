using Godot;
using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.StatSystem;

namespace sMPGWM.Tests.FileLoader;

public sealed class TurretDefinitionTests
{
    [Test]
    public void LaserTurretSharesLaserEffectsAndStatsWithIndependentMountArt()
    {
        var data = GameplayTestData.Load();
        var turret = (WeaponItemDefinition)data.Items.GetById("laser_turret_mk1");
        var laser = (WeaponItemDefinition)data.Items.GetById("laser_mk1");
        Assert.That(turret.CategoryId, Is.EqualTo("turret"));
        Assert.That(turret.Tier, Is.Null);
        Assert.That(turret.Targets, Is.EqualTo(TargetCategories.Enemy));
        Assert.That(turret.Presentation, Is.SameAs(laser.Presentation));
        Assert.That(turret.Damage, Is.EqualTo(laser.Damage));
        Assert.That(turret.AttackSpeed, Is.EqualTo(laser.AttackSpeed));
        Assert.That(turret.Range, Is.EqualTo(laser.Range));
        Assert.That(turret.EnergyConsumption, Is.EqualTo(laser.EnergyConsumption));
        Assert.That(turret.Supply, Is.EqualTo(laser.Supply));
        Assert.That(turret.TurretPresentation, Is.SameAs(data.TurretPresentations.GetById("gun_tower")));
        Assert.That(turret.TurretPresentation!.Pivot, Is.EqualTo(new Vector2(11, 16)));
        Assert.That(laser.TurretPresentation, Is.Null);
        foreach (var slot in EquipmentSlotDefinition.Defaults)
            Assert.That(slot.Accepts(turret.CategoryId), Is.False);
    }

    [Test]
    public void FixedShipMountsAddMassAndPassiveDemandToPlayersAndAgents()
    {
        var data = GameplayTestData.Load(edit: (file, document) =>
        {
            if (file == "ship_presentations.yml")
            {
                var presentations = (JArray)document["ShipPresentations"]!;
                foreach (var id in new[] { "fighter", "alien_fighter" })
                    GameplayTestData.Find(presentations, id)["TurretPoints"] = JArray.Parse("[[-10,0],[10,0]]");
            }
            if (file == "ship_definitions.yml" || file == "enemies.yml")
                document[file == "enemies.yml" ? "Enemies" : "Ships"]![0]!["TurretIds"] =
                    new JArray("laser_turret_mk1", "laser_turret_mk1");
        });
        var fighter = data.Ships.GetById("fighter");
        var enemy = data.Ships.GetById("alien_fighter").Enemy!;
        Assert.That(fighter.Turrets, Has.Count.EqualTo(2));
        Assert.That(fighter.Mass, Is.EqualTo(206));
        var slots = EquipmentSlotDefinition.Defaults;
        var empty = new ItemEntity?[slots.Count];
        Assert.That(EquipmentStatCalculator.Calculate(fighter.StatModifiers, fighter.Mass, empty, slots).EnergyConsumption,
            Is.EqualTo(10));
        Assert.That(EquipmentStatCalculator.Calculate(fighter.StatModifiers, fighter.Mass, empty, slots, false).EnergyConsumption,
            Is.Zero);
        Assert.That(enemy.Stats.Mass, Is.EqualTo(206));
        Assert.That(enemy.Stats.EnergyConsumption, Is.EqualTo(20));
        Assert.That(data.Ships.GetById("fighter_m").Turrets, Is.Empty);
    }

    [TestCase("TurretPresentationId")]
    [TestCase("PresentationId")]
    public void TurretRequiresBothPresentationReferences(string field)
    {
        var error = Assert.Throws<CatalogueLoadException>(() => GameplayTestData.Load(edit: (file, document) =>
        {
            if (file == "turrets.yml") document["Items"]![0]![field] = "unknown";
        }));
        Assert.That(error!.CatalogueSource.FileName, Is.EqualTo("turrets.yml"));
        Assert.That(error.Message, Does.Contain(field));
    }

    [TestCase("crafting_recipe_definitions.yml")]
    [TestCase("enemies.yml")]
    [TestCase("starting_inventories.yml")]
    public void FixedTurretsCannotEnterCraftingDropsOrCargo(string source)
    {
        var error = Assert.Throws<CatalogueLoadException>(() => GameplayTestData.Load(edit: (file, document) =>
        {
            if (file != source) return;
            const string turret = "laser_turret_mk1";
            if (file == "crafting_recipe_definitions.yml")
            {
                var recipe = document["CraftingRecipeDefinitions"]![0]!;
                recipe["CategoryId"] = "turret";
                recipe["Output"]!["ItemId"] = turret;
            }
            else if (file == "enemies.yml") document["Enemies"]![0]!["Drops"]![0]!["ItemId"] = turret;
            else document["StartingInventories"]![0]!["Items"] =
                new JArray(new JObject { ["ItemId"] = turret, ["Quantity"] = 1 });
        }));
        Assert.That(error!.CatalogueSource.FileName, Is.EqualTo(source));
        Assert.That(error.Message, Does.Contain("laser_turret_mk1"));
    }
}
