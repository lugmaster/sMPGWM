using Godot;
using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.CombatSystem;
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
    public void FixedPlayerShipMountsAddMassAndPassiveDemand()
    {
        var data = GameplayTestData.Load(edit: (file, document) =>
        {
            if (file == "ship_presentations.yml")
            {
                var presentations = (JArray)document["ShipPresentations"]!;
                GameplayTestData.Find(presentations, "fighter")["TurretPoints"] = JArray.Parse("[[-10,0],[10,0]]");
            }
            if (file == "ship_definitions.yml")
                document["Ships"]![0]!["TurretIds"] = new JArray("laser_turret_mk1", "laser_turret_mk1");
        });
        var fighter = data.Ships.GetById("fighter");
        Assert.That(fighter.Turrets, Has.Count.EqualTo(2));
        Assert.That(fighter.Mass, Is.EqualTo(206));
        var slots = EquipmentSlotDefinition.Defaults;
        var empty = new ItemEntity?[slots.Count];
        Assert.That(EquipmentStatCalculator.Calculate(fighter.StatModifiers, fighter.Mass, empty, slots).EnergyConsumption,
            Is.EqualTo(10));
        Assert.That(EquipmentStatCalculator.Calculate(fighter.StatModifiers, fighter.Mass, empty, slots, false).EnergyConsumption,
            Is.Zero);
        Assert.That(data.Ships.GetById("fighter_m").Turrets, Is.Empty);
    }

    [Test]
    public void EnemyMountsUseInlineValuesWithoutItemMassOrPassiveDemand()
    {
        var data = GameplayTestData.Load(edit: (file, document) =>
        {
            if (file == "turrets.yml")
            {
                var item = GameplayTestData.Find((JArray)document["Items"]!, "laser_turret_mk1");
                item["Damage"] = 73;
                item["EnergyConsumption"] = 20;
                item["Mass"] = 45;
            }
            if (file != "enemies.yml") return;
            var row = document.SelectToken("Enemies[?(@.Name == 'alien_destroyer')]")!;
            row["Mass"] = 432;
            row["EnergyRegenerationPerSecond"] = 21.5;
            row["EnergyStorage"] = 66;
            var first = row["Turrets"]![0]!;
            first["DamageSource"] = "armor_piercing";
            first["Damage"] = 11;
            first["AttackSpeed"] = 3;
            first["Range"] = 800;
            first["EnergyPerShot"] = 0;
        });
        var destroyer = data.Ships.GetById("alien_destroyer");
        var stats = destroyer.Enemy!.Stats;
        Assert.That(destroyer.Mass, Is.EqualTo(432));
        Assert.That(stats.Mass, Is.EqualTo(432));
        Assert.That(stats.EnergyProduction, Is.EqualTo(21.5));
        Assert.That(stats.EnergyConsumption, Is.Zero);
        Assert.That(stats.EnergyStorage, Is.EqualTo(66));
        Assert.That(data.SpaceStations.GetById("pirate_station_t2").Turrets[0].Damage, Is.EqualTo(73));
        using var runtime = new ShipRuntime(destroyer);
        var mounts = runtime.Turrets!.Bind(runtime);
        Assert.That(mounts[0].Values.DamageRequest, Is.EqualTo(new DamageRequest(11, .8, 1, 15)));
        Assert.That(mounts[0].Values.AttackSpeed, Is.EqualTo(3));
        Assert.That(mounts[0].Range, Is.EqualTo(800));
        Assert.That(mounts[0].EnergyPerShot, Is.Zero);
        Assert.That(mounts[1].Values.DamageRequest, Is.EqualTo(DamageRequest.Neutral(6)));
        Assert.That(mounts[1].EnergyPerShot, Is.EqualTo(2));
        Assert.That(mounts[1].Id, Is.Not.EqualTo(mounts[0].Id));
    }

    [TestCase("TurretPresentationId", "unknown")]
    [TestCase("PresentationId", "unknown")]
    [TestCase("PresentationId", "rocket_standard")]
    [TestCase("DamageSource", "unknown")]
    [TestCase("AttackSpeed", 61)]
    [TestCase("Range", 0)]
    [TestCase("EnergyPerShot", -1)]
    [TestCase("ItemId", "laser_turret_mk1")]
    public void EnemyMountsRequireValidInlineHitscanValues(string field, object value)
    {
        var error = Assert.Catch<ArgumentException>(() => EditDestroyer(row => row["Turrets"]![0]![field] = JToken.FromObject(value)));
        Assert.That(error!.Message, Does.Contain("enemies.yml"));
    }

    [Test]
    public void EnemyMountsRestoreIndependentCadenceAndEnergyCosts()
    {
        var data = GameplayTestData.Load();
        var ship = data.Ships.GetById("alien_destroyer");
        using var runtime = new ShipRuntime(ship);
        runtime.InitializeResources();
        var first = runtime.Turrets!.Bind(runtime)[0];
        var energy = runtime.Energy.Current;
        Assert.That(runtime.PrepareShotAdmission(first, 0, true, out var shot), Is.True);
        Assert.That(runtime.CommitShotAdmission(shot), Is.True);
        var saved = runtime.CaptureState();
        using var restored = new ShipRuntime(ship);
        restored.RestoreState(saved, data);
        var mounts = restored.Turrets!.Bind(restored);
        Assert.That(restored.Energy.Current, Is.EqualTo(energy - first.EnergyPerShot));
        Assert.That(mounts[0].Id, Is.EqualTo(first.Id));
        Assert.That(mounts[0].State.Sequence, Is.EqualTo(1));
        Assert.That(mounts[1].State.Sequence, Is.Zero);
        Assert.That(restored.PrepareShotAdmission(mounts[0], 1, true, out _), Is.False);
        Assert.That(restored.PrepareShotAdmission(mounts[1], 1, true, out shot), Is.True);
        Assert.That(restored.CommitShotAdmission(shot), Is.True);
        Assert.That(saved.Turrets[1].Weapon.Sequence, Is.Zero);
        Assert.That(restored.Energy.Current, Is.EqualTo(energy - first.EnergyPerShot - mounts[1].EnergyPerShot));
    }

    [Test]
    public void EnemyMountsCanBeOmittedOrAssignedOncePerPoint()
    {
        Assert.That(EditDestroyer(row => row.Remove("Turrets")).Turrets, Is.Empty);
        Assert.Catch<ArgumentException>(() => EditDestroyer(row => row["Turrets"]![0]!.Remove()));
        Assert.Catch<ArgumentException>(() => EditDestroyer(row =>
        {
            row.Remove("Turrets");
            row["TurretIds"] = new JArray("laser_turret_mk1", "laser_turret_mk1");
        }));
    }

    private static ShipDefinition EditDestroyer(Action<JObject> edit) => GameplayTestData.Load(edit: (file, document) =>
    {
        if (file == "enemies.yml") edit((JObject)document.SelectToken("Enemies[?(@.Name == 'alien_destroyer')]")!);
    }).Ships.GetById("alien_destroyer");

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
