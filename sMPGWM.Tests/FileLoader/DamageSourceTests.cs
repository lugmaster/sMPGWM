using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.CombatSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;

namespace sMPGWM.Tests.FileLoader;

public sealed class DamageSourceTests
{
    [Test]
    public void WeaponInteractionDependsOnSourceAndDelivery()
    {
        var data = GameplayTestData.Load();
        foreach (var id in new[] { "laser_mk1", "vulcan_mk1", "hercules_mk1", "hercules_mk5" })
        {
            var weapon = (WeaponItemDefinition)data.Items.GetById(id);
            var projectile = weapon.DeliveryType == WeaponDeliveryType.Projectile;
            Assert.That(weapon.ShieldDamageMultiplier, Is.EqualTo(projectile ? .8 : 1), id);
            Assert.That(weapon.ArmorPenetrationPercent, Is.EqualTo(projectile ? 15 : 0), id);
        }
        Assert.That(data.DamageSources.GetById("laser").Interaction(WeaponDeliveryType.Projectile), Is.EqualTo((1d, 0d)));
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
