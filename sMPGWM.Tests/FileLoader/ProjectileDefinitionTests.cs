using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.ProjectileSystem;
using sMPGWM.Scripts.WeaponSystem;

namespace sMPGWM.Tests.FileLoader;

public sealed class ProjectileDefinitionTests
{
    [TestCase(false)]
    [TestCase(true)]
    public void LaunchersUseTheirRocketGuidanceAndSupplyTheirOwnExplosiveDamage(bool hazardous)
    {
        var data = GameplayTestData.Load();
        int[] damageByTier = [120, 190, 276, 378, 496];
        for (var tier = 1; tier <= damageByTier.Length; tier++)
        {
            var launcher = (WeaponItemDefinition)data.Items.GetById((hazardous ? "hazardous_" : "") + "rocket_launcher_mk" + tier);
            var rocket = data.Projectiles.GetById(hazardous ? "hazardous_rocket" : "standard_rocket");
            var damage = damageByTier[tier - 1] * (hazardous ? .75 : 1);
            Assert.That(launcher.Tier, Is.EqualTo(tier));
            Assert.That(launcher.CategoryId, Is.EqualTo("medium_weapon"));
            Assert.That(launcher.Projectile, Is.SameAs(rocket));
            Assert.That(launcher.Presentation.Id, Is.EqualTo("rocket_standard"));
            Assert.That(launcher.Supply, Is.EqualTo(new AmmunitionSupplyDefinition(1, 2000)));
            Assert.That(rocket.Flight.Guidance, Is.EqualTo(new ProjectileGuidance(90, 60)));
            Assert.That(rocket.Flight.Collision, Is.EqualTo(ProjectileCollision.FirstTargetShipOrWorld));
            Assert.That(rocket.Flight.ExpireWithoutImpact, Is.EqualTo(ProjectileExpiration.Discard));
            Assert.That(launcher.DamageSource, Is.EqualTo("explosive"));
            Assert.That(launcher.AllowArmorPenetrationModifiers, Is.False);
            Assert.That(rocket.BlastRadius, Is.EqualTo(100));
            Assert.That(rocket.Abilities, Has.Length.EqualTo(hazardous ? 1 : 0));
            if (hazardous)
            {
                Assert.That(rocket.Abilities[0].AbilityId, Is.EqualTo("infection"));
                Assert.That(rocket.Abilities[0].CooldownTicks, Is.Zero);
                Assert.That(rocket.Abilities[0].Costs, Is.Empty);
            }
            var plan = WeaponDefinitionCompiler.Prepare(launcher)!;
            Assert.That(plan.ProjectileSpeed, Is.EqualTo(750));
            Assert.That(launcher.Range, Is.EqualTo(double.PositiveInfinity));
            Assert.That(plan.FlightDurationTicks, Is.EqualTo(180));
            var values = WeaponValueResolver.Resolve(launcher);
            Assert.That(values.Damage, Is.EqualTo(damage));
            Assert.That(values.SustainedDps, Is.EqualTo(damage / 2d));
            Assert.That(values.ShieldDamageMultiplier, Is.EqualTo(.8));
            Assert.That(values.HullDamageMultiplier, Is.EqualTo(1));
            Assert.That(values.ArmorPenetrationPercent, Is.Zero);
        }
    }

    [Test]
    public void FlightImpactAndDamageAreIndependentlyComposable()
    {
        var original = GameplayTestData.Load().Projectiles;
        var data = GameplayTestData.Load(edit: (file, document) =>
        {
            if (file == "projectile_definitions.yml")
            {
                var rows = (JArray)document["ProjectileDefinitions"]!;
                var rocket = GameplayTestData.Find(rows, "standard_rocket");
                GameplayTestData.Find(rows, "heavy_canon_standard")["Guidance"] = rocket["Guidance"];
                rocket.Remove("Guidance");
                rocket["Speed"] = 600;
                rocket["MaxLifetimeMs"] = 2000;
            }
            if (file == "medium_weapon.yml")
                GameplayTestData.Find((JArray)document["Items"]!, "rocket_launcher_mk1")["DamageSource"] = "plasma";
            if (file == "damage_sources.yml")
            {
                var plasma = GameplayTestData.Find((JArray)document["DamageSources"]!, "plasma");
                plasma["ShieldDamageMultiplier"] = 1.5;
                plasma["HullDamageMultiplier"] = .9;
            }
        });
        var launcher = (WeaponItemDefinition)data.Items.GetById("rocket_launcher_mk1");
        Assert.That(launcher.Projectile!.Flight.Guidance, Is.Null);
        var plan = WeaponDefinitionCompiler.Prepare(launcher)!;
        Assert.That(plan.ProjectileSpeed, Is.EqualTo(600));
        Assert.That(plan.FlightDurationTicks, Is.EqualTo(120));
        Assert.That(data.Projectiles.GetById("hazardous_rocket").Flight,
            Is.EqualTo(original.GetById("hazardous_rocket").Flight));
        Assert.That(launcher.DamageSource, Is.EqualTo("plasma"));
        Assert.That(launcher.AllowArmorPenetrationModifiers, Is.True);
        Assert.That(launcher.Projectile.BlastRadius, Is.EqualTo(original.GetById("standard_rocket").BlastRadius));
        Assert.That(launcher.ShieldDamageMultiplier, Is.EqualTo(1.5));
        Assert.That(launcher.HullDamageMultiplier, Is.EqualTo(.9));
        var cannon = (WeaponItemDefinition)data.Items.GetById("hercules_mk1");
        var guidance = original.GetById("standard_rocket").Flight.Guidance;
        Assert.That(cannon.Projectile!.Flight, Is.EqualTo(original.GetById("heavy_canon_standard").Flight with { Guidance = guidance }));
        Assert.That(cannon.Projectile.BlastRadius, Is.Zero);
        Assert.That(cannon.Damage, Is.EqualTo(350));
    }

