using Godot;
using sMPGWM.Scripts.AsteroidSystem;

namespace sMPGWM.Tests;

public sealed class WarpedAsteroidFieldPlacementTests
{
    [Test]
    public async Task CrowdedSingleLayerKeepsAllAsteroidsAndRepeatsItsSeed()
    {
        var settings = LoadSettings() with { Layers = 1 };
        var instances = new AsteroidPlannedInstance[64];
        for (var slot = 0; slot < instances.Length; slot++)
            instances[slot] = new AsteroidPlannedInstance(0, 0,
                [new Vector2(-100, -100), new Vector2(100, -100), new Vector2(100, 100), new Vector2(-100, 100)], 142);
        var placement = new WarpedAsteroidFieldPlacement();
        var first = await placement.PlaceAsync(instances, 1, 42, settings, () => Task.CompletedTask, default);
        var repeated = await placement.PlaceAsync(instances, 1, 42, settings, () => Task.CompletedTask, default);
        var different = await placement.PlaceAsync(instances, 1, 43, settings, () => Task.CompletedTask, default);

        Assert.That(first, Has.Length.EqualTo(instances.Length));
        Assert.That(repeated, Is.EqualTo(first));
        Assert.That(different, Is.Not.EqualTo(first));
        foreach (var position in first)
        {
            Assert.That(position.IsFinite(), Is.True);
            Assert.That(position.Length(), Is.LessThanOrEqualTo(1));
            Assert.That(position.DistanceTo(first[0]), Is.LessThan(instances[0].Radius));
        }
    }

    [Test]
    public void CancelledPlacementStopsBeforeSampling()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        Assert.ThrowsAsync<OperationCanceledException>(async () =>
            await new WarpedAsteroidFieldPlacement().PlaceAsync(
                [new AsteroidPlannedInstance(0, 0, [], 1)], 10, 42, LoadSettings(),
                () => Task.CompletedTask, cancellation.Token));
    }

    private static AsteroidGenerationDefinition LoadSettings() => AsteroidCatalogueLoader.Load(source =>
        GameplayTestData.Read(source.DefaultDirectory + source.FileName, source.DefaultDirectory + source.SchemaName),
        _ => new Vector2I(4096, 4096)).Generation;
}
