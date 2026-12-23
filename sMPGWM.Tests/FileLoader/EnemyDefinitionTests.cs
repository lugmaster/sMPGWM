using Godot;
using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.CombatSystem;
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
            Assert.That(enemy.Stats.ShieldRegenerationPerSecond, Is.EqualTo(source.Value<double>("ShieldRegenerationPerSecond")));
            Assert.That(enemy.Stats.ShieldRecoveryPerSecond, Is.EqualTo(source.Value<double>("ShieldRecoveryPerSecond")));
            Assert.That(enemy.Stats.ShieldRecoveryPerSecond, Is.EqualTo(enemy.Stats.ShieldRegenerationPerSecond * 2));
            Assert.That(enemy.Stats.EnergyPerShieldPoint, Is.EqualTo(source.Value<double>("EnergyPerShieldPoint")));
            Assert.That(enemy.Stats.DownTime, Is.EqualTo(source.Value<double>("DownTime")));
            Assert.That(enemy.Stats.EnergyProduction, Is.EqualTo(source.Value<double>("EnergyRegenerationPerSecond")));
            Assert.That(enemy.Stats.EnergyConsumption, Is.Zero);
            Assert.That(enemy.Stats.EnergyStorage, Is.EqualTo(source.Value<double>("EnergyStorage")));
            Assert.That(enemy.Abilities, Has.Count.EqualTo(((JArray)source["Abilities"]!).Count));
            Assert.That(enemy.Drops, Is.EqualTo(new[] { new EnemyDrop("iron_ore", 1) }));
            Assert.That(enemy.Weapon, Is.EqualTo(new EnemyWeaponDefinition(WeaponDeliveryType.HitScan,
                EnemyWeaponSupplyMode.Energy, data.WeaponPresentations.GetById("laser_standard"), "laser", 2.3, 10, 650, 0)
                { EnergyPerShot = 2, Targets = TargetCategories.Enemy }));
            Assert.That(ship.Mechanical, Is.True);
        });
    }

    [Test]
    public void AlienCombatRangesMatchEachAuthoredTier()
    {
        var ships = GameplayTestData.Load().Ships;
        var source = GameplayTestData.Read("enemies.yml", "enemies.schema.yml");
        foreach (var row in (JArray)source["Enemies"]!)
        {
            var shipId = row.Value<string>("Name")!;
            var enemy = ships.GetById(shipId).Enemy!;
            Assert.That(enemy.Weapon.Range, Is.EqualTo(row["Weapon"]!.Value<double>("Range")), shipId);
            Assert.That(enemy.EngagementRange, Is.EqualTo(row.Value<float>("engage_range")), shipId);
            Assert.That(enemy.RetreatRange, Is.EqualTo(row.Value<float>("retreat_range")), shipId);
            Assert.That(enemy.BrakeRelativeToTarget, Is.EqualTo(row.Value<bool>("BrakeRelativeToTarget")), shipId);
        }
    }

    [TestCase("alien_fighter")]
    [TestCase("alien_frigate")]
    [TestCase("alien_destroyer")]
    public void AlienTiersKeepTheirMountsAndIncreaseInStrength(string id)
    {
        var ships = GameplayTestData.Load().Ships;
        var first = ships.GetById(id);
        var previous = first.Enemy!;
        Assert.That(previous.Tier, Is.EqualTo(1));
        for (var tier = 2; tier <= 5; tier++)
        {
            var ship = ships.GetById($"{id}_t{tier}");
            var enemy = ship.Enemy!;
            Assert.That(ship.Presentation, Is.SameAs(first.Presentation));
            Assert.That(ship.Turrets, Is.EqualTo(first.Turrets));
            Assert.That(enemy.Weapon.Presentation, Is.SameAs(previous.Weapon.Presentation));
            Assert.That(enemy.Weapon.Projectile, Is.SameAs(previous.Weapon.Projectile));
            Assert.That(enemy.Weapon.AffectedTargets, Is.EqualTo(previous.Weapon.AffectedTargets));
            Assert.That(enemy.Tier, Is.EqualTo(tier));
            Assert.That(enemy.Stats.HealthCapacity, Is.GreaterThan(previous.Stats.HealthCapacity));
            Assert.That(enemy.Stats.Armor, Is.GreaterThan(previous.Stats.Armor));
            Assert.That(enemy.Stats.ShieldCapacity, Is.GreaterThan(previous.Stats.ShieldCapacity));
            Assert.That(enemy.Weapon.Damage, Is.GreaterThan(previous.Weapon.Damage));
            Assert.That(enemy.Drops[0].Quantity, Is.GreaterThan(previous.Drops[0].Quantity));
            previous = enemy;
        }
    }

    [Test]
    public void AlienFrigateMountsOnePlasmaTurretAtTheCenterOfFourPixels()
    {
        var ship = GameplayTestData.Load().Ships.GetById("alien_frigate");
        var hull = ship.Presentation;
        var center = new Vector2(47.5f, 31.5f);
        Assert.That(hull.TexturePath, Is.EqualTo("res://assets/mocks/alien_frigate.png"));
        Assert.That(hull.ColliderType, Is.EqualTo("generated"));
        Assert.That(hull.Thrusters, Is.EqualTo(new[]
        {
            (new Vector2(10, 20), new Vector2(10, 26)), (new Vector2(10, 37), new Vector2(10, 43))
        }));
        Assert.That(hull.TurretPoints, Is.EqualTo(new[] { new Vector2(58.5f, 31.5f) - center }));
        Assert.That(ship.Turrets, Has.Count.EqualTo(1));
        var turret = ship.Turrets[0];
        Assert.That(turret.TurretPresentation.Id, Is.EqualTo("gun_tower"));
        Assert.That(turret.Presentation.Id, Is.EqualTo("plasma_standard"));
        Assert.That(turret.DamageSource, Is.EqualTo("plasma"));
        Assert.That(turret.DamageRequest, Is.EqualTo(new DamageRequest(15, 1.25, .75, 0)));
        Assert.That(turret.AttackSpeed, Is.EqualTo(4));
        Assert.That(turret.Range, Is.EqualTo(800));
        Assert.That(turret.EnergyPerShot, Is.EqualTo(5));
        Assert.That(hull.WeaponFixturePoints, Is.EqualTo(new[] { new Vector2(90, 19) - center, new Vector2(90, 44) - center }));
        Assert.That(ship.Enemy!.Weapon.Projectile!.Id, Is.EqualTo("heavy_canon_standard"));
        Assert.That(ship.Enemy.Weapon.AffectedTargets, Is.EqualTo(TargetCategories.None));
    }

    [Test]
    public void AlienDestroyerMountsTwinLaserTurretsAndOneRocketLauncher()
    {
        var ship = GameplayTestData.Load().Ships.GetById("alien_destroyer");
        var hull = ship.Presentation;
        var center = new Vector2(47.5f, 47.5f);
        Assert.That(hull.TexturePath, Is.EqualTo("res://assets/mocks/alien_destroyer.png"));
        Assert.That(hull.ColliderType, Is.EqualTo("generated"));
        Assert.That(hull.Thrusters, Is.EqualTo(new[]
        {
            (new Vector2(0, 35), new Vector2(0, 41)), (new Vector2(0, 44), new Vector2(0, 51)),
            (new Vector2(0, 54), new Vector2(0, 60))
        }));
        Assert.That(hull.TurretPoints, Is.EqualTo(new[] { new Vector2(46, 37) - center, new Vector2(46, 58) - center }));
        Assert.That(ship.Turrets, Has.Count.EqualTo(2));
        Assert.That(ship.Turrets[0], Is.EqualTo(ship.Turrets[1]));
        var turret = ship.Turrets[0];
        Assert.That(turret.TurretPresentation.Id, Is.EqualTo("gun_tower"));
        Assert.That(turret.Presentation.Id, Is.EqualTo("laser_standard"));
        Assert.That(turret.DamageSource, Is.EqualTo("laser"));
        Assert.That(turret.DamageRequest, Is.EqualTo(DamageRequest.Neutral(6)));
        Assert.That(turret.AttackSpeed, Is.EqualTo(5));
        Assert.That(turret.Range, Is.EqualTo(1200));
        Assert.That(turret.EnergyPerShot, Is.EqualTo(2));
        Assert.That(hull.WeaponFixturePoints, Is.EqualTo(new[] { new Vector2(88, 33) - center, new Vector2(88, 62) - center }));
        Assert.That(ship.Enemy!.Weapon.Projectile!.Id, Is.EqualTo("standard_rocket"));
        Assert.That(ship.Enemy.Weapon.AffectedTargets, Is.EqualTo(TargetCategories.Enemy));
    }

    [TestCase("alien_fighter", "alien_frigate")]
    [TestCase("alien_frigate", "alien_destroyer")]
    public void LargerAlienShipsTradeAgilityForDurability(string lighter, string heavier)
    {
        var data = GameplayTestData.Load();
        for (var tier = 1; tier <= 5; tier++)
        {
            var suffix = tier == 1 ? "" : $"_t{tier}";
            var light = data.Ships.GetById(lighter + suffix).Enemy!.Stats;
            var heavy = data.Ships.GetById(heavier + suffix).Enemy!.Stats;
            var lightClass = data.MassClasses.Resolve((float)light.Mass);
            var heavyClass = data.MassClasses.Resolve((float)heavy.Mass);
            Assert.That(heavy.Speed, Is.LessThan(light.Speed));
            Assert.That(heavy.RotationSpeed * heavyClass.RotationFactor, Is.LessThan(light.RotationSpeed * lightClass.RotationFactor));
            Assert.That(heavy.Acceleration * heavyClass.AccelerationFactor, Is.LessThan(light.Acceleration * lightClass.AccelerationFactor));
            Assert.That(heavy.HealthCapacity, Is.GreaterThan(light.HealthCapacity));
            Assert.That(heavy.ShieldCapacity, Is.GreaterThan(light.ShieldCapacity));
        }
    }

    [Test]
    public void EnemyDetectionAndRetreatCanBeTunedIndependentlyOfWeaponRange()
    {
        var data = Edit(row =>
        {
            row["engage_range"] = 520.5;
            row["retreat_range"] = 1000;
            row["BrakeRelativeToTarget"] = true;
        });
        var enemy = data.Ships.GetById("alien_fighter").Enemy!;
        Assert.That(enemy.EngagementRange, Is.EqualTo(520.5f));
        Assert.That(enemy.RetreatRange, Is.EqualTo(1000));
        Assert.That(enemy.BrakeRelativeToTarget, Is.True);
        Assert.That(enemy.Weapon.Range, Is.EqualTo(650));
        Assert.That(data.Ships.GetById("alien_fighter_t2").Enemy!.RetreatRange, Is.EqualTo(800));
    }

    [Test]
    public void EnemyDetectionAndRetreatRequirePositiveOrderedRanges()
    {
        Reject(row => row.Remove("engage_range"), "missing engagement range");
        Reject(row => row.Remove("retreat_range"), "missing retreat range");
        Reject(row => row["engage_range"] = 0, "zero engagement range");
        Reject(row => row["retreat_range"] = -1, "negative retreat range");
        Reject(row => row["retreat_range"] = row.Value<double>("engage_range"), "coincident thresholds");
        Reject(row => row["engage_range"] = row.Value<double>("retreat_range") + 1, "inverted thresholds");
    }

    [Test]
    public void EnemyStandbyConditionIsRequiredForReplication()
    {
        var error = Assert.Throws<CatalogueLoadException>(() => GameplayTestData.Load(edit: (file, document) =>
        {
            if (file == "conditions.yml") GameplayTestData.Find((JArray)document["Conditions"]!, "enemyStandby").Remove();
        }));
        Assert.That(error!.Message, Does.Contain("conditions.yml").And.Contain("enemyStandby"));
    }

    [TestCase("dead")]
    [TestCase("energyDepleted")]
    [TestCase("enemyStandby")]
    public void BehavioursCanCheckButCannotGrantRuntimeOwnedConditions(string id)
    {
        const string schema = "behaviour_schema.yml";
        var document = GameplayTestData.Read("behaviour_definitions.yml", schema);
        var behaviour = GameplayTestData.Find((JArray)document["BehaviourDefinitions"]!, "infection");
        behaviour["BlockedByConditions"] = new JArray(id);
        SchemaAssertions.AssertSchema(document, schema, true);
        behaviour["GrantedConditions"] = new JArray(id);
        SchemaAssertions.AssertSchema(document, schema, false);
        behaviour.Remove("GrantedConditions");
        behaviour["GrantedConditionsAfterFirstTick"] = new JArray(id);
        SchemaAssertions.AssertSchema(document, schema, false);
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
            row["ShieldCapacity"] = row["ShieldRegenerationPerSecond"] = row["ShieldRecoveryPerSecond"] =
                row["EnergyPerShieldPoint"] = row["DownTime"] = 0;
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
        Reject(row => row["ShieldRegenerationPerSecond"] = 0, "shield regeneration");
        Reject(row => row["ShieldRecoveryPerSecond"] = 0, "shield recovery");
        Reject(row => row["EnergyPerShieldPoint"] = -1, "negative shield cost");
        Reject(row => row["EnergyRegenerationPerSecond"] = -1, "negative energy regeneration");
        Reject(row => row["Weapon"]!["DeliveryType"] = "Projectile", "missing projectile");
        Reject(row => row["Weapon"]!["ProjectileId"] = "standard_rocket", "hitscan with projectile");
        Reject(row => row["Weapon"]!["AttackSpeed"] = 61, "faster than simulation");
    }

    [TestCase("RechargeTime")]
    [TestCase("EnergyProduction")]
    [TestCase("EnergyConsumption")]
    public void EnemyStatsRejectObsoleteFields(string field) => Reject(row => row[field] = 0, field);

    [Test]
    public void UnshieldedEnemiesCannotHaveRegenerationCosts()
    {
        Reject(row =>
        {
            row["ShieldCapacity"] = row["ShieldRegenerationPerSecond"] = row["ShieldRecoveryPerSecond"] = row["DownTime"] = 0;
            row["EnergyPerShieldPoint"] = 1;
        }, "energy cost without shields");
    }

    [TestCase("unknown", false, "ProjectileId")]
    [TestCase("standard_rocket", false, "AffectedTargets")]
    [TestCase("heavy_canon_standard", true, "AffectedTargets")]
    public void EnemyProjectilesRequireAValidReferenceAndMatchingBlastTargets(string id, bool area, string field)
    {
        var error = Assert.Throws<CatalogueLoadException>(() => Edit(row =>
        {
            var weapon = row["Weapon"]!;
            weapon["DeliveryType"] = "Projectile";
            weapon["DamageSource"] = "explosive";
            weapon["PresentationId"] = "rocket_standard";
            weapon["ProjectileId"] = id;
            if (area) weapon["AffectedTargets"] = new JArray("Enemy");
        }));
        Assert.That(error!.CatalogueSource, Is.EqualTo(GameplayCatalogueLoader.EnemySource));
        Assert.That(error.Message, Does.Contain(field));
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
            weapon["DamageSource"] = "kinetic";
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
