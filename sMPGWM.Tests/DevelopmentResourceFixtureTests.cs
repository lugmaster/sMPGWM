using Godot;
using sMPGWM.Scripts.AsteroidSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Tests;

public sealed class DevelopmentResourceFixtureTests
{
    [TestCase(0, 640, 360)]
    [TestCase(3, 1060, 360)]
    [TestCase(4, 640, 500)]
    [TestCase(1000, 640, 35360)]
    public void SharedSpawnPolicyPreservesColumnsAndLaterRows(int index, float x, float y)
    {
        Assert.That(PlayerSpawnPolicy.Position(index), Is.EqualTo(new Vector2(x, y)));
        Assert.That(PlayerSpawnPolicy.Position(index).X, Is.InRange(PlayerSpawnPolicy.MinColumnX, PlayerSpawnPolicy.MaxColumnX));
    }

    [Test]
    public async Task FixtureDiscsProtectTheEntireSpawnColumnBand()
    {
        var catalogue = AsteroidCatalogueLoader.Load(source => GameplayTestData.Read(
            source.DefaultDirectory + source.FileName, source.DefaultDirectory + source.SchemaName), _ => new Vector2I(4096, 4096));
        var ships = GameplayTestData.Load().Ships.All;
        var reach = DevelopmentResourceFixture.MaximumShipReach(ships);
        var requests = DevelopmentResourceFixture.CreateRequests(catalogue, ships);
        Assert.That(requests.Length, Is.EqualTo(2));
        Assert.That(catalogue.Fields[requests[0].PresetIndex].Id, Is.EqualTo("development_resources"));
        Assert.That(catalogue.Fields[requests[1].PresetIndex].Id, Is.EqualTo("development_resources_green_b"));
        var leftBoundary = PlayerSpawnPolicy.MinColumnX - reach - 128;
        var rightBoundary = PlayerSpawnPolicy.MaxColumnX + reach + 128;
        Assert.That(requests[0].Center.Y, Is.EqualTo(PlayerSpawnPolicy.InitialPosition.Y));
        Assert.That(requests[1].Center.Y, Is.EqualTo(PlayerSpawnPolicy.InitialPosition.Y));
        Assert.That(requests[0].Center.X + catalogue.Fields[requests[0].PresetIndex].Radius + 128, Is.LessThanOrEqualTo(leftBoundary));
        Assert.That(requests[1].Center.X - catalogue.Fields[requests[1].PresetIndex].Radius - 128, Is.GreaterThanOrEqualTo(rightBoundary));
        foreach (var ship in ships)
            foreach (var point in ship.ColliderPoints)
                Assert.That((double)point.X * point.X + (double)point.Y * point.Y, Is.LessThanOrEqualTo(reach * reach + 0.000001));
        var layout = await DevelopmentResourceFixture.GenerateAsync(catalogue, ships, 42, 7, () => Task.CompletedTask);
        Assert.That(layout.Fields.Count, Is.EqualTo(2));
        Assert.That(layout.Instances.Count, Is.InRange(54, 64));
        Assert.That(layout.Instances[0].InstanceId, Is.EqualTo(7));
        Assert.That(layout.NextInstanceId, Is.EqualTo(layout.Instances.Count + 7));
    }

    [Test]
    public void NegativeSpawnIndexIsRejected() => Assert.Throws<ArgumentOutOfRangeException>(() => PlayerSpawnPolicy.Position(-1));
}
