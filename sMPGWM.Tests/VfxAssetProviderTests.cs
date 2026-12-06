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
        for (var index = 0; index < WeaponPresentationProfiles.Count; index++)
        {
            var profile = provider.GetWeaponProfile(index);
            Assert.That(provider.GetWeaponProfile(index), Is.SameAs(profile));
            Assert.That(profile.Muzzle, Is.Not.Null);
            Assert.That(profile.Tracer, Is.Not.Null);
            Assert.That(profile.Impact, Is.Not.Null);
            Assert.That(profile.Audio, Is.Not.Null);
            Assert.That(profile.MuzzleDuration, Is.GreaterThan(0));
            Assert.That(profile.ImpactDuration, Is.GreaterThan(0));
        }
        Assert.That(provider.ToolBeam, Is.Not.Null);
    }

    [Test]
    public void DifferentAnimationSettingsShareTheSamePreparedTexture()
    {
        var original = GameplayDefinitions.Current.Ships.GetById("fighter");
        var changed = original with { Explosion = original.Explosion! with { Scale = 3, FramesPerSecond = 10 } };
        var provider = new VfxAssetProvider([original, changed], []);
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
        Assert.That(() => new VfxAssetProvider([changed], []), Throws.ArgumentException);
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
