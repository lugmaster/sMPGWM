using Godot;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.VfxSystem;

namespace sMPGWM.Tests;

[Category("Godot")]
public sealed class VfxAssetProviderTests
{
    [Test]
    public void StartupPreparesEveryAuthoredExplosionAndWeaponProfile()
    {
        var provider = VfxAssetProvider.Current;
        foreach (var explosion in GameplayDefinitions.Current.Explosions.All)
        {
            var prepared = provider.GetExplosion(explosion);
            Assert.That(prepared.Texture.ResourcePath, Is.EqualTo(explosion.TexturePath));
            Assert.That(prepared.Audio?.ResourcePath, Is.EqualTo(explosion.Sound?.SoundPath));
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
            Assert.That(profile.Audio.ResourcePath, Is.EqualTo(definitions[index].FireSoundPath));
            Assert.That(profile.MuzzleDuration, Is.GreaterThan(0));
            Assert.That(profile.ImpactDuration, Is.GreaterThan(0));
        }
        var tools = GameplayDefinitions.Current.ToolPresentations.All;
        Assert.That(provider.ToolProfileCount, Is.EqualTo(tools.Count));
        for (var index = 0; index < tools.Count; index++)
        {
            var profile = provider.GetToolProfile(index);
            Assert.That(profile.Beam.ResourcePath, Is.EqualTo(tools[index].BeamScenePath));
            Assert.That(profile.Shader.ResourcePath, Is.EqualTo(tools[index].BeamShaderPath));
            Assert.That(profile.Audio?.ResourcePath, Is.EqualTo(tools[index].PulseSoundPath));
        }
    }

    [Test]
    public void ShipAndStationExplosionsPrepareTheirDistinctSounds()
    {
        var data = GameplayDefinitions.Current;
        var ship = data.ShipPresentations.GetById("fighter").Explosion!;
        var station = data.SpaceStations.GetById("trading_station").Presentation.Explosion!;
        var provider = VfxAssetProvider.Current;
        Assert.That(provider.GetExplosion(ship).Audio?.ResourcePath,
            Is.EqualTo("res://assets/audio/sound_effects/explosion_long.wav"));
        Assert.That(provider.GetExplosion(station).Audio?.ResourcePath,
            Is.EqualTo("res://assets/audio/sound_effects/explosion.wav"));
    }

    [Test]
    public void AnExplosionCanBeSilentButItsConfiguredSoundMustBeAudio()
    {
        var original = GameplayDefinitions.Current.Explosions.GetById("explosion_red");
        var silent = original with { Sound = null };
        Assert.That(new VfxAssetProvider([silent], [], []).GetExplosion(silent).Audio, Is.Null);
        var invalid = original with { Sound = new("wrong_type", original.TexturePath) };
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
        Reject(source with { Muzzle = source.Muzzle with { TexturePath = source.FireSoundPath } }, source.FireSoundPath);
        Reject(source with { FireSoundPath = source.Muzzle.TexturePath }, source.Muzzle.TexturePath);
        Reject(source with { ImpactShaderPath = source.FireSoundPath }, source.FireSoundPath);
        Reject(projectile with { ProjectileShaderPath = source.FireSoundPath }, source.FireSoundPath);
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