    [TestCase("Guidance.BreakAngleDegrees", 181)]
    [TestCase("Speed", 1e20)]
    [TestCase("MaxLifetimeMs", 0)]
    [TestCase("BlastRadius", 0)]
    public void InvalidProjectileValuesAreRejectedAtTheirSource(string field, double value)
    {
        var error = Assert.Catch<ArgumentException>(() => GameplayTestData.Load(edit: (file, document) =>
        {
            if (file != "projectile_definitions.yml") return;
            var rocket = GameplayTestData.Find((JArray)document["ProjectileDefinitions"]!, "standard_rocket");
            rocket.SelectToken(field)!.Replace(new JValue(value));
        }));
        Assert.That(error!.Message, Does.Contain("projectile_definitions.yml"));
    }

    [TestCase("Collision", "Piercing")]
    [TestCase("ExpireWithoutImpact", "Detonate")]
    public void UnsupportedProjectileBehavioursFailAtLoad(string field, string value)
    {
        var error = Assert.Throws<NotImplementedException>(() => GameplayTestData.Load(edit: (file, document) =>
        {
            if (file != "projectile_definitions.yml") return;
            GameplayTestData.Find((JArray)document["ProjectileDefinitions"]!, "standard_rocket")[field] = value;
        }));
        Assert.That(error!.Message, Does.Contain("standard_rocket").And.Contain(field).And.Contain(value));
    }

    [TestCase("Speed")]
    [TestCase("MaxLifetimeMs")]
    [TestCase("Collision")]
    [TestCase("ExpireWithoutImpact")]
    public void EveryProjectileRequiresItsOwnFlightSettings(string field)
    {
        var error = Assert.Catch<ArgumentException>(() => GameplayTestData.Load(edit: (file, document) =>
        {
            if (file != "projectile_definitions.yml") return;
            GameplayTestData.Find((JArray)document["ProjectileDefinitions"]!, "heavy_canon_standard").Remove(field);
        }));
        Assert.That(error!.Message, Does.Contain("projectile_definitions.yml").And.Contain(field));
    }

    [Test]
    public void ProjectileCanDeliverASupportEffectToItsEligibleRecipients()
    {
        var data = GameplayTestData.Load(edit: (file, document) =>
        {
            if (file != "projectile_definitions.yml") return;
            var rocket = GameplayTestData.Find((JArray)document["ProjectileDefinitions"]!, "hazardous_rocket");
            rocket["Abilities"]![0]!["AbilityId"] = "shieldCapacityBoost";
        });
        Assert.That(data.Projectiles.GetById("hazardous_rocket").Abilities[0].AbilityId, Is.EqualTo("shieldCapacityBoost"));
    }

    [TestCase("shieldBlock")]
    [TestCase("disruptiveExplosion")]
    [TestCase("launchShockwave")]
    public void ImpactsCannotRequireASecondSelectionOrLoopThroughLaunches(string ability)
    {
        var error = Assert.Catch<ArgumentException>(() => GameplayTestData.LoadWithProjectileAbility(edit: (file, document) =>
        {
            if (file != "projectile_definitions.yml") return;
            var projectile = GameplayTestData.Find((JArray)document["ProjectileDefinitions"]!, "shockwave");
            projectile["Abilities"]![0]!["AbilityId"] = ability;
        }));
        Assert.That(error!.Message, Does.Contain("shockwave"));
    }
}
