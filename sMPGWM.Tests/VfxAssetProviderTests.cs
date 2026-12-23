using Godot;
using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.VfxSystem;

namespace sMPGWM.Tests;

[Category("Godot")]
public sealed class VfxAssetProviderTests
{
    [TestCase("ore", "iron_ore", "copper_ore", "titanium_ore", "lithium_ore", "aluminum_ore", "uranium_ore")]
    [TestCase("soil", "graphite_regolith", "organic_regolith", "rare_earth_ore", "phosphate_rock")]
    [TestCase("crystal", "quartz_rock", "pale_cyan_crystal", "cyan_white_crystal", "pitch_violet_crystal",
        "emerald_green_crystal", "amber_gold_crystal")]
    [TestCase("shard", "pale_cyan_shard", "cyan_white_shard", "pitch_violet_shard", "emerald_green_shard", "amber_gold_shard")]
    [TestCase("stardust", "red_stardust", "orange_stardust", "yellow_stardust", "purple_stardust")]
    [TestCase("crate", "mixed_gases", "steel", "rare_earth_elements", "silicon_conductor", "ion_thruster", "health_kit")]
    public void DropsShareTheirFamilySprite(string sprite, params string[] ids)
    {
        var assets = VfxAssetProvider.Current;
        var expected = assets.GetLootSprite(ids[0]).Texture;
        Assert.That(expected.ResourcePath, Is.EqualTo($"res://assets/world/item_drops/{sprite}_drop.png"));
        foreach (var id in ids)
            Assert.That(assets.GetLootSprite(id).Texture, Is.SameAs(expected), id);
    }

    [Test]
    public void DropTintsPreserveDepositHuesAndKeepDarkMineralsVisible()
    {
        var assets = VfxAssetProvider.Current;
        var copper = assets.GetLootSprite("copper_ore").Tint;
        Assert.That(copper.H, Is.EqualTo(new Color("e6711a").H).Within(.001f));
        Assert.That(assets.GetLootSprite("graphite_regolith").Tint.V * (189f / 255f), Is.GreaterThan(.6f));
        foreach (var hue in new[] { "pale_cyan", "cyan_white", "pitch_violet", "emerald_green", "amber_gold" })
            Assert.That(assets.GetLootSprite(hue + "_shard").Tint, Is.EqualTo(assets.GetLootSprite(hue + "_crystal").Tint));
        Assert.That(assets.GetLootSprite("mixed_gases").Tint.V, Is.EqualTo(255f / 189f).Within(.001f));
        Assert.That(assets.GetLootSprite("steel").Tint, Is.EqualTo(Colors.White));
    }

