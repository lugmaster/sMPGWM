using Godot;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Tests.ShipSystem;

[Category("Godot")]
public class EnemySpawningTests
{
    [Test]
    public void FixturePublishesCompleteShipOnceAndRestoresWithoutReseeding()
    {
        var world = new GameWorld { AuthoritativeItems = true };
        var restored = new GameWorld { AuthoritativeItems = true };
        var root = ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests");
        root.AddChild(world);
        root.AddChild(restored);
        try
        {
            var announcements = 0;
            world.EntitySpawned += ship =>
            {
                announcements++;
                Assert.That(ship.Runtime.FactionId, Is.EqualTo(2));
                Assert.That(ship.ControllingPlayer, Is.Null);
                Assert.That(ship.EntityInventory, Is.Not.Null);
                Assert.That(ship.EntityInventory.Items, Is.SameAs(world.Items));
                Assert.That(ship.EntityInventory.Container.Entities, Is.All.Null);
                var equipped = 0;
                foreach (var item in ship.Equipment.Container.Entities) if (item != null) equipped++;
                Assert.That(equipped, Is.EqualTo(7));
                Assert.That(ship.Position, Is.EqualTo(new Vector2(640, 100)));
                Assert.That(ship.Velocity, Is.EqualTo(Vector2.Zero));
            };
            var fixture = new DevelopmentSpawningFixture();
            fixture.Apply(world);
            fixture.Apply(world);
            Assert.That(announcements, Is.EqualTo(1));
            Assert.That(world.Players, Is.Empty);
            restored.RestoreState(world.CaptureState(0, 0));
            new DevelopmentSpawningFixture().Apply(restored);
            Assert.That(restored.Entities.Count, Is.EqualTo(1));
            foreach (var ship in restored.Entities.Values)
                Assert.That(ship.EntityInventory.Container.Entities, Is.All.Null);
            world.Clear();
            restored.Clear();
            Assert.That(world.Items.IsEmpty, Is.True);
            Assert.That(restored.Items.IsEmpty, Is.True);
        }
        finally { world.Free(); restored.Free(); }
    }

    [Test]
    public void ReplicaCannotExecuteHostSpawn()
    {
        var world = new GameWorld();
        try
        {
            new DevelopmentSpawningFixture().Apply(world);
            Assert.That(world.Entities, Is.Empty);
            Assert.Throws<InvalidOperationException>(() => world.SpawnHostileShip("alien_fighter", Vector2.Zero, 0, 2));
        }
        finally { world.Free(); }
    }
}
