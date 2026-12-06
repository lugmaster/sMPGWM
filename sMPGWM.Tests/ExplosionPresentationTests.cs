using Godot;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.SpaceStationSystem;
using sMPGWM.Scripts.UniverseSystem;
using sMPGWM.Scripts.VfxSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Tests;

[Category("Godot")]
public sealed class ExplosionPresentationTests
{
    private static Node TestRoot => ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests");

    [Test]
    public void ShipDestructionPlaysOnceSurvivesDespawnAndCanPlayAfterRespawn()
    {
        var world = new GameWorld { AuthoritativeItems = true };
        var effects = new ExplosionPresentationController();
        TestRoot.AddChild(world);
        TestRoot.AddChild(effects);
        try
        {
            effects.Initialize(2);
            world.ExplosionRequested += effects.Play;
            var spawn = world.ApproveSpawn(1, new("fighter"));
            var ship = world.Entities[spawn.EntityId];
            ship.GlobalPosition = new Vector2(400, 500);
            ship.ShipPresentation.Snap();
            ship.ShipRuntime.SetHealthCurrent(0);
            Assert.That(effects.ActiveEffects, Is.EqualTo(1));
            Assert.That(VisibleSprite(effects).GlobalPosition, Is.EqualTo(ship.GlobalPosition));
            ship.Simulate(1d / 60);
            ship.ShipRuntime.SetHealthCurrent(0);
            Assert.That(effects.ActiveEffects, Is.EqualTo(1));
            effects.Advance(2);
            Assert.That(effects.ActiveEffects, Is.Zero);
            ship.ResetForRespawn(new Vector2(700, 800), 0);
            ship.ShipRuntime.SetHealthCurrent(0);
            Assert.That(effects.ActiveEffects, Is.EqualTo(1));
            world.Despawn(1);
            Assert.That(effects.ActiveEffects, Is.EqualTo(1));
            Assert.That(VisibleSprite(effects).GlobalPosition, Is.EqualTo(new Vector2(700, 800)));
            effects.Advance(2);
            Assert.That(effects.ActiveEffects, Is.Zero);
        }
        finally
        {
            world.ExplosionRequested -= effects.Play;
            effects.Free();
            world.Clear();
            world.Free();
        }
    }

    [Test]
    public void ClearingPresentationReturnsEveryAnimationToItsPool()
    {
        var effects = new ExplosionPresentationController();
        TestRoot.AddChild(effects);
        try
        {
            effects.Initialize(2);
            var ship = GameplayDefinitions.Current.Ships.GetById("fighter").Explosion!;
            var station = GameplayDefinitions.Current.SpaceStations.All[0].Explosion!;
            effects.Play(Vector2.Zero, ship);
            effects.Play(Vector2.One, station);
            var nodeCount = effects.GetChildCount();
            Assert.That(effects.ActiveEffects, Is.EqualTo(2));
            effects.Clear();
            Assert.That(effects.ActiveEffects, Is.Zero);
            effects.Advance(10);
            Assert.That(effects.ActiveEffects, Is.Zero);
            effects.Play(Vector2.Zero, ship);
            effects.Play(Vector2.One, station);
            Assert.That(effects.ActiveEffects, Is.EqualTo(2));
            Assert.That(effects.GetChildCount(), Is.EqualTo(nodeCount));
            Assert.That(effects.Metrics(ship).Dropped, Is.Zero);
            Assert.That(effects.Metrics(station).Dropped, Is.Zero);
        }
        finally { effects.Free(); }
    }

    [Test]
    public void DestroyedShipRestorationDoesNotReplayAnExplosion()
    {
        var source = new GameWorld { AuthoritativeItems = true };
        var restored = new GameWorld { AuthoritativeItems = true };
        TestRoot.AddChild(source);
        TestRoot.AddChild(restored);
        try
        {
            var spawn = source.ApproveSpawn(1, new("fighter"));
            source.Entities[spawn.EntityId].ShipRuntime.SetHealthCurrent(0);
            var saved = source.CaptureState(120, 0);
            var replayed = 0;
            restored.ExplosionRequested += (_, _) => replayed++;
            restored.RestoreState(saved);
            var ship = restored.Entities[spawn.EntityId];
            Assert.That(ship.ShipRuntime.IsAlive, Is.False);
            ship.Simulate(1d / 60);
            Assert.That(replayed, Is.Zero);
            ship.ResetForRespawn(Vector2.Zero, 0);
            ship.ShipRuntime.SetHealthCurrent(0);
            Assert.That(replayed, Is.EqualTo(1));
        }
        finally
        {
            source.Clear(); source.Free();
            restored.Clear(); restored.Free();
        }
    }

