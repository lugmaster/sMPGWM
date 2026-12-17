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
        var source = GameplayTestData.Read("enemies.yml", "enemies.schema.yml")["Enemies"]![0]!;
        var ship = data.Ships.GetById("alien_fighter");
        var enemy = ship.Enemy!;
        Assert.Multiple(() =>
        {
            Assert.That(data.Ships.SourceFor(ship.Id), Is.EqualTo(GameplayCatalogueLoader.EnemySource));
            Assert.That(data.Ships.GetById("fighter").Enemy, Is.Null);
            Assert.That(data.Loadouts.TryGetById(ship.Id, out _), Is.False);
            Assert.That(ship.Presentation, Is.SameAs(data.ShipPresentations.GetById("alien_fighter")));
            Assert.That(ship.Presentation.TexturePath, Is.EqualTo("res://assets/mocks/ship_hostile_reference.png"));
            Assert.That(ship.Presentation.ColliderPoints, Has.Count.EqualTo(35));
            Assert.That(ship.Presentation.WeaponFixturePoints, Has.Count.EqualTo(2));
            Assert.That(enemy.Stats.HealthCapacity, Is.EqualTo(source.Value<double>("Health")));
            Assert.That(enemy.Stats.Armor, Is.EqualTo(source.Value<double>("Armor")));
            Assert.That(ship.Mass, Is.EqualTo(source.Value<double>("Mass")));
            Assert.That(enemy.Stats.Mass, Is.EqualTo(ship.Mass));
            Assert.That(enemy.Stats.Speed, Is.EqualTo(source.Value<float>("Speed")));
            Assert.That(enemy.Stats.RotationSpeed, Is.EqualTo(source.Value<float>("RotationSpeed")));
            Assert.That(enemy.Stats.Acceleration, Is.EqualTo(source.Value<float>("Acceleration")));
            Assert.That(enemy.Stats.ShieldCapacity, Is.EqualTo(source.Value<double>("ShieldCapacity")));
            Assert.That(enemy.Stats.RechargeTime, Is.EqualTo(source.Value<double>("RechargeTime")));
            Assert.That(enemy.Stats.DownTime, Is.EqualTo(source.Value<double>("DownTime")));
            Assert.That(enemy.Stats.EnergyProduction, Is.EqualTo(40));
            Assert.That(enemy.Stats.EnergyConsumption, Is.EqualTo(10));
            Assert.That(enemy.Stats.EnergyStorage, Is.EqualTo(20));
            Assert.That(enemy.Abilities, Has.Count.EqualTo(((JArray)source["Abilities"]!).Count));
            Assert.That(enemy.Drops, Is.EqualTo(new[] { new EnemyDrop("iron_ore", 1) }));
            Assert.That(enemy.Weapon, Is.EqualTo(new EnemyWeaponDefinition(WeaponDeliveryType.HitScan,
                EnemyWeaponSupplyMode.Energy, data.WeaponPresentations.GetById("laser_standard"), "laser", 2.8, 15, 800, 0)
                { EnergyPerShot = 2, Targets = TargetCategories.Enemy }));
            Assert.That(ship.Mechanical, Is.True);
        });
    }

    [Test]
    public void EnemyCanShareAPlayerShipPresentationWithoutChangingStatsOrWeapon()
    {
        var data = Edit(row => row["PresentationId"] = "fighter");
        var enemy = data.Ships.GetById("alien_fighter");
        Assert.That(enemy.Presentation, Is.SameAs(data.Ships.GetById("fighter").Presentation));
        Assert.That(enemy.Health, Is.EqualTo(75));
        Assert.That(enemy.Enemy!.Weapon.Presentation, Is.SameAs(data.WeaponPresentations.GetById("laser_standard")));
    }

    [Test]
    public void EnemyAbilitiesUseTheConfiguredCooldown()
    {
        var data = Edit(row => row["Abilities"] = ShieldBoost());
        var abilities = data.Ships.GetById("alien_fighter").Enemy!.Abilities;
        Assert.That(abilities, Has.Count.EqualTo(1));
        Assert.That(abilities[0].AbilityId, Is.EqualTo("shieldCapacityBoost"));
        Assert.That(abilities[0].EnergyCost, Is.EqualTo(3));
        Assert.That(abilities[0].CooldownTicks, Is.EqualTo(1800));
    }

    [Test]
    public void EnemyEditsDoNotAffectPlayerEquipment()
    {
        var data = Edit(row =>
        {
            row["ShieldCapacity"] = row["RechargeTime"] = row["DownTime"] = 0;
            row["Mass"] = 85.5;
            row["Abilities"] = new JArray();
            row["Drops"] = new JArray();
            row["Weapon"]!["Damage"] = 17;
            row["Weapon"]!["Targets"] = new JArray("Allied", "Neutral");
        });
        var enemy = data.Ships.GetById("alien_fighter").Enemy!;
        Assert.That(enemy.Stats.ShieldCapacity, Is.Zero);
        Assert.That(enemy.Stats.Mass, Is.EqualTo(85.5));
        Assert.That(enemy.Abilities, Is.Empty);
        Assert.That(enemy.Drops, Is.Empty);
        Assert.That(enemy.Weapon.Damage, Is.EqualTo(17));
        Assert.That(enemy.Weapon.Targets, Is.EqualTo(TargetCategories.Allied | TargetCategories.Neutral));
        Assert.That(((WeaponItemDefinition)data.Items.GetById("vulcan_mk1")).Targets, Is.EqualTo(TargetCategories.Enemy));
        Assert.That(((WeaponItemDefinition)data.Items.GetById("vulcan_mk1")).Damage, Is.EqualTo(2.8));
    }

    [TestCase("Name", "\"fighter\"")]
    [TestCase("PresentationId", "\"laser_standard\"")]
    [TestCase("Mass", "-1")]
    [TestCase("Mass", "2e38")]
    [TestCase("Abilities", "[\"shieldCapacityBoost\"]")]
    [TestCase("Abilities[0].AbilityId", "\"missing\"")]
    [TestCase("Abilities[0].AbilityId", "\"delayedExplosion\"")]
    [TestCase("Abilities[0].CooldownMs", "-1")]
    [TestCase("Abilities[0].CooldownMs", "1e25")]
    [TestCase("Abilities[0].AbilityId", "\"psionic_drain\"")]
    [TestCase("EnergyStorage", "-1")]
    [TestCase("EnergyConsumption", "-1")]
    [TestCase("EnergyProduction", "-1")]
    [TestCase("Drops[0].ItemId", "\"missing\"")]
    [TestCase("Drops[0].ItemId", "\"ion_thruster\"")]
    [TestCase("Drops[0].Quantity", "0")]
    [TestCase("Drops[0].Quantity", "2147483647")]
    [TestCase("RechargeTime", "0")]
    [TestCase("Weapon.DeliveryType", "\"Projectile\"")]
    [TestCase("Weapon.SupplyMode", "\"Unlimited\"")]
    [TestCase("Weapon.DamageSource", "\"unknown\"")]
    [TestCase("Weapon.PresentationId", "\"unknown\"")]
    [TestCase("Weapon.AttackSpeed", "61")]
    [TestCase("Weapon.Targets", "[]")]
    [TestCase("Weapon.Targets", "['Enemy', 'Enemy']")]
    [TestCase("Weapon.Targets", "['Unknown']")]
    public void InvalidEnemyDefinitionsIdentifyTheSource(string field, string json)
    {
        var error = Assert.Catch<ArgumentException>(() => Edit(row =>
        {
            if (field.StartsWith("Abilities[", StringComparison.Ordinal)) row["Abilities"] = ShieldBoost();
            row.SelectToken(field)!.Replace(JToken.Parse(json));
        }));
        Assert.That(error!.Message, Does.Contain("enemies.yml"));
    }

    [Test]
    public void EnergyAcceptsExplicitZeroMagazineValues()
    {
        var data = Edit(row =>
        {
            row["Weapon"]!["AmmoCapacity"] = 0;
            row["Weapon"]!["ReloadDuration"] = 0;
        });
        var weapon = data.Ships.GetById("alien_fighter").Enemy!.Weapon;
        Assert.That(weapon.SupplyMode, Is.EqualTo(EnemyWeaponSupplyMode.Energy));
        Assert.That(weapon.AmmoCapacity, Is.Zero);
        Assert.That(weapon.ReloadDuration, Is.Zero);
    }

    [Test]
    public void AmmunitionLoadsItsMagazineAndReloadTime()
    {
        var data = Edit(row =>
        {
            var weapon = row["Weapon"]!;
            weapon["SupplyMode"] = "Ammunition";
            weapon["PresentationId"] = "smg_standard";
            weapon["DamageSource"] = "physical";
            weapon["AmmoCapacity"] = 60;
            weapon["ReloadDuration"] = 1500;
        });
        var definition = data.Ships.GetById("alien_fighter").Enemy!.Weapon;
        Assert.That(definition.SupplyMode, Is.EqualTo(EnemyWeaponSupplyMode.Ammunition));
        Assert.That(definition.AmmoCapacity, Is.EqualTo(60));
        Assert.That(definition.ReloadDuration, Is.EqualTo(1500));
    }

    [TestCase(null, 60, 1500)]
    [TestCase("Ammunition", null, 1500)]
    [TestCase("Ammunition", 60, null)]
    [TestCase("Ammunition", 0, 1500)]
    [TestCase("Ammunition", 60, 0)]
    [TestCase("Ammunition", 60, 1e25)]
    [TestCase("Energy", 60, 0)]
    [TestCase("Energy", 0, 1500)]
    public void InvalidSupplyCombinationsAreRejected(string? mode, int? capacity, double? reload)
    {
        var error = Assert.Catch<ArgumentException>(() => Edit(row =>
        {
            var weapon = (JObject)row["Weapon"]!;
            if (mode == null) weapon.Remove("SupplyMode");
            else weapon["SupplyMode"] = mode;
            if (capacity.HasValue) weapon["AmmoCapacity"] = capacity.Value;
            if (reload.HasValue) weapon["ReloadDuration"] = reload.Value;
        }));
        Assert.That(error!.Message, Does.Contain("enemies.yml"));
    }

    [Test]
    public void EnemyWeaponsRequireNonnegativeEnergyCosts()
    {
        var error = Assert.Catch<ArgumentException>(() => Edit(row => row["Weapon"]!["EnergyPerShot"] = -1));
        Assert.That(error!.Message, Does.Contain("enemies.yml").And.Contain("EnergyPerShot"));
    }

    [Test]
    public void DuplicateAbilitiesAreRejectedEvenForDifferentCooldowns()
    {
        var error = Assert.Catch<ArgumentException>(() => Edit(row =>
        {
            var abilities = ShieldBoost();
            var copy = abilities[0].DeepClone();
            copy["CooldownMs"] = 15;
            abilities.Add(copy);
            row["Abilities"] = abilities;
        }));
        Assert.That(error!.Message, Does.Contain("duplicate ability").And.Contain("shieldCapacityBoost"));
    }

    [Test]
    public void DuplicateDropItemsAreRejectedEvenForDifferentQuantities()
    {
        var error = Assert.Catch<ArgumentException>(() => Edit(row =>
            ((JArray)row["Drops"]!).Add(new JObject { ["ItemId"] = "iron_ore", ["Quantity"] = 2 })));
        Assert.That(error!.Message, Does.Contain("duplicate item").And.Contain("iron_ore"));
    }

    [Test]
    public void EnemyMassIsRequired()
    {
        var error = Assert.Catch<ArgumentException>(() => Edit(row => row.Remove("Mass")));
        Assert.That(error!.Message, Does.Contain("enemies.yml").And.Contain("Mass"));
    }

    [TestCase("AbilityIds")]
    [TestCase("StatModifiers")]
    [TestCase("Equipment")]
    [TestCase("StartingInventoryId")]
    public void EnemySchemaRejectsPlayerShipFields(string field)
    {
        var error = Assert.Catch<ArgumentException>(() => Edit(row => row[field] = 1));
        Assert.That(error!.Message, Does.Contain("enemies.yml").And.Contain(field));
    }

    private static JArray ShieldBoost() => new(new JObject
    {
        ["AbilityId"] = "shieldCapacityBoost", ["CooldownMs"] = 30000,
        ["Costs"] = new JArray(new JObject { ["StatId"] = "energy_storage", ["Amount"] = 3 })
    });

    private static GameplayCatalogues Edit(Action<JObject> edit) => GameplayTestData.Load(edit: (file, document) =>
    {
        if (file == "enemies.yml") edit((JObject)document["Enemies"]![0]!);
    });
}
