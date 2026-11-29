using Godot;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.UniverseSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Tests.WorldSystem;

[Category("Godot")]
public sealed class WorldPresentationBoundaryTests
{
    [Test]
    public void LocalParticipantBindsAndReleasesWithoutAPlayerController()
    {
        var world = new GameWorld();
        var changes = new List<PlayerSession?>();
        world.LocalParticipantChanged += changes.Add;
        try
        {
            world.BindLocalPeer(1);
            world.ApproveSpawn(2, new("fighter"));
            Assert.That(world.LocalParticipant, Is.Null);
            world.ApproveSpawn(1, new("fighter"));
            var owner = world.Players[1];
            Assert.That(world.LocalParticipant, Is.SameAs(owner));
            world.BindLocalPeer(1);
            world.Despawn(1);
            Assert.That(changes, Is.EqualTo(new PlayerSession?[] { owner, null }));
            world.BindLocalPeer(2);
            Assert.That(world.LocalParticipant, Is.SameAs(world.Players[2]));
            world.Clear();
            Assert.That(world.LocalParticipant, Is.Null);
        }
        finally { world.Free(); }
    }

    [Test]
    public void DiscoveryRunsWithoutRendererAndFiltersCircularBoundary()
    {
        var world = new GameWorld();
        var updater = new CelestialDiscoveryUpdater(world);
        try
        {
            var universe = UniverseGenerator.GenerateDefault();
            var body = universe.Bodies[0];
            world.InstallUniverse(universe with { Bodies = [body] });
            world.DiscoveredCelestials[0] = false;
            world.ApproveSpawn(1, new("fighter"));
            var ship = world.Players[1].ControlledShip!;
            var radius = body.CoreRadius * 1.1f / sMPGWM.Scripts.GameConfigSystem.GameConfig.CelestialParallaxFactor;
            ship.Position = body.Position + Vector2.One * radius * .9f;
            updater._PhysicsProcess(.1);
            Assert.That(world.DiscoveredCelestials[0], Is.False, "Outside circle but inside broadphase rectangle.");
            ship.Position = body.Position;
            updater._PhysicsProcess(.1);
            Assert.That(world.DiscoveredCelestials[0], Is.True);
        }
        finally { updater.Free(); world.Free(); }
    }
}
