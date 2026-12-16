using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.CombatSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.WeaponSystem;

namespace sMPGWM.Tests.FileLoader;

public sealed class DamageSourceTests
{
    [Test]
    public void WeaponInteractionDependsOnSourceAndDelivery()
    {
        var data = GameplayTestData.Load();
        foreach (var (id, shield, hull, penetration) in new[]
        {
            ("laser_mk1", 1d, 1d, 0), ("vulcan_mk1", 1d, 1d, 0),
            ("hercules_mk1", .8, 1d, 15), ("hercules_mk5", .8, 1d, 15),
            ("plasma_mk1", 1.25, .75, 0), ("plasma_mk5", 1.25, .75, 0)
        })
        {
            var weapon = (WeaponItemDefinition)data.Items.GetById(id);
            Assert.That(weapon.ShieldDamageMultiplier, Is.EqualTo(shield), id);
            Assert.That(weapon.HullDamageMultiplier, Is.EqualTo(hull), id);
            Assert.That(weapon.ArmorPenetrationPercent, Is.EqualTo(penetration), id);
        }
        Assert.That(data.DamageSources.GetById("plasma").Interaction(WeaponDeliveryType.Projectile), Is.EqualTo((1d, 1d, 0d)));
    }

    [Test]
    public void EnemyDamageUsesPlasmaInteractionIndependentlyOfPresentation()
    {
        var data = GameplayTestData.Load(edit: (file, document) =>
        {
            if (file == "enemies.yml") document["Enemies"]![0]!["Weapon"]!["DamageSource"] = "plasma";
        });
        var weapon = data.Ships.GetById("alien_fighter").Enemy!.Weapon;
        var shot = WeaponValueResolver.Resolve(weapon).DamageRequest;
        Assert.That(shot, Is.EqualTo(new DamageRequest(weapon.Damage, 1.25, .75, 0)));
    }

    [Test]
    public void DuplicateDeliveriesAreRejectedByTheSourceCatalogue()
    {
        var error = Assert.Throws<CatalogueLoadException>(() => GameplayTestData.Load(edit: (file, document) =>
        {
            if (file != "damage_sources.yml") return;
            var source = GameplayTestData.Find((JArray)document["DamageSources"]!, "physical");
            var rules = (JArray)source["WeaponInteractions"]!;
            rules.Add(rules[0].DeepClone());
        }));
        Assert.That(error!.CatalogueSource.FileName, Is.EqualTo("damage_sources.yml"));
        Assert.That(error.Message, Does.Contain("duplicate interaction"));
    }

    [TestCase("ShieldDamageMultiplier", 0)]
    [TestCase("ShieldDamageMultiplier", -1)]
    [TestCase("ShieldDamageMultiplier", double.PositiveInfinity)]
    [TestCase("HullDamageMultiplier", 0)]
    [TestCase("HullDamageMultiplier", -1)]
    [TestCase("HullDamageMultiplier", double.PositiveInfinity)]
    [TestCase("ArmorPenetrationPercent", double.NaN)]
    public void InvalidInteractionIsRejectedBeforeBinding(string field, double value)
    {
        var data = GameplayTestData.Read("damage_sources.yml", "damage_source_schema.yml");
        var source = GameplayTestData.Find((JArray)data["DamageSources"]!, "physical");
        source["WeaponInteractions"]![0]![field] = value;
        var error = Assert.Throws<ArgumentException>(() => DamageSourceDefinition.Parse(source));
        Assert.That(error!.Message, Does.Contain(field));
    }
}
