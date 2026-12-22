using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;

namespace sMPGWM.Tests.FileLoader;

public sealed class WeaponArchetypeTests
{
    [Test]
    public void OneBonusAppliesAcrossTiersAndExcludesHeavyWeapons()
    {
        var data = GameplayTestData.Load(edit: (file, document) =>
        {
            if (file == "weapon_archetypes.yml")
                GameplayTestData.Find((JArray)document["WeaponArchetypes"]!, "Laser")["SetBonusPercent"] = 17.5;
        });
        WeaponItemDefinition Weapon(string id) => (WeaponItemDefinition)data.Items.GetById(id);
        Assert.That(Weapon("laser_mk1").SetBonusPercent, Is.EqualTo(17.5));
        Assert.That(Weapon("laser_mk5").SetBonusPercent, Is.EqualTo(17.5));
        Assert.That(Weapon("vulcan_mk1").SetBonusPercent, Is.EqualTo(10));
        var heavy = Weapon("hercules_mk1");
        Assert.That(heavy.SetBonusPercent, Is.Zero);
        Assert.That(heavy.CanPairWith(heavy), Is.False);
    }

    [TestCase("missing")]
    [TestCase("negative")]
    [TestCase("unknown")]
    public void InvalidBonusOrReferenceFailsAtLoad(string invalid)
    {
        var error = Assert.Throws<CatalogueLoadException>(() => GameplayTestData.Load(edit: (file, document) =>
        {
            if (file != "weapon_archetypes.yml") return;
            var laser = GameplayTestData.Find((JArray)document["WeaponArchetypes"]!, "Laser");
            if (invalid == "missing") laser.Remove("SetBonusPercent");
            if (invalid == "negative") laser["SetBonusPercent"] = -1;
            if (invalid == "unknown") laser["Id"] = "laser";
        }));
        Assert.That(error!.Message, Does.Contain(invalid == "unknown" ? "Archetype" : "SetBonusPercent"));
    }

    [TestCase("PrimaryWeapons")]
    [TestCase("SecondaryWeapons")]
    public void MixedArchetypeLoadoutIsRejected(string group)
    {
        var error = Assert.Catch<ArgumentException>(() => GameplayTestData.Load(edit: (file, document) =>
        {
            if (file != "loadouts.yml") return;
            var starter = GameplayTestData.Find((JArray)document["Loadouts"]!, "starter");
            ((JArray)starter["Equipment"]!).Add(new JObject { ["Slot"] = "weapon_2", ["ItemId"] = "laser_mk1" });
            starter[group] = new JArray("weapon_1", "weapon_2");
        }));
        Assert.That(error!.Message, Does.Contain("archetypes"));
    }
}