    [Test]
    public void ShipDeathUpdatePlaysOnceButInitialBaselineDoesNotReplay()
    {
        var world = new GameWorld();
        TestRoot.AddChild(world);
        try
        {
            var host = world.Entities[world.ApproveSpawn(1, new("fighter")).EntityId];
            var client = world.Entities[world.ApproveSpawn(2, new("fighter")).EntityId];
            var lateJoiner = world.Entities[world.ApproveSpawn(3, new("fighter")).EntityId];
            host.ShipRuntime.SetHealthCurrent(0);
            var state = new ShipGameplaySyncState();
            host.CaptureGameplaySyncState(state);
            var snapshot = new GameplaySnapshotEntry(host.EntityId, state.Revision, state.Current,
                state.Behaviours.ToArray(), state.FactionId, state.Conditions.ToArray(), state.ResolvedShipStats,
                state.EnergyCurrent, state.EnergyDepleted, state.ShieldProtectionAvailable, state.ShieldDowntimeDeadline,
                state.AuthoritativeTick, state.ConfigurationRevision)
            {
                HealthCurrent = state.HealthCurrent, InstalledShipConfiguration = state.InstalledShipConfiguration,
                AfterburnerActive = state.AfterburnerActive, ToolEnergyConsumption = state.ToolEnergyConsumption,
                Cooldowns = state.Cooldowns.ToArray()
            };
            var played = 0;
            world.ExplosionRequested += (_, _) => played++;
            Assert.That(client.ApplyGameplaySyncState(snapshot), Is.True);
            Assert.That(played, Is.EqualTo(1));
            Assert.That(client.ApplyGameplaySyncState(snapshot), Is.False);
            Assert.That(played, Is.EqualTo(1));
            Assert.That(lateJoiner.ApplyGameplaySyncState(snapshot, presentDestruction: false), Is.True);
            lateJoiner.Simulate(1d / 60);
            Assert.That(played, Is.EqualTo(1));
        }
        finally { world.Clear(); world.Free(); }
    }

    [Test]
    public void StationDestructionUpdatesPlayOnceAndDestroyedBaselineDoesNotReplay()
    {
        var client = new GameWorld();
        var lateJoiner = new GameWorld();
        try
        {
            var initial = InstallStationUniverse(client);
            InstallStationUniverse(lateJoiner);
            var played = 0;
            var joined = 0;
            client.ExplosionRequested += (position, definition) =>
            {
                Assert.That(position, Is.EqualTo(initial.Position));
                Assert.That(definition, Is.EqualTo(GameplayDefinitions.Current.SpaceStations.All[0].Explosion));
                played++;
            };
            lateJoiner.ExplosionRequested += (_, _) => joined++;
            Assert.That(client.ApplySpaceStations([initial], true), Is.True);
            Assert.That(played, Is.Zero);
            var destroyed = initial with { Health = 0, Destroyed = true, Revision = 2 };
            Assert.That(client.ApplySpaceStations([destroyed], false), Is.True);
            Assert.That(played, Is.EqualTo(1));
            Assert.That(client.ApplySpaceStations([destroyed], false), Is.True);
            Assert.That(played, Is.EqualTo(1));
            Assert.That(lateJoiner.ApplySpaceStations([destroyed], true), Is.True);
            Assert.That(joined, Is.Zero);
        }
        finally
        {
            client.Clear(); client.Free();
            lateJoiner.Clear(); lateJoiner.Free();
        }
    }

    [Test]
    public void AuthoritativeStationDestructionRequestsOneExplosion()
    {
        var world = new GameWorld { AuthoritativeItems = true };
        try
        {
            var initial = InstallStationUniverse(world) with { Active = true };
            Assert.That(world.ApplySpaceStations([initial], true), Is.True);
            var played = 0;
            world.ExplosionRequested += (_, _) => played++;
            world.DamageSpaceStation(initial.Id, 100000, 2);
            world.DamageSpaceStation(initial.Id, 100000, 2);
            Assert.That(played, Is.EqualTo(1));
        }
        finally { world.Clear(); world.Free(); }
    }

    private static Sprite2D VisibleSprite(ExplosionPresentationController effects)
    {
        foreach (var child in effects.GetChildren())
            if (child is Sprite2D { Visible: true } sprite) return sprite;
        throw new AssertionException("Expected a visible explosion sprite.");
    }

    private static SpaceStationSnapshot InstallStationUniverse(GameWorld world)
    {
        SpaceStationPreparation.Prepare(GameplayDefinitions.Current.SpaceStations.All);
        var universe = UniverseGenerator.GenerateDefault();
        world.InstallUniverse(universe);
        foreach (var planet in universe.Bodies)
            if (planet.Role == UniverseBodyRole.Planet)
                return new(1, 0, planet.Id, planet.Position + new Vector2(10000, 0),
                    1200, 0, 6, 2, false, false, 1);
        throw new AssertionException("Test universe requires a planet.");
    }
}
