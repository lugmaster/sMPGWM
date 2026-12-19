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
            Assert.That(enemy.Tier, Is.EqualTo(1));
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
    public void AlienFighterTiersShareTheirPresentationAndIncreaseInStrength()
    {
        var ships = GameplayTestData.Load().Ships;
        var fighter = ships.GetById("alien_fighter");
        var previous = fighter.Enemy!;
        for (var tier = 2; tier <= 5; tier++)
        {
            var ship = ships.GetById($"alien_fighter_t{tier}");
            var enemy = ship.Enemy!;
            Assert.That(ship.Presentation, Is.SameAs(fighter.Presentation));
            Assert.That(enemy.Tier, Is.EqualTo(tier));
            Assert.That(enemy.Stats.HealthCapacity, Is.GreaterThan(previous.Stats.HealthCapacity));
            Assert.That(enemy.Stats.ShieldCapacity, Is.GreaterThan(previous.Stats.ShieldCapacity));
            Assert.That(enemy.Weapon.Damage, Is.GreaterThan(previous.Weapon.Damage));
            previous = enemy;
        }
    }

    [Test]
    public void EnemiesRequireAnIntegerTierFromOneToFive()
    {
        Reject(row => row.Remove("Tier"), "missing tier");
        Reject(row => row["Tier"] = 0, "tier below minimum");
        Reject(row => row["Tier"] = 6, "tier above maximum");
        Reject(row => row["Tier"] = 2.5, "fractional tier");
    }

    [Test]
    public void EnemyEditsDoNotAffectPlayerEquipment()
    {
        var data = Edit(row =>
        {
            row["ShieldCapacity"] = row["RechargeTime"] = row["DownTime"] = 0;
            row["Mass"] = 85.5;
            row["PresentationId"] = "fighter";
            row["Abilities"] = ShieldBoost();
            row["Drops"] = new JArray();
            row["Weapon"]!["Damage"] = 17;
            row["Weapon"]!["Targets"] = new JArray("Allied", "Neutral");
        });
        var enemy = data.Ships.GetById("alien_fighter").Enemy!;
        Assert.That(enemy.Stats.ShieldCapacity, Is.Zero);
        Assert.That(enemy.Stats.Mass, Is.EqualTo(85.5));
        Assert.That(data.Ships.GetById("alien_fighter").Presentation, Is.SameAs(data.Ships.GetById("fighter").Presentation));
        Assert.That(enemy.Abilities[0].AbilityId, Is.EqualTo("shieldCapacityBoost"));
        Assert.That(enemy.Abilities[0].EnergyCost, Is.EqualTo(3));
        Assert.That(enemy.Abilities[0].CooldownTicks, Is.EqualTo(1800));
        Assert.That(enemy.Drops, Is.Empty);
        Assert.That(enemy.Weapon.Damage, Is.EqualTo(17));
        Assert.That(enemy.Weapon.Targets, Is.EqualTo(TargetCategories.Allied | TargetCategories.Neutral));
        Assert.That(((WeaponItemDefinition)data.Items.GetById("vulcan_mk1")).Targets,
            Is.EqualTo(TargetCategories.Allied | TargetCategories.Neutral | TargetCategories.Enemy));
        Assert.That(((WeaponItemDefinition)data.Items.GetById("vulcan_mk1")).Damage, Is.EqualTo(2.8));
    }

    [Test]
    public void EnemyCatalogueRejectsConflictingIdentityAndInvalidReferences()
    {
        Reject(row => row["Name"] = "fighter", "player name");
        Reject(row => row["PresentationId"] = "laser_standard", "weapon presentation");
        Reject(row =>
        {
            row["Abilities"] = ShieldBoost();
            row["Abilities"]![0]!["AbilityId"] = "psionic_drain";
        }, "targeted ability");
        Reject(row => row["Drops"]![0]!["ItemId"] = "ion_thruster", "nonresource drop");
    }

    [Test]
    public void EnemyCombatLimitsAreEnforcedDuringLoading()
    {
        Reject(row => row["Drops"]![0]!["Quantity"] = int.MaxValue, "excessive loot");
        Reject(row => row["RechargeTime"] = 0, "shield recharge");
        Reject(row => row["Weapon"]!["DeliveryType"] = "Projectile", "unsupported delivery");
        Reject(row => row["Weapon"]!["AttackSpeed"] = 61, "faster than simulation");
    }

    private static void Reject(Action<JObject> change, string reason)
    {
        var error = Assert.Catch<ArgumentException>(() => Edit(change), reason);
        Assert.That(error!.Message, Does.Contain("enemies.yml"), reason);
    }

    [Test]
    public void AmmunitionLoadsItsMagazineAndReloadTime()
    {
        Reject(row => row["Weapon"]!["AmmoCapacity"] = 60, "energy weapon with magazine");
        Reject(row => row["Weapon"]!["SupplyMode"] = "Ammunition", "missing magazine and reload time");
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
