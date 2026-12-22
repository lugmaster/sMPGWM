using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.CombatSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.WeaponSystem;

namespace sMPGWM.Tests.FileLoader;

public sealed class DamageSourceTests
{
    [TestCase("laser", "laser", 1, 1, 0)]
    [TestCase("vulcan", "kinetic", 1, 1, 0)]
    [TestCase("hercules", "armor_piercing", .8, 1, 15)]
    [TestCase("plasma", "plasma", 1.25, .75, 0)]
    public void PlayerWeaponsUseTheirDamageSourceAcrossTiers(string family, string source, double shield, double hull,
        double penetration)
    {
        var data = GameplayTestData.Load();
        for (var tier = 1; tier <= 5; tier++)
        {
            var id = family + "_mk" + tier;
            var weapon = (WeaponItemDefinition)data.Items.GetById(id);
            Assert.That(weapon.DamageSource, Is.EqualTo(source), id);
            Assert.That(weapon.AllowArmorPenetrationModifiers, Is.True, id);
            Assert.That(WeaponValueResolver.Resolve(weapon).DamageRequest,
                Is.EqualTo(new DamageRequest(weapon.Damage, shield, hull, penetration)), id);
        }
    }

    [TestCase("alien_frigate", "armor_piercing", 15)]
    [TestCase("alien_destroyer", "explosive", 0)]
    public void EnemyCannonsAndRocketsUseDistinctDamageSources(string family, string source, double penetration)
    {
        var data = GameplayTestData.Load();
        for (var tier = 1; tier <= 5; tier++)
        {
            var id = tier == 1 ? family : family + "_t" + tier;
            var weapon = data.Ships.GetById(id).Enemy!.Weapon;
            Assert.That(weapon.DamageSource, Is.EqualTo(source), id);
            Assert.That(WeaponValueResolver.Resolve(weapon).DamageRequest,
                Is.EqualTo(new DamageRequest(weapon.Damage, .8, 1, penetration)), id);
        }
    }

    [Test]
    public void EnemyHitscanAndProjectileWeaponsCanUseTheSameDamageSource()
    {
        var data = GameplayTestData.Load(edit: (file, document) =>
        {
            if (file != "enemies.yml") return;
            foreach (var enemy in document["Enemies"]!)
                enemy["Weapon"]!["DamageSource"] = "plasma";
        });
        foreach (var id in new[] { "alien_fighter", "alien_frigate" })
        {
            var weapon = data.Ships.GetById(id).Enemy!.Weapon;
            var shot = WeaponValueResolver.Resolve(weapon).DamageRequest;
            Assert.That(shot, Is.EqualTo(new DamageRequest(weapon.Damage, 1.25, .75, 0)), id);
        }
    }

    [TestCase("ShieldDamageMultiplier")]
    [TestCase("HullDamageMultiplier")]
    [TestCase("ArmorPenetrationPercent")]
    [TestCase("AllowArmorPenetrationModifiers")]
    public void EverySourceRequiresExplicitDamageSettings(string field)
    {
        var error = Assert.Throws<CatalogueLoadException>(() => GameplayTestData.Load(edit: (file, document) =>
        {
            if (file != "damage_sources.yml") return;
            GameplayTestData.Find((JArray)document["DamageSources"]!, "kinetic").Remove(field);
        }));
        Assert.That(error!.CatalogueSource.FileName, Is.EqualTo("damage_sources.yml"));
        Assert.That(error.Message, Does.Contain(field));
    }

    [TestCase("ShieldDamageMultiplier", -1)]
    [TestCase("HullDamageMultiplier", 0)]
    [TestCase("ArmorPenetrationPercent", -1)]
    [TestCase("ArmorPenetrationPercent", 101)]
    [TestCase("ArmorPenetrationPercent", double.NaN)]
    public void InvalidDamageSourceIsRejectedBeforeBinding(string field, double value)
    {
        var data = GameplayTestData.Read("damage_sources.yml", "damage_source_schema.yml");
        var source = GameplayTestData.Find((JArray)data["DamageSources"]!, "kinetic");
        source[field] = value;
        var error = Assert.Throws<ArgumentException>(() => DamageSourceDefinition.Parse(source));
        Assert.That(error!.Message, Does.Contain(field));
    }
}
