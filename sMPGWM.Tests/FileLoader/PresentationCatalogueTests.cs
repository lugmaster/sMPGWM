using Godot;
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
                    custom["Muzzle"]!["TexturePath"] = "res://custom/burst.png";
                    custom["Tracer"]!["Region"] = new JArray(2, 1, 12, 4);
                    custom["Impact"]!["Offset"] = new JArray(-3, 1.5);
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
                    heavy["Range"] = 800;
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
        Assert.That(burst.Muzzle.TexturePath, Is.EqualTo("res://custom/burst.png"));
        Assert.That(burst.Tracer!.Region, Is.EqualTo(new Rect2I(2, 1, 12, 4)));
        Assert.That(burst.Impact!.Offset, Is.EqualTo(new Vector2(-3, 1.5f)));
        Assert.That(burst.TracerDurationMs, Is.EqualTo(200));
        Assert.That(burst.MuzzleCapacity, Is.EqualTo(192));
        foreach (var id in new[] { "vulcan_mk1", "plasma_mk1", "hercules_mk1" })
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

    [Test]
    public void CustomProjectileCanUseACroppedSheetWithAnIncompleteLastRow()
    {
        var data = GameplayTestData.Load(edit: (file, document) =>
        {
            if (file == "heavy_weapon.yml") document["Items"]![0]!["PresentationId"] = "burst";
            if (file != "weapon_presentations.yml") return;
            var rows = (JArray)document["WeaponPresentations"]!;
            var custom = (JObject)GameplayTestData.Find(rows, "heavy_canon_standard").DeepClone();
            custom["Id"] = "burst";
            custom["ProjectileShaderPath"] = "res://custom/accent.gdshader";
            custom["Projectile"] = new JObject
            {
                ["TexturePath"] = "res://custom/sheet.png",
                ["Columns"] = 3,
                ["Rows"] = 2,
                ["FrameCount"] = 5,
                ["FramesPerSecond"] = 12.5,
                ["Offset"] = new JArray(-4, 2),
                ["Region"] = new JArray(8, 4, 96, 64)
            };
            rows.Add(custom);
        });

        var burst = data.WeaponPresentations.GetById("burst");
        var weapon = (WeaponItemDefinition)data.Items.GetById("hercules_mk1");
        Assert.That(weapon.Presentation, Is.SameAs(burst));
        Assert.That(burst.Tracer, Is.Null);
        Assert.That(burst.ProjectileShaderPath, Is.EqualTo("res://custom/accent.gdshader"));
        var sprite = burst.Projectile!;
        Assert.That(sprite.TexturePath, Is.EqualTo("res://custom/sheet.png"));
        Assert.That(sprite.Columns, Is.EqualTo(3));
        Assert.That(sprite.Rows, Is.EqualTo(2));
        Assert.That(sprite.FrameCount, Is.EqualTo(5));
        Assert.That(sprite.FramesPerSecond, Is.EqualTo(12.5));
        Assert.That(sprite.Offset, Is.EqualTo(new Vector2(-4, 2)));
        Assert.That(sprite.Region, Is.EqualTo(new Rect2I(8, 4, 96, 64)));
    }

    [Test]
    public void RocketImpactResolvesTheSharedExplosionAndItsSound()
    {
        var data = GameplayTestData.Load();
        var rocket = data.WeaponPresentations.GetById("rocket_standard");
        Assert.That(rocket.Impact, Is.Null);
        Assert.That(rocket.ImpactExplosion, Is.SameAs(data.Explosions.GetById("explosion_cremation")));
        Assert.That(rocket.ImpactExplosion!.Sound, Is.SameAs(data.SoundEffects.GetById("explosion")));
        Assert.That(rocket.Projectile!.TexturePath,
            Is.EqualTo("res://assets/vfx/projectiles/projectile_rocket_standard/proectile_rocket_standard.png"));
        Assert.That(rocket.FireSoundPath,
            Is.EqualTo("res://assets/audio/sound_effects/shooting_rocket_launcher/shooting_rocket_launcher.wav"));
    }

    [TestCase("missing")]
    [TestCase("unknown")]
    [TestCase("both")]
    [TestCase("shader")]
    [TestCase("capacity")]
    public void InvalidExplosionImpactFailsDuringCatalogueLoad(string change)
    {
        var error = Assert.Catch<ArgumentException>(() => GameplayTestData.Load(edit: (file, document) =>
        {
            if (file != "weapon_presentations.yml") return;
            var rows = (JArray)document["WeaponPresentations"]!;
            var row = GameplayTestData.Find(rows, "rocket_standard");
            switch (change)
            {
                case "missing": row.Remove("ImpactExplosionId"); break;
                case "unknown": row["ImpactExplosionId"] = "missing_explosion"; break;
                case "both": row["Impact"] = rows[0]!["Impact"]; break;
                case "shader": row["ImpactShaderPath"] = "res://custom/accent.gdshader"; break;
                case "capacity": row["ImpactCapacity"] = 4; break;
            }
        }));
        Assert.That(error!.Message, Does.Contain("weapon_presentations.yml"));
        if (change == "unknown") Assert.That(error.Message, Does.Contain("ImpactExplosionId").And.Contain("missing_explosion"));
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

    [TestCase(false)]
    [TestCase(true)]
    public void ExactlyOneFlightSpriteIsRequired(bool both)
    {
        var error = Assert.Catch<ArgumentException>(() => GameplayTestData.Load(edit: (file, document) =>
        {
            if (file != "weapon_presentations.yml") return;
            var rows = (JArray)document["WeaponPresentations"]!;
            var row = GameplayTestData.Find(rows, "heavy_canon_standard");
            if (both)
            {
                row["Tracer"] = rows[0]!["Tracer"];
                row["TracerDurationMs"] = 80;
            }
            else
            {
                row.Remove("Projectile");
                row.Remove("ProjectileCapacity");
            }
        }));
        Assert.That(error!.Message, Does.Contain("weapon_presentations.yml"));
    }

    [TestCase("TexturePath", "\"res://../outside.png\"")]
    [TestCase("Columns", "0")]
    [TestCase("Rows", "-1")]
    [TestCase("FrameCount", "0")]
    [TestCase("FramesPerSecond", "0")]
    [TestCase("Offset", "[1]")]
    [TestCase("Offset", "[1, false]")]
    [TestCase("Region", "[-1, 0, 32, 16]")]
    [TestCase("Region", "[0, 0, 32, 0]")]
    [TestCase("Region", "[0, 0, 32]")]
    public void InvalidSpriteSettingsFailValidation(string field, string json)
    {
        var error = Assert.Catch<ArgumentException>(() => GameplayTestData.Load(edit: (file, document) =>
        {
            if (file != "weapon_presentations.yml") return;
            document["WeaponPresentations"]![0]!["Muzzle"]![field] = JToken.Parse(json);
        }));
        Assert.That(error!.Message, Does.Contain("weapon_presentations.yml").And.Contain(field));
    }

    [TestCase(7, 96, 64)]
    [TestCase(6, 95, 64)]
    [TestCase(6, 96, 63)]
    public void InvalidGridIdentifiesThePresentation(int count, int width, int height)
    {
        var error = Assert.Throws<CatalogueLoadException>(() => GameplayTestData.Load(edit: (file, document) =>
        {
            if (file != "weapon_presentations.yml") return;
            var rows = (JArray)document["WeaponPresentations"]!;
            var sprite = GameplayTestData.Find(rows, "heavy_canon_standard")["Projectile"]!;
            sprite["Columns"] = 3;
            sprite["Rows"] = 2;
            sprite["FrameCount"] = count;
            sprite["Region"] = new JArray(0, 0, width, height);
        }));
        Assert.That(error!.Message, Does.Contain("weapon_presentations.yml").And.Contain("heavy_canon_standard"));
    }

    [TestCase("WeaponPresentations", "FireSoundPath", "shot.wav")]
    [TestCase("WeaponPresentations", "ImpactShaderPath", "res://wrong.wav")]
    [TestCase("WeaponPresentations", "Muzzle", null)]
    [TestCase("WeaponPresentations", "Impact", null)]
    [TestCase("WeaponPresentations", "TracerDurationMs", null)]
    [TestCase("WeaponPresentations", "Tracer", null)]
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
