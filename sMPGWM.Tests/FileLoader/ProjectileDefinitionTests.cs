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
    public void AllLaunchersShareGuidanceButSupplyTheirOwnPhysicalDamage(bool hazardous)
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
            Assert.That(rocket.Flight, Is.SameAs(data.Projectiles.GetById("standard_rocket").Flight));
            Assert.That(launcher.DamageSource, Is.EqualTo("physical"));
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
            Assert.That(values.ArmorPenetrationPercent, Is.EqualTo(15));
        }
    }

    [Test]
    public void FlightImpactAndDamageAreIndependentlyComposable()
    {
        var data = GameplayTestData.Load(edit: (file, document) =>
        {
            if (file == "projectile_definitions.yml")
            {
                var rows = (JArray)document["ProjectileDefinitions"]!;
                GameplayTestData.Find(rows, "standard_rocket")["FlightId"] = "unguided";
                GameplayTestData.Find(rows, "heavy_canon_standard")["FlightId"] = "guided_rocket";
            }
            if (file == "medium_weapon.yml")
                GameplayTestData.Find((JArray)document["Items"]!, "rocket_launcher_mk1")["DamageSource"] = "plasma";
            if (file == "damage_sources.yml")
            {
                var plasma = GameplayTestData.Find((JArray)document["DamageSources"]!, "plasma");
                ((JArray)plasma["WeaponInteractions"]!).Add(new JObject
                {
                    ["DeliveryType"] = "Projectile", ["ShieldDamageMultiplier"] = 1.5,
                    ["HullDamageMultiplier"] = .9, ["ArmorPenetrationPercent"] = 0
                });
            }
        });
        var launcher = (WeaponItemDefinition)data.Items.GetById("rocket_launcher_mk1");
        Assert.That(launcher.Projectile!.Flight.Guidance, Is.Null);
        Assert.That(launcher.DamageSource, Is.EqualTo("plasma"));
        Assert.That(launcher.ShieldDamageMultiplier, Is.EqualTo(1.5));
        Assert.That(launcher.HullDamageMultiplier, Is.EqualTo(.9));
        var cannon = (WeaponItemDefinition)data.Items.GetById("hercules_mk1");
        Assert.That(cannon.Projectile!.Flight.Guidance, Is.Not.Null);
        Assert.That(cannon.Projectile.BlastRadius, Is.Zero);
        Assert.That(cannon.Damage, Is.EqualTo(350));
    }

    [TestCase("Guidance", "TurnRateDegreesPerSecond", 0)]
    [TestCase("Guidance", "BreakAngleDegrees", -1)]
    [TestCase("Guidance", "BreakAngleDegrees", 181)]
    [TestCase("Guidance", "TurnRateDegreesPerSecond", 1e40)]
    [TestCase("Projectile", "BlastRadius", 0)]
    [TestCase("Projectile", "BlastRadius", 1e20)]
    [TestCase("Projectile", "FlightId", "missing")]
    [TestCase("Projectile", "AreaDamage", true)]
    [TestCase("Projectile", "Speed", 800)]
    public void InvalidProjectileBlocksAreRejectedAtTheirSource(string block, string field, object value)
    {
        var error = Assert.Catch<ArgumentException>(() => GameplayTestData.Load(edit: (file, document) =>
        {
            if (file != "projectile_definitions.yml") return;
            var owner = block == "Guidance" ? GameplayTestData.Find((JArray)document["Flights"]!, "guided_rocket")["Guidance"]!
                : GameplayTestData.Find((JArray)document["ProjectileDefinitions"]!, "standard_rocket");
            owner[field] = new JValue(value);
        }));
        Assert.That(error!.Message, Does.Contain("projectile_definitions.yml"));
    }

    [Test]
    public void ProjectileCanDeliverASupportEffectToItsEligibleRecipients()
    {
        var data = GameplayTestData.Load(edit: (file, document) =>
        {
            if (file != "projectile_definitions.yml") return;
            var emp = GameplayTestData.Find((JArray)document["ProjectileDefinitions"]!, "empBall");
            emp["Abilities"]![0]!["AbilityId"] = "shieldCapacityBoost";
        });
        Assert.That(data.Projectiles.GetById("empBall").Abilities[0].AbilityId, Is.EqualTo("shieldCapacityBoost"));
    }

    [TestCase("shieldBlock")]
    [TestCase("psionic_drain")]
    [TestCase("disruptiveExplosion")]
    [TestCase("unknownSkill")]
    public void ImpactsCannotRequireASecondSelectionOrLoopThroughLaunches(string ability)
    {
        var error = Assert.Catch<ArgumentException>(() => GameplayTestData.Load(edit: (file, document) =>
        {
            if (file != "projectile_definitions.yml") return;
            var emp = GameplayTestData.Find((JArray)document["ProjectileDefinitions"]!, "empBall");
            emp["Abilities"]![0]!["AbilityId"] = ability;
        }));
        Assert.That(error!.Message, Does.Contain("empBall"));
    }
}
