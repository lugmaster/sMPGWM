using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WeaponSystem;

namespace sMPGWM.Tests.FileLoader;

public sealed class PresentationCatalogueTests
{
    [Test]
    public void NewProfilesResolveForAllWeaponCategoriesEnemiesAndTools()
    {
        var data = GameplayTestData.Load(edit: (file, document) =>
        {
            switch (file)
            {
                case "weapon_presentations.yml":
                    var weapons = (JArray)document["WeaponPresentations"]!;
                    var custom = (JObject)weapons[0]!.DeepClone();
                    custom["Id"] = "burst";
                    custom["FireSoundPath"] = weapons[1]!["FireSoundPath"];
                    custom["TracerShaderPath"] = "res://custom/accent.gdshader";
                    custom["MuzzleAnimation"] = "burst_flash";
                    custom["TracerDurationMs"] = 200;
                    custom.Remove("MuzzleCapacity");
                    weapons.Add(custom);
                    var tools = (JArray)document["ToolPresentations"]!;
                    var beam = (JObject)tools[0]!.DeepClone();
                    beam["Id"] = "pulse";
                    beam["PulseSoundPath"] = custom["FireSoundPath"];
                    tools.Add(beam);
                    break;
                case "heavy_weapon.yml":
                    var heavy = (JObject)document["Items"]![0]!;
                    heavy.Remove("ProjectileId");
                    heavy["DeliveryType"] = "HitScan";
                    heavy["PresentationId"] = "burst";
                    break;
                case "light_weapon.yml" or "medium_weapon.yml":
                    document["Items"]![0]!["PresentationId"] = "burst";
                    break;
                case "enemies.yml":
                    document["Enemies"]![0]!["Weapon"]!["PresentationId"] = "burst";
                    break;
                case "mining_laser.yml" or "repairing_laser.yml":
                    document["Items"]![0]!["PresentationId"] = "pulse";
                    break;
            }
        });

        var burst = data.WeaponPresentations.GetById("burst");
        Assert.That(burst.Index, Is.EqualTo(data.WeaponPresentations.All.Count - 1));
        Assert.That(burst.FireSoundPath, Is.EqualTo(data.WeaponPresentations.GetById("laser_standard").FireSoundPath));
        Assert.That(burst.TracerShaderPath, Is.EqualTo("res://custom/accent.gdshader"));
        Assert.That(burst.MuzzleAnimation, Is.EqualTo("burst_flash"));
        Assert.That(burst.TracerDurationMs, Is.EqualTo(200));
        Assert.That(burst.MuzzleCapacity, Is.EqualTo(192));
        foreach (var id in new[] { "vulcan_mk1", "mock_standard_medium_weapon", "hercules_mk1" })
        {
            var item = (WeaponItemDefinition)data.Items.GetById(id);
            Assert.That(item.Presentation, Is.SameAs(burst));
            Assert.That(WeaponDefinitionCompiler.Prepare(item)!.Profile, Is.EqualTo(burst.Index));
        }
        var ship = data.Ships.GetById("alien_fighter");
        using var runtime = new ShipRuntime(ship);
        Assert.That(runtime.BindEnemyWeapon(ship.Enemy!.Weapon).Profile, Is.EqualTo(burst.Index));
        var pulse = data.ToolPresentations.GetById("pulse");
        Assert.That(pulse.Index, Is.EqualTo(1));
        Assert.That(pulse.PulseSoundPath, Is.EqualTo(burst.FireSoundPath));
        foreach (var id in new[] { "mining_laser_mk1", "repairing_laser_mk1" })
            Assert.That(((ToolItemDefinition)data.Items.GetById(id)).Presentation, Is.SameAs(pulse));
    }

    [TestCase("light_weapon.yml", "shader")]
    [TestCase("medium_weapon.yml", "unknown")]
    [TestCase("heavy_weapon.yml", "unknown")]
    [TestCase("heavy_weapon.yml", "smg_standard")]
    [TestCase("light_weapon.yml", "heavy_canon_standard")]
    [TestCase("mining_laser.yml", "smg_standard")]
    [TestCase("repairing_laser.yml", "unknown")]
    public void BadReferenceIdentifiesItemFileAndPresentation(string source, string id)
    {
        var error = Assert.Throws<CatalogueLoadException>(() => GameplayTestData.Load(edit: (file, document) =>
        {
            if (file == source) document["Items"]![0]!["PresentationId"] = id;
        }));
        Assert.That(error!.CatalogueSource.FileName, Is.EqualTo(source));
        Assert.That(error.Message, Does.Contain("PresentationId").And.Contain(id));
    }

    [TestCase("WeaponPresentations")]
    [TestCase("ToolPresentations")]
    public void DuplicateProfileIdsFailInTheirCollection(string collection)
    {
        var error = Assert.Throws<CatalogueLoadException>(() => GameplayTestData.Load(edit: (file, document) =>
        {
            if (file != "weapon_presentations.yml") return;
            var rows = (JArray)document[collection]!;
            rows.Add(rows[0]!.DeepClone());
        }));
        Assert.That(error!.CatalogueSource.RootKey, Is.EqualTo(collection));
        Assert.That(error.Message, Does.Contain("duplicate"));
    }

    [TestCase("ProjectileScenePath")]
    [TestCase("ProjectileAnimation")]
    [TestCase("TracerScenePath")]
    public void ProjectilePresentationRequiresOnlyAnAnimatedFlightVisual(string field)
    {
        var error = Assert.Catch<ArgumentException>(() => GameplayTestData.Load(edit: (file, document) =>
        {
            if (file != "weapon_presentations.yml") return;
            var rows = (JArray)document["WeaponPresentations"]!;
            var row = GameplayTestData.Find(rows, "heavy_canon_standard");
            if (field == "TracerScenePath")
            {
                row[field] = rows[0]![field];
                row["TracerDurationMs"] = 80;
            }
            else row.Remove(field);
        }));
        Assert.That(error!.Message, Does.Contain("weapon_presentations.yml"));
    }

    [TestCase("WeaponPresentations", "FireSoundPath", "shot.wav")]
    [TestCase("WeaponPresentations", "MuzzleScenePath", "res://../outside.tscn")]
    [TestCase("WeaponPresentations", "ImpactShaderPath", "res://wrong.wav")]
    [TestCase("WeaponPresentations", "MuzzleAnimation", " ")]
    [TestCase("WeaponPresentations", "ImpactAnimation", null)]
    [TestCase("WeaponPresentations", "TracerDurationMs", null)]
    [TestCase("WeaponPresentations", "TracerScenePath", null)]
    [TestCase("ToolPresentations", "BeamShaderPath", null)]
    [TestCase("ToolPresentations", "BeamScenePath", "")]
    public void InvalidResourcesFailSchemaValidation(string collection, string field, string? value)
    {
        var error = Assert.Catch<ArgumentException>(() => GameplayTestData.Load(edit: (file, document) =>
        {
            if (file != "weapon_presentations.yml") return;
            var row = (JObject)document[collection]![0]!;
            if (value == null) row.Remove(field);
            else row[field] = value;
        }));
        Assert.That(error!.Message, Does.Contain("weapon_presentations.yml").And.Contain(field));
    }
}
