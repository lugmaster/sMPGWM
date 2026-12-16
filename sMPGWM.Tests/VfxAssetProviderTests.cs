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
        foreach (var ship in GameplayDefinitions.Current.Ships.All)
            if (ship.Explosion is { } explosion)
                Assert.That(provider.GetExplosion(explosion).Texture, Is.Not.Null);
        foreach (var station in GameplayDefinitions.Current.SpaceStations.All)
            if (station.Explosion is { } explosion)
                Assert.That(provider.GetExplosion(explosion).Texture, Is.Not.Null);
        var definitions = GameplayDefinitions.Current.WeaponPresentations.All;
        Assert.That(provider.WeaponProfileCount, Is.EqualTo(definitions.Count));
        for (var index = 0; index < definitions.Count; index++)
        {
            var profile = provider.GetWeaponProfile(index);
            Assert.That(provider.GetWeaponProfile(index), Is.SameAs(profile));
            Assert.That(profile.Id, Is.EqualTo(definitions[index].Id));
            Assert.That(profile.Muzzle.ResourcePath, Is.EqualTo(definitions[index].MuzzleScenePath));
            Assert.That(profile.Tracer?.ResourcePath, Is.EqualTo(definitions[index].TracerScenePath));
            Assert.That(profile.Projectile?.ResourcePath, Is.EqualTo(definitions[index].ProjectileScenePath));
            Assert.That(profile.ProjectileAnimation?.ToString(), Is.EqualTo(definitions[index].ProjectileAnimation));
            Assert.That(profile.Impact.ResourcePath, Is.EqualTo(definitions[index].ImpactScenePath));
            Assert.That(profile.Audio.ResourcePath, Is.EqualTo(definitions[index].FireSoundPath));
            Assert.That(profile.MuzzleAnimation.ToString(), Is.EqualTo(definitions[index].MuzzleAnimation));
            Assert.That(profile.ImpactAnimation.ToString(), Is.EqualTo(definitions[index].ImpactAnimation));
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
    public void PreparationRejectsInvalidSceneRolesAndResourceTypes()
    {
        var source = GameplayDefinitions.Current.WeaponPresentations.All[0];
        Reject(source with { MuzzleScenePath = source.TracerScenePath! }, source.TracerScenePath!);
        var projectile = GameplayDefinitions.Current.WeaponPresentations.GetById("heavy_canon_standard");
        Reject(projectile with { ProjectileAnimation = "missing_flight" }, "missing_flight");
        Reject(projectile with { ProjectileScenePath = source.TracerScenePath }, source.TracerScenePath!);
        Reject(source with { TracerScenePath = source.ImpactScenePath }, source.ImpactScenePath);
        Reject(source with { FireSoundPath = source.MuzzleScenePath }, source.MuzzleScenePath);
        Reject(source with { ImpactShaderPath = source.FireSoundPath }, source.FireSoundPath);
        Reject(source with { MuzzleAnimation = "missing_muzzle" }, "missing_muzzle");
        Reject(source with { ImpactAnimation = "missing_impact" }, "missing_impact");
        var tool = GameplayDefinitions.Current.ToolPresentations.All[0] with { BeamScenePath = source.TracerScenePath! };
        Assert.That(() => new VfxAssetProvider([], [], [], [tool]),
            Throws.InvalidOperationException.With.Message.Contains(source.TracerScenePath!));

        static void Reject(WeaponPresentationDefinition invalid, string path) =>
            Assert.That(() => new VfxAssetProvider([], [], [invalid], GameplayDefinitions.Current.ToolPresentations.All),
                Throws.InvalidOperationException.With.Message.Contains(path));
    }

    [Test]
    public void DifferentAnimationSettingsShareTheSamePreparedTexture()
    {
        var original = GameplayDefinitions.Current.Ships.GetById("fighter");
        var changed = original with { Explosion = original.Explosion! with { Scale = 3, FramesPerSecond = 10 } };
        var provider = new VfxAssetProvider([original, changed], [], [], GameplayDefinitions.Current.ToolPresentations.All);
        var first = provider.GetExplosion(original.Explosion!);
        var second = provider.GetExplosion(changed.Explosion!);
        Assert.That(first.Texture, Is.SameAs(second.Texture));
        Assert.That(first.Definition.Scale, Is.EqualTo(original.Explosion!.Scale));
        Assert.That(second.Definition.Scale, Is.EqualTo(3));
        Assert.That(second.Definition.FramesPerSecond, Is.EqualTo(10));
        Assert.That(provider.GetExplosion(original.Explosion), Is.SameAs(first));
    }

    [TestCase(5, 1, 5)]
    [TestCase(12, 5, 12)]
    [TestCase(12, 1, 13)]
    public void PreparationRejectsInvalidGridOrFrameCount(int columns, int rows, int frameCount)
    {
        var original = GameplayDefinitions.Current.Ships.GetById("fighter");
        var changed = original with
        {
            Explosion = original.Explosion! with { Columns = columns, Rows = rows, FrameCount = frameCount }
        };
        Assert.That(() => new VfxAssetProvider([changed], [], [], GameplayDefinitions.Current.ToolPresentations.All), Throws.ArgumentException);
    }

    [Test]
    public void RepeatedPreparedLookupDoesNotAllocate()
    {
        var provider = VfxAssetProvider.Current;
        var definition = GameplayDefinitions.Current.Ships.GetById("fighter").Explosion!;
        for (var index = 0; index < 100; index++) provider.GetExplosion(definition);
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var index = 0; index < 10000; index++) provider.GetExplosion(definition);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.That(allocated, Is.Zero);
    }
}
