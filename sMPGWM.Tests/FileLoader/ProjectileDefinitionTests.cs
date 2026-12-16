using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.ProjectileSystem;
using sMPGWM.Scripts.WeaponSystem;

namespace sMPGWM.Tests.FileLoader;

public sealed class ProjectileDefinitionTests
{
    [Test]
    public void LauncherTiersUseMatchingRocketsWithPhysicalAreaDamageAndTheirOwnMagazine()
    {
        var data = GameplayTestData.Load();
        int[] damageByTier = [120, 190, 276, 378, 496];
        for (var tier = 1; tier <= damageByTier.Length; tier++)
        {
            var launcher = (WeaponItemDefinition)data.Items.GetById("rocket_launcher_mk" + tier);
            var rocket = data.Projectiles.GetById("rocket_mk" + tier);
            var damage = damageByTier[tier - 1];
            Assert.That(launcher.Tier, Is.EqualTo(tier));
            Assert.That(launcher.CategoryId, Is.EqualTo("medium_weapon"));
            Assert.That(launcher.Projectile, Is.SameAs(rocket));
            Assert.That(launcher.Presentation.Id, Is.EqualTo("rocket_standard"));
            Assert.That(launcher.Supply, Is.EqualTo(new AmmunitionSupplyDefinition(1, 2000)));
            Assert.That(rocket.Guidance, Is.EqualTo(new ProjectileGuidance(90, 60)));
            Assert.That(rocket.AreaDamage, Is.EqualTo(new ProjectileAreaDamage("physical", damage, 100)));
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
    public void AreaDamageAndGuidanceCanBeAuthoredSeparatelyAndUseDifferentDamageSources()
    {
        var data = GameplayTestData.Load(edit: (file, document) =>
        {
            if (file == "projectile_definitions.yml")
            {
                var rows = (JArray)document["ProjectileDefinitions"]!;
                var rocket = GameplayTestData.Find(rows, "rocket_mk1");
                GameplayTestData.Find(rows, "heavy_canon_standard")["Guidance"] = rocket["Guidance"];
                rocket.Remove("Guidance");
                rocket["AreaDamage"]!["DamageSource"] = "plasma";
            }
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
        Assert.That(launcher.Projectile!.Guidance, Is.Null);
        Assert.That(launcher.DamageSource, Is.EqualTo("plasma"));
        Assert.That(launcher.ShieldDamageMultiplier, Is.EqualTo(1.5));
        Assert.That(launcher.HullDamageMultiplier, Is.EqualTo(.9));
        var cannon = (WeaponItemDefinition)data.Items.GetById("hercules_mk1");
        Assert.That(cannon.Projectile!.Guidance, Is.Not.Null);
        Assert.That(cannon.Projectile.AreaDamage, Is.Null);
        Assert.That(cannon.Damage, Is.EqualTo(350));
    }

    [TestCase("Guidance", "TurnRateDegreesPerSecond", 0)]
    [TestCase("Guidance", "BreakAngleDegrees", -1)]
    [TestCase("Guidance", "BreakAngleDegrees", 181)]
    [TestCase("Guidance", "TurnRateDegreesPerSecond", 1e40)]
    [TestCase("AreaDamage", "Radius", 0)]
    [TestCase("AreaDamage", "Radius", 1e20)]
    [TestCase("AreaDamage", "Damage", -1)]
    [TestCase("AreaDamage", "DamageSource", "missing")]
    public void InvalidProjectileBlocksAreRejectedAtTheirSource(string block, string field, object value)
    {
        var error = Assert.Throws<CatalogueLoadException>(() => GameplayTestData.Load(edit: (file, document) =>
        {
            if (file != "projectile_definitions.yml") return;
            var rocket = GameplayTestData.Find((JArray)document["ProjectileDefinitions"]!, "rocket_mk1");
            rocket[block]![field] = new JValue(value);
        }));
        Assert.That(error!.CatalogueSource.FileName, Is.EqualTo("projectile_definitions.yml"));
    }
}
