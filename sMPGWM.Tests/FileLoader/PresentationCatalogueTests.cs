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
                case "sound_effects.yml":
                    ((JArray)document["SoundEffects"]!).Add(new JObject
                    {
                        ["Id"] = "burst_sound",
                        ["SoundPaths"] = new JArray("res://custom/burst.wav", "res://custom/burst.ogg"),
                        ["PitchScales"] = new JArray(0.75, 1.25)
                    });
                    document["ShipSounds"]!["WeaponSystemToggleId"] = "burst_sound";
                    break;
                case "weapon_presentations.yml":
                    var weapons = (JArray)document["WeaponPresentations"]!;
                    var custom = (JObject)weapons[0]!.DeepClone();
                    custom["Id"] = "burst";
                    custom["FireSoundId"] = "burst_sound";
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
                    beam["PulseSoundId"] = custom["FireSoundId"];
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
        Assert.That(burst.FireSound, Is.SameAs(data.SoundEffects.GetById("burst_sound")));
        Assert.That(burst.FireSound.SoundPaths, Is.EqualTo(new[] { "res://custom/burst.wav", "res://custom/burst.ogg" }));
        Assert.That(burst.FireSound.PitchScales, Is.EqualTo(new[] { 0.75f, 1.25f }));
        Assert.That(data.SoundEffects.WeaponSystemToggle, Is.SameAs(burst.FireSound));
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
        Assert.That(pulse.PulseSound, Is.SameAs(burst.FireSound));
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
    public void BundledWeaponsResolveFireAndBothImpactSounds()
    {
        var data = GameplayTestData.Load();
        Check("smg_standard", "shooting_smg_standard", "metall_impact_smg", "shield_hit");
        Check("laser_standard", "shooting_laser_standard", "metal_impact_energy_weapon", "shield_hit");
        Check("plasma_standard", "shooting_plasma_standard", "metal_impact_energy_weapon", "shield_hit");
        Check("heavy_canon_standard", "shooting_heavy_canon_standard", "metall_impact_heavy_canon", "metall_impact_heavy_canon");
        Check("rocket_standard", "shooting_rocket_launcher", "explosion_impact_rocket", "explosion_impact_rocket");

        void Check(string id, string fire, string metal, string shield)
        {
            var profile = data.WeaponPresentations.GetById(id);
            Assert.That(profile.FireSound, Is.SameAs(data.SoundEffects.GetById(fire)), id);
            Assert.That(profile.MetalImpactSound, Is.SameAs(data.SoundEffects.GetById(metal)), id);
            Assert.That(profile.ShieldImpactSound, Is.SameAs(data.SoundEffects.GetById(shield)), id);
            if (profile.FireSound.SoundPaths.Count == 1)
                Assert.That(profile.FireSound.PitchScales, Has.Count.GreaterThan(1), id);
        }
    }

    [Test]
    public void BundledShipEventsResolveTheirOwnClips()
    {
        var sounds = GameplayTestData.Load().SoundEffects;
        const string root = "res://assets/audio/sound_effects/";
        Assert.That(sounds.ShieldDown.SoundPaths, Is.EqualTo(new[] { root + "shield/shield_down_002.wav" }));
        Assert.That(sounds.ShieldRecharge.SoundPaths, Is.EqualTo(new[] { root + "shield/shield_recharge.wav" }));
        Assert.That(sounds.ShieldUp.SoundPaths, Is.EqualTo(new[] { root + "shield/shield_up_001.wav" }));
        Assert.That(sounds.WeaponSystemToggle.SoundPaths, Is.EqualTo(new[] { root + "weapon_system/weapon_system_toggle.wav" }));
        Assert.That(sounds.Landing.SoundPaths, Is.EqualTo(new[] { root + "boarding/landing/mechanical_cargo_load_002.wav" }));
        Assert.That(sounds.TakeOff.SoundPaths, Is.EqualTo(new[] { root + "boarding/take_off/mechanical_004.wav" }));
        Assert.That(sounds.Drones.SoundPaths, Is.EqualTo(new[]
        {
            root + "drones/mechanical_servo_008.wav",
            root + "drones/mechanical_servo_009.wav"
        }));
        Assert.That(sounds.Kits.SoundPaths, Is.EqualTo(new[]
        {
            root + "kits/gui_007.wav",
            root + "kits/gui_009.wav",
            root + "kits/gui_010.wav"
        }));
        Assert.That(sounds.ItemPickup.SoundPaths, Is.EqualTo(new[]
        {
            root + "pick_up_item/gui_004.wav",
            root + "pick_up_item/gui_005.wav",
            root + "pick_up_item/gui_006.wav"
        }));
        Assert.That(sounds.MiningBreakLoose.SoundPaths, Is.EqualTo(new[]
        {
            root + "mining_break_loose/impact_rocks_007.wav",
            root + "mining_break_loose/impact_rocks_008.wav",
            root + "mining_break_loose/impact_rocks_009.wav"
        }));
    }

    [Test]
    public void ShipPresentationsSelectTheirOwnEngineLoops()
    {
        var data = GameplayTestData.Load();
        const string root = "res://assets/audio/sound_effects/engines/";
        var fighter = data.ShipPresentations.GetById("fighter_m");
        Assert.That(fighter.EngineMode, Is.EqualTo(EngineMode.Complex));
        Assert.That(fighter.EngineIdle!.SoundPaths, Is.EqualTo(new[] { root + "engine_c/engine_c_low.wav" }));
        Assert.That(fighter.EngineAccelerating!.SoundPaths, Is.EqualTo(new[] { root + "engine_c/engine_c_high.wav" }));
        Assert.That(fighter.EngineCruising.SoundPaths, Is.EqualTo(new[] { root + "engine_c/engine_c_med.wav" }));
        Assert.That(fighter.EngineAfterburner!.SoundPaths, Is.EqualTo(new[] { root + "engine_c/engine_c_max.wav" }));

        var alien = data.ShipPresentations.GetById("alien_fighter");
        Assert.That(alien.EngineMode, Is.EqualTo(EngineMode.Simple));
        Assert.That(alien.EngineCruising.SoundPaths, Is.EqualTo(new[] { root + "engine_d/engine_d_med.wav" }));
        Assert.That(alien.EngineIdle, Is.Null);
        Assert.That(alien.EngineAccelerating, Is.Null);
        Assert.That(alien.EngineAfterburner, Is.Null);
    }

    [Test]
    public void RocketExplosionLeavesSoundSelectionToTheWeapon()
    {
        var data = GameplayTestData.Load();
        var rocket = data.WeaponPresentations.GetById("rocket_standard");
        Assert.That(rocket.Impact, Is.Null);
        Assert.That(rocket.ImpactExplosion, Is.SameAs(data.Explosions.GetById("explosion_cremation")));
        Assert.That(rocket.ImpactExplosion!.Sound, Is.Null);
        Assert.That(rocket.Projectile!.TexturePath,
            Is.EqualTo("res://assets/vfx/projectiles/projectile_rocket_standard/proectile_rocket_standard.png"));
        Assert.That(rocket.FireSound.SoundPaths, Is.EqualTo(new[]
        {
            "res://assets/audio/sound_effects/shooting_rocket_launcher/weapon_missile_003.wav",
            "res://assets/audio/sound_effects/shooting_rocket_launcher/weapon_missile_009.wav"
        }));
    }

    [TestCase("rocket_standard")]
    [TestCase("heavy_canon_standard")]
    public void ShieldImpactSoundCanChangeIndependentlyOfMetalImpact(string id)
    {
        var data = GameplayTestData.Load(edit: (file, document) =>
        {
            if (file != "weapon_presentations.yml") return;
            var row = GameplayTestData.Find((JArray)document["WeaponPresentations"]!, id);
            row["ShieldImpactSoundId"] = "shield_hit";
        });
        var profile = data.WeaponPresentations.GetById(id);
        Assert.That(profile.ShieldImpactSound, Is.SameAs(data.SoundEffects.GetById("shield_hit")));
        Assert.That(profile.MetalImpactSound, Is.Not.SameAs(profile.ShieldImpactSound));
    }

    [TestCase("WeaponPresentations", "FireSoundId")]
    [TestCase("WeaponPresentations", "MetalImpactSoundId")]
    [TestCase("WeaponPresentations", "ShieldImpactSoundId")]
    [TestCase("ToolPresentations", "PulseSoundId")]
    [TestCase("ToolPresentations", "MiningLoopSoundId")]
    [TestCase("ShipSounds", "ShieldDownId")]
    [TestCase("ShipSounds", "ShieldRechargeId")]
    [TestCase("ShipSounds", "ShieldUpId")]
    [TestCase("ShipSounds", "WeaponSystemToggleId")]
    [TestCase("ShipSounds", "LandingId")]
    [TestCase("ShipSounds", "TakeOffId")]
    [TestCase("ShipSounds", "DronesId")]
    [TestCase("ShipSounds", "KitsId")]
    [TestCase("ShipSounds", "ItemPickupId")]
    [TestCase("ShipSounds", "MiningBreakLooseId")]
    [TestCase("ShipSounds", "DisruptiveExplosionCastId")]
    [TestCase("ShipSounds", "DisruptiveExplosionBlastId")]
    [TestCase("ShipSounds", "PurgeCastId")]
    [TestCase("ShipPresentations", "EngineIdleId")]
    [TestCase("ShipPresentations", "EngineAcceleratingId")]
    [TestCase("ShipPresentations", "EngineCruisingId")]
    [TestCase("ShipPresentations", "EngineAfterburnerId")]
    public void UnknownSoundReportsItsSourceAndField(string root, string field)
    {
        var source = root switch
        {
            "ShipSounds" => "sound_effects.yml",
            "ShipPresentations" => "ship_presentations.yml",
            _ => "weapon_presentations.yml"
        };
        var error = Assert.Throws<CatalogueLoadException>(() => GameplayTestData.Load(edit: (file, document) =>
        {
            if (file != source) return;
            var row = root == "ShipSounds" ? document[root]! : document[root]![0]!;
            row[field] = "unknown_sound";
        }));
        Assert.That(error!.CatalogueSource.FileName, Is.EqualTo(source));
        Assert.That(error.Message, Does.Contain(field).And.Contain("unknown_sound"));
    }

    [TestCase("SoundPaths", "[]")]
    [TestCase("SoundPaths", "[\"res://../outside.wav\"]")]
    [TestCase("SoundPaths", "[\"res://a.wav\", \"res://a.wav\"]")]
    [TestCase("PitchScales", "[]")]
    [TestCase("PitchScales", "[1, 1]")]
    [TestCase("PitchScales", "[0]")]
    [TestCase("PitchScales", "[4.1]")]
    public void InvalidSoundVariantsFailSchemaValidation(string field, string json)
    {
        var error = Assert.Catch<ArgumentException>(() => GameplayTestData.Load(edit: (file, document) =>
        {
            if (file == "sound_effects.yml") document["SoundEffects"]![0]![field] = JToken.Parse(json);
        }));
        Assert.That(error!.Message, Does.Contain("sound_effects.yml").And.Contain(field));
    }

    [TestCase("missing")]
    [TestCase("unknown")]
    [TestCase("both")]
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
            }
        }));
        Assert.That(error!.Message, Does.Contain("weapon_presentations.yml"));
        if (change == "unknown") Assert.That(error.Message, Does.Contain("ImpactExplosionId").And.Contain("missing_explosion"));
    }

    [TestCase("medium_weapon.yml", "unknown")]
    [TestCase("heavy_weapon.yml", "smg_standard")]
    [TestCase("mining_laser.yml", "smg_standard")]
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
                row.Remove("ProjectileShaderPath");
                row.Remove("ProjectileCapacity");
            }
        }));
        Assert.That(error!.Message, Does.Contain("weapon_presentations.yml"));
    }

    [TestCase("TexturePath", "\"res://../outside.png\"")]
    [TestCase("FramesPerSecond", "0")]
    [TestCase("GlowStyle", "\"Unknown\"")]
    [TestCase("Region", "[-1, 0, 32, 16]")]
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

    [TestCase("WeaponPresentations", "FireSoundId", "shot.wav")]
    [TestCase("WeaponPresentations", "MetalImpactSoundId", null)]
    [TestCase("WeaponPresentations", "ShieldImpactSoundId", null)]
    [TestCase("ToolPresentations", "BeamShaderPath", null)]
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
