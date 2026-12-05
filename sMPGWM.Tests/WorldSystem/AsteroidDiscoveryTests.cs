using Godot;
using sMPGWM.Scripts.AsteroidSystem;
using sMPGWM.Scripts.WorldSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Tests.Support;

namespace sMPGWM.Tests.WorldSystem;

[Category("Godot")]
public sealed class AsteroidDiscoveryTests
{
    [Test]
    public void DiscoverySurvivesDisconnectAndRemainsPrivateToTheAccount()
    {
        using var context = new TestWorldContext();
        var world = context.GameWorld;
        world.EnrollPlayer(1, "account-one");
        world.EnrollPlayer(2, "account-two");
        world.ApproveSpawn(1, new PlayerStartupData("fighter"));
        world.ApproveSpawn(2, new PlayerStartupData("fighter"));
        var ship = world.Players[1].ControlledShip!;
        ship.Position = new Vector2(100000, 100000);
        world.Players[2].ControlledShip!.Position = Vector2.Zero;
        world.SetAsteroidFieldDescriptors([new AsteroidFieldRecord(1, 0, ship.Position, 150) { Radius = 1000 }]);
        world.UpdateAsteroidDiscovery();
        Assert.That(world.CaptureAsteroidDiscoveries(1), Is.EqualTo(new[] { 1 }));
        Assert.That(world.CaptureAsteroidDiscoveries(2), Is.Empty);
        world.Despawn(1);
        world.EnrollPlayer(3, "account-one");
        Assert.That(world.CaptureAsteroidDiscoveries(3), Is.EqualTo(new[] { 1 }));
        world.Clear();
        Assert.That(world.AsteroidFieldDescriptors, Is.Empty);
        Assert.That(world.CaptureAsteroidDiscoveries(3), Is.Empty);
    }

    [Test]
    public void ClientDiscoveryRequiresKnownDescriptorsAndDoesNotInstantiateAsteroids()
    {
        using var context = new TestWorldContext(authoritative: false);
        var world = context.GameWorld;
        Assert.That(world.ApplyAsteroidDiscoveries([1]), Is.False);
        world.SetAsteroidFieldDescriptors([new AsteroidFieldRecord(1, 0, new Vector2(50000, 50000), 150) { Radius = 1000 }]);
        Assert.That(world.ApplyAsteroidDiscoveries([1]), Is.True);
        Assert.That(world.IsAsteroidFieldDiscovered(1), Is.True);
        Assert.That(world.Asteroids, Is.Null);
        Assert.That(world.AsteroidInstanceCount, Is.Zero);
    }

    [TestCase(1000000000f)]
    [TestCase(30000000000000f)]
    public void InvalidDescriptorReplacementPreservesPublishedMapState(float radius)
    {
        using var context = new TestWorldContext(authoritative: false);
        var world = context.GameWorld;
        var original = new AsteroidFieldRecord(1, 0, Vector2.Zero, 150) { Radius = 1000 };
        world.SetAsteroidFieldDescriptors([original]);
        Assert.That(world.ApplyAsteroidDiscoveries([1]), Is.True);
        Assert.Throws<ArgumentException>(() => world.SetAsteroidFieldDescriptors(
            [original with { FieldId = 2, Radius = radius }]));
        Assert.That(world.AsteroidFieldDescriptors, Is.EqualTo(new[] { original }));
        Assert.That(world.IsAsteroidFieldDiscovered(1), Is.True);
    }
}
