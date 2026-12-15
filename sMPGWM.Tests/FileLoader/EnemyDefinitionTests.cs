using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Tests.FileLoader;

public sealed class EnemyDefinitionTests
{
    [Test]
    public void AlienFighterUsesItsOwnStatsAndDropsWithoutAPlayerLoadout()
    {
        var data = GameplayTestData.Load();
        var ship = data.Ships.GetById("alien_fighter");
        var enemy = ship.Enemy!;
        Assert.Multiple(() =>
        {
            Assert.That(data.Ships.SourceFor(ship.Id), Is.EqualTo(GameplayCatalogueLoader.EnemySource));
            Assert.That(data.Ships.GetById("fighter").Enemy, Is.Null);
            Assert.That(data.Loadouts.TryGetById(ship.Id, out _), Is.False);
            Assert.That(ship.TexturePath, Is.EqualTo("res://assets/mocks/ship_hostile_reference.png"));
            Assert.That(ship.ColliderPoints, Has.Count.EqualTo(35));
            Assert.That(ship.WeaponFixturePoints, Has.Count.EqualTo(2));
            Assert.That(enemy.Stats.HealthCapacity, Is.EqualTo(150));
            Assert.That(enemy.Stats.Armor, Is.EqualTo(10));
            Assert.That(enemy.Stats.Speed, Is.EqualTo(350));
            Assert.That(enemy.Stats.RotationSpeed, Is.EqualTo(9.7f));
            Assert.That(enemy.Stats.Acceleration, Is.EqualTo(1.3f));
            Assert.That(enemy.Stats.ShieldCapacity, Is.EqualTo(100));
            Assert.That(enemy.Stats.RechargeTime, Is.EqualTo(5000));
            Assert.That(enemy.Stats.DownTime, Is.EqualTo(3000));
            Assert.That(enemy.Stats.Mass, Is.Zero);
            Assert.That(enemy.Stats.EnergyProduction, Is.Zero);
            Assert.That(enemy.Stats.EnergyConsumption, Is.Zero);
            Assert.That(enemy.Stats.EnergyStorage, Is.Zero);
            Assert.That(enemy.Abilities, Is.EqualTo(new[] { new EnemyAbility("shieldCapacityBoost", 30) }));
            Assert.That(enemy.Abilities[0].CooldownTicks, Is.EqualTo(1800));
            Assert.That(enemy.Drops, Is.EqualTo(new[] { new EnemyDrop("iron_ore", 1) }));
            Assert.That(enemy.Weapon, Is.EqualTo(new EnemyWeaponDefinition(WeaponDeliveryType.HitScan,
                "smg_standard", "physical", 2.8, 15, 800, 6, 60, 1500)));
        });
    }

    [Test]
    public void EnemyEditsDoNotAffectPlayerEquipment()
    {
        var data = Edit(row =>
        {
            row["ShieldCapacity"] = row["RechargeTime"] = row["DownTime"] = 0;
            row["AbilityIds"] = new JArray();
            row["Drops"] = new JArray();
            row["Weapon"]!["Damage"] = 17;
        });
        var enemy = data.Ships.GetById("alien_fighter").Enemy!;
        Assert.That(enemy.Stats.ShieldCapacity, Is.Zero);
        Assert.That(enemy.Abilities, Is.Empty);
        Assert.That(enemy.Drops, Is.Empty);
        Assert.That(enemy.Weapon.Damage, Is.EqualTo(17));
        Assert.That(((WeaponItemDefinition)data.Items.GetById("vulcan_mk1")).Damage, Is.EqualTo(2.8));
    }

    [TestCase("Name", "\"fighter\"")]
    [TestCase("AbilityIds", "[\"shieldCapacityBoost\"]")]
    [TestCase("AbilityIds[0].ability", "\"missing\"")]
    [TestCase("AbilityIds[0].ability", "\"delayedExplosion\"")]
    [TestCase("AbilityIds[0].cooldown", "-1")]
    [TestCase("AbilityIds[0].cooldown", "1e25")]
    [TestCase("Drops[0].ItemId", "\"missing\"")]
    [TestCase("Drops[0].ItemId", "\"ion_thruster\"")]
    [TestCase("Drops[0].Quantity", "0")]
    [TestCase("Drops[0].Quantity", "2147483647")]
    [TestCase("RechargeTime", "0")]
    [TestCase("Weapon.DeliveryType", "\"Projectile\"")]
    [TestCase("Weapon.DamageSource", "\"unknown\"")]
    [TestCase("Weapon.PresentationId", "\"unknown\"")]
    [TestCase("Weapon.AttackSpeed", "61")]
    [TestCase("Weapon.AmmoCapacity", "0")]
    [TestCase("Weapon.ReloadDuration", "1e25")]
    public void InvalidEnemyDefinitionsIdentifyTheSource(string field, string json)
    {
        var error = Assert.Catch<ArgumentException>(() => Edit(row => row.SelectToken(field)!.Replace(JToken.Parse(json))));
        Assert.That(error!.Message, Does.Contain("enemies.yml"));
    }

    [Test]
    public void DuplicateAbilitiesAreRejectedEvenForDifferentCooldowns()
    {
        var error = Assert.Catch<ArgumentException>(() => Edit(row =>
            ((JArray)row["AbilityIds"]!).Add(new JObject { ["ability"] = "shieldCapacityBoost", ["cooldown"] = 15 })));
        Assert.That(error!.Message, Does.Contain("duplicate ability").And.Contain("shieldCapacityBoost"));
    }

    [Test]
    public void DuplicateDropItemsAreRejectedEvenForDifferentQuantities()
    {
        var error = Assert.Catch<ArgumentException>(() => Edit(row =>
            ((JArray)row["Drops"]!).Add(new JObject { ["ItemId"] = "iron_ore", ["Quantity"] = 2 })));
        Assert.That(error!.Message, Does.Contain("duplicate item").And.Contain("iron_ore"));
    }

    [TestCase("Mass")]
    [TestCase("EnergyStorage")]
    [TestCase("StatModifiers")]
    [TestCase("Equipment")]
    [TestCase("StartingInventoryId")]
    public void EnemySchemaRejectsPlayerShipFields(string field)
    {
        var error = Assert.Catch<ArgumentException>(() => Edit(row => row[field] = 1));
        Assert.That(error!.Message, Does.Contain("enemies.yml").And.Contain(field));
    }

    private static GameplayCatalogues Edit(Action<JObject> edit) => GameplayTestData.Load(edit: (file, document) =>
    {
        if (file == "enemies.yml") edit((JObject)document["Enemies"]![0]!);
    });
}