    [Test]
    public void LoosePngCanReplaceOneCategoryAndOneGroupWithOrWithoutTint()
    {
        const string path = "user://item_drops/scrapyard/Old alloy.v2.PNG";
        var local = ProjectSettings.GlobalizePath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(local)!);
        using var image = Image.CreateEmpty(2, 1, false, Image.Format.Rgba8);
        image.Fill(new Color("2a6f98"));
        File.WriteAllBytes(local, image.SavePngToBuffer());
        try
        {
            var data = GameplayTestData.Load(edit: (file, document) =>
            {
                if (file != "item_category_definitions.yml") return;
                var categories = (JArray)document["Categories"]!;
                GameplayTestData.Find(categories, "material")["DropTexturePath"] = path;
                var resource = GameplayTestData.Find(categories, "resource");
                resource["DropTexturePath"] = "res://assets/world/item_drops/shard_drop.png";
                foreach (JObject group in resource["DropGroups"]!)
                {
                    if ((string?)group["DropTexturePath"] != "res://assets/world/item_drops/ore_drop.png") continue;
                    group["DropTexturePath"] = path;
                    foreach (JObject member in group["Members"]!)
                        if ((string?)member["ItemId"] == "iron_ore") member.Remove("Tint");
                }
            });
            var assets = new VfxAssetProvider([], [], []);
            assets.PrepareLoot(data.ItemCategories, data.Items.All);
            File.Delete(local);
            var texture = assets.GetLootSprite("steel").Texture;
            Assert.That(texture, Is.TypeOf<ImageTexture>());
            using var decoded = texture.GetImage();
            Assert.That(decoded.GetPixel(0, 0), Is.EqualTo(image.GetPixel(0, 0)));
            foreach (var item in data.Items.All)
                if (item.CategoryId == "material")
                    Assert.That(assets.GetLootSprite(item.Id), Is.EqualTo((texture, Colors.White)), item.Id);
            foreach (var metal in new[] { "iron", "copper", "titanium", "lithium", "aluminum", "uranium" })
            {
                var id = metal + "_ore";
                var sprite = assets.GetLootSprite(id);
                Assert.That(sprite.Texture, Is.SameAs(texture), id);
                Assert.That(sprite.Tint, Is.EqualTo(metal == "iron" ? Colors.White : VfxAssetProvider.Current.GetLootSprite(id).Tint), id);
            }
            Assert.That(assets.GetLootSprite("mixed_gases").Texture, Is.SameAs(assets.GetLootSprite("pale_cyan_shard").Texture));
            foreach (var id in new[] { "quartz_rock", "organic_regolith", "silicon_conductor", "purple_stardust" })
                Assert.That(assets.GetLootSprite(id), Is.EqualTo(VfxAssetProvider.Current.GetLootSprite(id)), id);
        }
        finally { File.Delete(local); }
    }

    [TestCase("user://item_drops/test/../escaped.png")]
    [TestCase("user://item_drops/test/..\\escaped.png")]
    [TestCase("user://item_drops/file.png")]
    [TestCase("user://item_drops/test/file.svg")]
    [TestCase("user://item_drops/test/file.png\n")]
    [TestCase("res://assets/world/outside.png")]
    [TestCase("res://assets/world/item_drops/missing.png")]
    [TestCase("user://item_drops/test/missing.png")]
    public void EvenUnusedCategoryTexturesMustBeValid(string path)
    {
        var original = GameplayDefinitions.Current.ItemCategories;
        var category = original.GetById("material") with { Id = "salvage", DropTexturePath = path };
        var assets = new VfxAssetProvider([], [], []);
        var categories = new ItemCategoryDefinitions([category], original.DefaultDropTexturePath);
        var error = Assert.Throws<InvalidOperationException>(() => assets.PrepareLoot(categories, []));
        Assert.That(error!.Message, Does.Contain("salvage").And.Contain(path));
    }

    [Test]
    public void LoosePngsAreBoundedBeforeDecodeAndCorruptionFailsStartup()
    {
        const string path = "user://item_drops/test/invalid.png";
        var local = ProjectSettings.GlobalizePath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(local)!);
        using var wide = Image.CreateEmpty(1025, 1, false, Image.Format.Rgba8);
        using var tall = Image.CreateEmpty(1, 1025, false, Image.Format.Rgba8);
        using var valid = Image.CreateEmpty(1, 1, false, Image.Format.Rgba8);
        var loader = new DropTextureLoader();
        try
        {
            Reject(new byte[4 * 1024 * 1024 + 1], "bytes");
            Reject(wide.SavePngToBuffer(), "dimensions");
            Reject(tall.SavePngToBuffer(), "dimensions");
            Reject(new byte[64], "signature");
            var png = valid.SavePngToBuffer();
            Reject(png[..^1], "IEND");
            Reject([.. png[..33], .. png[^12..]], "decode");
        }
        finally { File.Delete(local); }

        void Reject(byte[] bytes, string reason)
        {
            File.WriteAllBytes(local, bytes);
            var error = Assert.Throws<InvalidOperationException>(() => loader.Load(path, "salvage"));
            Assert.That(error!.Message, Does.Contain("salvage").And.Contain(path).And.Contain(reason));
        }
    }

    [Test]
    public void AggregateLimitCountsOnlyActiveRolesAndIncludesBeamChildrenShieldArcsAndExplosions()
    {
        var data = GameplayDefinitions.Current;
        var weapon = data.WeaponPresentations.GetById("smg_standard") with
        {
            MuzzleCapacity = 512, TracerCapacity = 512, ImpactCapacity = 512
        };
        const int fixedNodes = 1 + KitEffectPool.Capacity + DisruptiveExplosionPresentation.PoolNodes +
            PurgePresentation.Capacity + ShotPresentationController.ShieldCapacity +
            ExplosionPresentationController.CapacityPerAnimation + 3 * ToolPresentationController.Capacity;
        const int remaining = VfxAssetProvider.MaxPoolNodes - fixedNodes - 4 * 3 * 512 - 2 * 256;
        WeaponPresentationDefinition[] profiles = [weapon, weapon, weapon, weapon,
            weapon with { MuzzleCapacity = 256, TracerCapacity = 256, ImpactCapacity = remaining }];
        VfxAssetProvider Prepare() => new([data.Explosions.All[0]], profiles, [data.ToolPresentations.All[0]]);
        Assert.That(Prepare().PoolNodeCount, Is.EqualTo(VfxAssetProvider.MaxPoolNodes));
        profiles[^1] = profiles[^1] with { ImpactCapacity = remaining + 1 };
        var error = Assert.Throws<InvalidOperationException>(() => Prepare());
        Assert.That(error!.Message, Does.Contain("8193").And.Contain("8192"));

        var assets = VfxAssetProvider.Current;
        Assert.That(assets.PoolNodeCount, Is.EqualTo(3329 + KitEffectPool.Capacity + DisruptiveExplosionPresentation.PoolNodes +
            PurgePresentation.Capacity));
    }

    [Test]
    public void StartupPreparesEveryAuthoredExplosionAndWeaponProfile()
    {
        var provider = VfxAssetProvider.Current;
        foreach (var turret in GameplayDefinitions.Current.TurretPresentations.All)
        {
            var texture = provider.GetTurretTexture(turret);
            Assert.That(texture.ResourcePath, Is.EqualTo(turret.TexturePath));
            Assert.That(provider.GetTurretTexture(turret), Is.SameAs(texture));
        }
        foreach (var sound in GameplayDefinitions.Current.SoundEffects.All)
        {
            var prepared = provider.GetSound(sound);
            Assert.That(prepared.Streams, Has.Count.EqualTo(sound.SoundPaths.Count));
            for (var i = 0; i < prepared.Streams.Count; i++)
                Assert.That(prepared.Streams[i].ResourcePath, Is.EqualTo(sound.SoundPaths[i]));
        }
        foreach (var explosion in GameplayDefinitions.Current.Explosions.All)
        {
            var prepared = provider.GetExplosion(explosion);
            Assert.That(prepared.Texture.ResourcePath, Is.EqualTo(explosion.TexturePath));
            Assert.That(prepared.Audio, Is.SameAs(explosion.Sound == null ? null : provider.GetSound(explosion.Sound)));
        }
        var definitions = GameplayDefinitions.Current.WeaponPresentations.All;
        Assert.That(provider.WeaponProfileCount, Is.EqualTo(definitions.Count));
        for (var index = 0; index < definitions.Count; index++)
        {
            var profile = provider.GetWeaponProfile(index);
            Assert.That(provider.GetWeaponProfile(index), Is.SameAs(profile));
            Assert.That(profile.Id, Is.EqualTo(definitions[index].Id));
            Assert.That(profile.Muzzle.Texture.ResourcePath, Is.EqualTo(definitions[index].Muzzle.TexturePath));
            Assert.That(profile.Tracer?.Texture.ResourcePath, Is.EqualTo(definitions[index].Tracer?.TexturePath));
            Assert.That(profile.Projectile?.Texture.ResourcePath, Is.EqualTo(definitions[index].Projectile?.TexturePath));
            Assert.That(profile.Impact?.Texture.ResourcePath, Is.EqualTo(definitions[index].Impact?.TexturePath));
            Assert.That(profile.ImpactExplosion, Is.SameAs(definitions[index].ImpactExplosion));
            Assert.That(profile.FireSound, Is.SameAs(provider.GetSound(definitions[index].FireSound)));
            Assert.That(profile.MetalImpactSound, Is.SameAs(provider.GetSound(definitions[index].MetalImpactSound)));
            Assert.That(profile.ShieldImpactSound, Is.SameAs(provider.GetSound(definitions[index].ShieldImpactSound)));
            Assert.That(profile.MuzzleDuration, Is.GreaterThan(0));
            Assert.That(profile.ImpactDuration, Is.GreaterThan(0));
        }
        var tools = GameplayDefinitions.Current.ToolPresentations.All;
        Assert.That(provider.ToolProfileCount, Is.EqualTo(tools.Count));
        for (var index = 0; index < tools.Count; index++)
        {
            var profile = provider.GetToolProfile(index);
            Assert.That(profile.Beam.ResourcePath, Is.EqualTo(tools[index].BeamScenePath));
            Assert.That(profile.Material.Shader.ResourcePath, Is.EqualTo(tools[index].BeamShaderPath));
            var sound = tools[index].PulseSound;
            Assert.That(profile.Audio, Is.SameAs(sound == null ? null : provider.GetSound(sound)));
            var loop = tools[index].MiningLoopSound;
            Assert.That(profile.MiningLoop, Is.SameAs(loop == null ? null : provider.GetSound(loop)));
        }
    }

    [Test]
    public void PickupCannotUseTheCachedMiningLoop()
    {
        var source = SoundEffectDefinitions.Source;
        var document = GameplayTestData.Read(source.FileName, source.SchemaName);
        document["ShipSounds"]!["ItemPickupId"] = "mining_laser_hum";
        var sounds = new SoundEffectDefinitions(document);
        var provider = new VfxAssetProvider([], [], []);
        var error = Assert.Throws<InvalidOperationException>(() => provider.PrepareSounds(sounds));
        Assert.That(error!.Message, Does.Contain("mining_laser_hum").And.Contain(sounds.ItemPickup.SoundPaths[0]));
    }

    [Test]
    public void EveryOneShotVariantMustBeNonLooping()
    {
        var data = GameplayDefinitions.Current;
        var tool = data.ToolPresentations.All[0];
        var loop = tool.MiningLoopSound!;
        var weapon = data.WeaponPresentations.All[0];
        var invalid = new SoundEffectDefinition("mixed", [weapon.FireSound.SoundPaths[0], loop.SoundPaths[0]], []);
        var explosion = data.Explosions.All[0] with { Sound = invalid };
        Reject(() => new VfxAssetProvider([explosion], [], []));
        Reject(() => new VfxAssetProvider([], [weapon with { ShieldImpactSound = invalid }], []));
        Reject(() => new VfxAssetProvider([], [], [tool with { PulseSound = invalid }]));

        void Reject(TestDelegate prepare) =>
            Assert.That(prepare, Throws.InvalidOperationException.With.Message.Contains(loop.SoundPaths[0]));
    }

    [Test]
    public void OversizedAtlasIsRejectedBeforeReadingAnySourcePixels()
    {
        using var atlas = new PlaceholderTexture2D { Size = new(4096, 4096) };
        atlas.TakeOverPath("res://test-glow-atlas.tres");
        var laser = GameplayDefinitions.Current.WeaponPresentations.GetById("laser_standard") with
        {
            MuzzleCapacity = 1, TracerCapacity = 1, ImpactCapacity = 1
        };
        var profiles = new WeaponPresentationDefinition[65];
        for (var i = 0; i < 64; i++)
        {
            var region = new Rect2I(i % 8 * 512, i / 8 * 512, 512, 512);
            profiles[i + 1] = laser with
            {
                Id = $"atlas_{i}", Index = i + 1,
                Tracer = new(atlas.ResourcePath, 32, 32, 1, 1, Vector2.Zero, region)
            };
        }
        profiles[0] = profiles[1] with { Id = "repeat", Index = 0, Tracer = profiles[1].Tracer! with { FrameCount = 1024 } };
        var error = Assert.Throws<InvalidOperationException>(() => new VfxAssetProvider([], profiles, []));
        Assert.That(error!.Message, Does.Contain("atlas_5.Tracer").And.Contain(atlas.ResourcePath)
            .And.Contain("13107200").And.Contain("78643200").And.Contain("67108864").And.Contain("Reduce"));

        var single = laser with { Tracer = new(atlas.ResourcePath, 32, 32, 1, 1, Vector2.Zero) };
        Assert.That(() => new VfxAssetProvider([], [single], []),
            Throws.InvalidOperationException.With.Message.Contains("tracer glow budget"));
    }

    [Test]
    public void PaddedDimensionsCannotWrapBeforeTheTextureLimitCheck()
    {
        const int columns = 1 << 26;
        using var atlas = new PlaceholderTexture2D { Size = new(columns, 1) };
        atlas.TakeOverPath("res://tracer-dimensions.tres");
        var laser = GameplayDefinitions.Current.WeaponPresentations.GetById("laser_standard");
        var invalid = laser with { Tracer = new(atlas.ResourcePath, columns, 1, 1, 1, Vector2.Zero) };
        var error = Assert.Throws<InvalidOperationException>(() => new VfxAssetProvider([], [invalid], []));
        Assert.That(error!.Message, Does.Contain("laser_standard.Tracer").And.Contain("4362076160"));
    }

    [Test]
    public void TracerGlowReusesBakesBySourceRegionGridAndStyleAcrossProfiles()
    {
        var laser = GameplayDefinitions.Current.WeaponPresentations.GetById("laser_standard");
        var tracer = laser.Tracer!;
        var shifted = laser with { Tracer = tracer with { Offset = Vector2.Up, FramesPerSecond = 10 } };
        var cropped = laser with { Tracer = tracer with { Region = new Rect2I(2, 6, 12, 4) } };
        var animated = cropped with { Tracer = cropped.Tracer! with { Columns = 2, FrameCount = 2 } };
        var bullet = laser with { Tracer = tracer with { GlowStyle = TracerGlowStyle.Bullet } };
        var assets = new VfxAssetProvider([], [laser, shifted, cropped, animated, bullet], []);
        var parent = new Node();
        try
        {
            for (var i = 0; i < assets.WeaponProfileCount; i++)
                parent.AddChild(assets.GetWeaponProfile(i).Tracer!.CreateSprite());
            var original = parent.GetChild<Sprite2D>(0);
            var copy = parent.GetChild<Sprite2D>(1);
            var crop = parent.GetChild<Sprite2D>(2);
            var strip = parent.GetChild<Sprite2D>(3);
            var gold = parent.GetChild<Sprite2D>(4);
            Assert.That(original.Texture, Is.TypeOf<ImageTexture>());
            Assert.That(copy.Texture, Is.SameAs(original.Texture));
            Assert.That(copy.Material, Is.SameAs(original.Material));
            Assert.That(copy.Offset, Is.EqualTo(Vector2.Up));
            Assert.That(crop.Texture, Is.Not.SameAs(original.Texture));
            Assert.That(crop.RegionEnabled, Is.False);
            Assert.That(strip.Texture, Is.Not.SameAs(crop.Texture));
            Assert.That(strip.Hframes, Is.EqualTo(2));
            Assert.That(strip.GetRect().Size.X, Is.EqualTo(crop.GetRect().Size.X - 6));
            Assert.That(gold.Texture, Is.Not.SameAs(original.Texture));
            Assert.That(gold.Material, Is.Not.SameAs(original.Material));
            Assert.That(((ShaderMaterial)gold.Material).Shader, Is.SameAs(((ShaderMaterial)original.Material).Shader));
            long bytes = 0;
            foreach (var sprite in new[] { original, crop, strip, gold })
                bytes += 4L * sprite.Texture.GetWidth() * sprite.Texture.GetHeight();
            Assert.That(assets.TracerGlowBytes, Is.EqualTo(bytes));
        }
        finally { parent.Free(); }
    }

    [Test]
    public void StandardLaserTipStaysAlignedWithTheShotPosition()
    {
        var laser = GameplayDefinitions.Current.WeaponPresentations.GetById("laser_standard");
        var tracer = VfxAssetProvider.Current.GetWeaponProfile(laser.Index).Tracer!;
        using var image = tracer.Texture.GetImage();
        using var frame = image.GetRegion(tracer.GetFrameRegion(0));
        var bounds = frame.GetUsedRect();
        var tip = new Vector2(bounds.End.X, bounds.Position.Y + bounds.Size.Y * .5f);
        Assert.That(tip - (Vector2)frame.GetSize() * .5f + tracer.Definition.Offset, Is.EqualTo(Vector2.Zero));
    }

    [Test]
    public void EachTracerHasVisiblePixelsInItsConfiguredFrames()
    {
        var provider = VfxAssetProvider.Current;
        for (var index = 0; index < provider.WeaponProfileCount; index++)
        {
            var profile = provider.GetWeaponProfile(index);
            if (profile.Tracer is not { } tracer) continue;

            using var image = tracer.Texture.GetImage();
            var visible = false;
            for (var frame = 0; frame < tracer.Definition.FrameCount && !visible; frame++)
            {
                using var region = image.GetRegion(tracer.GetFrameRegion(frame));
                visible = region.GetUsedRect().HasArea();
            }
            Assert.That(visible, Is.True, $"{profile.Id} tracer frames are fully transparent. Check the texture and Region.");
        }
    }

    [Test]
    public void ShipAndStationExplosionsPrepareTheirDistinctSounds()
    {
        var data = GameplayDefinitions.Current;
        var ship = data.ShipPresentations.GetById("fighter").Explosion!;
        var station = data.SpaceStations.GetById("trading_station").Presentation.Explosion!;
        var provider = VfxAssetProvider.Current;
        Assert.That(provider.GetExplosion(ship).Audio,
            Is.SameAs(provider.GetSound(data.SoundEffects.GetById("explosion_destruction_ship"))));
        Assert.That(provider.GetExplosion(station).Audio,
            Is.SameAs(provider.GetSound(data.SoundEffects.GetById("explosion_destruction_space_station"))));
    }

    [Test]
    public void AnExplosionCanBeSilentButItsConfiguredSoundMustBeAudio()
    {
        var original = GameplayDefinitions.Current.Explosions.GetById("explosion_red");
        var silent = original with { Sound = null };
        Assert.That(new VfxAssetProvider([silent], [], []).GetExplosion(silent).Audio, Is.Null);
        var invalid = original with { Sound = new("wrong_type", [original.Sound!.SoundPaths[0], original.TexturePath], []) };
        var error = Assert.Throws<InvalidOperationException>(() => new VfxAssetProvider([invalid], [], []));
        Assert.That(error!.Message, Does.Contain("AudioStream").And.Contain(original.TexturePath));
    }

    [Test]
    public void PreparationRejectsInvalidFlightRolesAndResourceTypes()
    {
        var source = GameplayDefinitions.Current.WeaponPresentations.All[0];
        var projectile = GameplayDefinitions.Current.WeaponPresentations.GetById("heavy_canon_standard");
        Reject(source with { Tracer = null }, source.Id);
        Reject(projectile with { Tracer = source.Tracer }, projectile.Id);
        Reject(projectile with { Impact = null }, projectile.Id);
        Reject(projectile with { ImpactExplosion = GameplayDefinitions.Current.Explosions.All[0] }, projectile.Id);
        var path = source.FireSound.SoundPaths[0];
        Reject(source with { Muzzle = source.Muzzle with { TexturePath = path } }, path);
        Reject(source with { FireSound = new("wrong_type", [source.Muzzle.TexturePath], []) }, source.Muzzle.TexturePath);
        Reject(source with { ImpactShaderPath = path }, path);
        Reject(projectile with { ProjectileShaderPath = path }, path);
        var tool = GameplayDefinitions.Current.ToolPresentations.All[0] with { BeamScenePath = source.Tracer!.TexturePath };
        Assert.That(() => new VfxAssetProvider([], [], [tool]),
            Throws.InvalidOperationException.With.Message.Contains(tool.BeamScenePath));

        static void Reject(WeaponPresentationDefinition invalid, string path) =>
            Assert.That(() => new VfxAssetProvider([], [invalid], GameplayDefinitions.Current.ToolPresentations.All),
                Throws.InvalidOperationException.With.Message.Contains(path));
    }

    [Test]
    public void PreparationRejectsGridAndCropThatDoNotFitTheTexture()
    {
        var source = GameplayDefinitions.Current.WeaponPresentations.GetById("heavy_canon_standard");
        var sprite = source.Projectile!;
        Reject(sprite with { Columns = 16, FrameCount = 16, Region = new Rect2I(0, 0, 1792, 40) });
        Reject(sprite with { Columns = 12 });
        Reject(sprite with { Rows = 3 });
        Reject(sprite with { Region = new Rect2I(1, 0, 352, 32) });

        void Reject(WeaponSpriteDefinition invalid)
        {
            var error = Assert.Throws<ArgumentException>(() => new VfxAssetProvider([], [source with { Projectile = invalid }], []));
            Assert.That(error!.Message, Does.Contain("heavy_canon_standard.Projectile").And.Contain(sprite.TexturePath));
        }
    }

    [Test]
    public void DifferentAnimationSettingsShareTheSamePreparedTextureAndSound()
    {
        var original = GameplayDefinitions.Current.Explosions.GetById("explosion_red");
        var changed = original with { Id = "slow", Scale = 3, FramesPerSecond = 10 };
        var provider = new VfxAssetProvider([original, changed], [], []);
        var first = provider.GetExplosion(original);
        var second = provider.GetExplosion(changed);
        Assert.That(first.Texture, Is.SameAs(second.Texture));
        Assert.That(first.Audio, Is.Not.Null);
        Assert.That(first.Audio, Is.SameAs(second.Audio));
        Assert.That(first.Definition.Scale, Is.EqualTo(original.Scale));
        Assert.That(second.Definition.Scale, Is.EqualTo(3));
        Assert.That(second.Definition.FramesPerSecond, Is.EqualTo(10));
        Assert.That(provider.GetExplosion(original), Is.SameAs(first));
    }

    [TestCase(5, 1, 5)]
    [TestCase(12, 5, 12)]
    [TestCase(12, 1, 13)]
    public void PreparationRejectsInvalidGridOrFrameCount(int columns, int rows, int frameCount)
    {
        var original = GameplayDefinitions.Current.Explosions.GetById("explosion_red");
        var changed = original with { Columns = columns, Rows = rows, FrameCount = frameCount };
        Assert.That(() => new VfxAssetProvider([changed], [], []), Throws.ArgumentException);
    }

    [Test]
    public void KitSoundsCycleInOrderAndSharePreparedStreamsAcrossSessions()
    {
        var sound = VfxAssetProvider.Current.GetSound(GameplayDefinitions.Current.SoundEffects.Kits);
        var sequence = sound.CreateSequence();
        Assert.That(sequence.Streams, Is.SameAs(sound.Streams));
        for (var i = 0; i < 7; i++)
        {
            var (stream, pitch) = sequence.Next();
            Assert.That(stream, Is.SameAs(sound.Streams[i % 3]));
            Assert.That(pitch, Is.EqualTo(1));
        }
        Assert.That(sound.CreateSequence().Next().Stream, Is.SameAs(sound.Streams[0]));
    }

    [Test]
    public void RepeatedSoundSelectionUsesOnlyPreparedStreamsWithoutAllocating()
    {
        var provider = VfxAssetProvider.Current;
        var fire = GameplayDefinitions.Current.WeaponPresentations.GetById("laser_standard").FireSound;
        var smg = GameplayDefinitions.Current.WeaponPresentations.GetById("smg_standard").FireSound;
        var kits = provider.GetSound(GameplayDefinitions.Current.SoundEffects.Kits).CreateSequence();
        for (var i = 0; i < 100; i++)
        {
            provider.GetSound(fire).Next();
            provider.GetSound(smg).Next();
            kits.Next();
        }
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 10000; i++)
        {
            provider.GetSound(fire).Next();
            provider.GetSound(smg).Next();
            kits.Next();
        }
        Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.Zero);
    }

    [Test]
    public void RepeatedPreparedLookupDoesNotAllocate()
    {
        var provider = VfxAssetProvider.Current;
        var definition = GameplayDefinitions.Current.ShipPresentations.GetById("fighter").Explosion!;
        for (var index = 0; index < 100; index++) provider.GetExplosion(definition);
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var index = 0; index < 10000; index++) provider.GetExplosion(definition);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.That(allocated, Is.Zero);
    }
}
