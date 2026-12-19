using Godot;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.SpaceStationSystem;
using sMPGWM.Scripts.UniverseSystem;
using sMPGWM.Scripts.VfxSystem;
using sMPGWM.Scripts.WeaponSystem;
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
            AssertSingleVoice(effects, ship.Definition.Presentation.Explosion!, ship.GlobalPosition);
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
    public void ConfirmedRocketImpactUsesOneSharedExplosionAndExpiryIsSilent()
    {
        var session = Guid.NewGuid();
        var shots = new ShotPresentationController();
        var explosions = new ExplosionPresentationController();
        TestRoot.AddChild(shots);
        TestRoot.AddChild(explosions);
        try
        {
            explosions.Initialize(2);
            shots.Initialize(VfxAssetProvider.Current);
            shots.Clear(0, session);
            shots.ExplosionRequested += explosions.PlayImpact;
            var profile = GameplayDefinitions.Current.WeaponPresentations.GetById("rocket_standard");
            var impact = new ProjectileEvent(session, 10, 1, 1, 1, 1, 0, profile.Index,
                default, default, 0, new(250, -10), Vector2.Left, true, ProjectileEventKind.Impact);
            shots.EnqueueProjectile(impact);
            shots.EnqueueProjectile(impact);
            shots.EnqueueProjectile(impact with { Item = 2, Kind = ProjectileEventKind.Expire,
                Normal = Vector2.Zero, ShieldContact = false });
            shots.Advance(10, 9);
            Assert.That(explosions.ActiveEffects, Is.Zero);
            shots.Advance(10);
            Assert.That(explosions.ActiveEffects, Is.EqualTo(1));
            Assert.That(shots.ImpactMetrics(profile.Index).Active, Is.Zero);
            Assert.That(shots.ShieldMetrics.Active, Is.EqualTo(1));
            var sprite = VisibleSprite(explosions);
            Assert.That(sprite.GlobalPosition, Is.EqualTo(impact.Position));
            Assert.That(sprite.Hframes, Is.EqualTo(60));
            Assert.That(sprite.Vframes, Is.EqualTo(1));
            Assert.That(sprite.GetRect().Size, Is.EqualTo(new Vector2(128, 128)));
            var voice = shots.GetNode<AudioStreamPlayer2D>("ImpactVoice0");
            Assert.That(voice.Bus.ToString(), Is.EqualTo("Explosions"));
            Assert.That(VfxAssetProvider.Current.GetSound(profile.ShieldImpactSound).Streams, Does.Contain(voice.Stream));
            Assert.That(voice.GlobalPosition, Is.EqualTo(impact.Position));
            Assert.That(shots.GetNode<AudioStreamPlayer2D>("ImpactVoice1").Stream, Is.Null);
            Assert.That(explosions.GetNode<AudioStreamPlayer2D>("ExplosionVoice0").Stream, Is.Null);
            explosions.Advance(.25);
            Assert.That(sprite.Frame, Is.EqualTo(15));
            explosions.Advance(.75);
            Assert.That(explosions.ActiveEffects, Is.Zero);
        }
        finally
        {
            shots.ExplosionRequested -= explosions.PlayImpact;
            shots.Free();
            explosions.Free();
        }
    }

    [Test]
    public void WeaponImpactOwnsHullAndShieldSoundWhenTheExplosionAlsoHasAudio()
    {
        var data = GameplayDefinitions.Current;
        var explosion = data.Explosions.GetById("explosion_red");
        var weapon = data.WeaponPresentations.GetById("rocket_standard") with
        {
            Index = 0,
            ImpactExplosion = explosion,
            ShieldImpactSound = data.SoundEffects.GetById("shield_hit")
        };
        var session = Guid.NewGuid();
        var world = new GameWorld();
        var network = new NetworkManager { GameWorld = world };
        var shots = new ShotPresentationController();
        var explosions = new ExplosionPresentationController();
        TestRoot.AddChild(shots);
        TestRoot.AddChild(explosions);
        try
        {
            explosions.Initialize(3);
            shots.Initialize(new VfxAssetProvider([], [weapon], []));
            shots.Clear(0, session);
            using var binding = new ExplosionPresentationBinding(world, network, shots, explosions);
            var impact = new ProjectileEvent(session, 10, 1, 1, 1, 1, 0, 0,
                default, default, 0, new(250, -10), Vector2.Left, false, ProjectileEventKind.Impact);
            shots.EnqueueProjectile(impact);
            shots.EnqueueProjectile(impact with { Item = 2, ShieldContact = true });
            shots.Advance(10);
            Assert.That(explosions.Metrics(explosion).Active, Is.EqualTo(2));
            Assert.That(explosions.AudioMetrics.HighWater, Is.Zero);
            Assert.That(shots.ImpactAudioMetrics.HighWater, Is.EqualTo(2));
            Assert.That(VfxAssetProvider.Current.GetSound(weapon.MetalImpactSound).Streams,
                Does.Contain(shots.GetNode<AudioStreamPlayer2D>("ImpactVoice0").Stream));
            Assert.That(VfxAssetProvider.Current.GetSound(weapon.ShieldImpactSound).Streams,
                Does.Contain(shots.GetNode<AudioStreamPlayer2D>("ImpactVoice1").Stream));

            explosions.Play(Vector2.Zero, explosion);
            AssertSingleVoice(explosions, explosion, Vector2.Zero);
        }
        finally
        {
            explosions.Free();
            shots.Free();
            network.Free();
            world.Free();
        }
    }

    [Test]
    public void ClearingPresentationResetsAnimationsAndPositionalSoundsForReuse()
    {
        var effects = new ExplosionPresentationController { Position = new Vector2(32, -40) };
        TestRoot.AddChild(effects);
        try
        {
            effects.Initialize(2);
            var ship = GameplayDefinitions.Current.Ships.GetById("fighter").Presentation.Explosion!;
            var station = GameplayDefinitions.Current.SpaceStations.All[0].Presentation.Explosion!;
            var nodeCount = effects.GetChildCount();
            effects.Play(Vector2.Zero, ship);
            effects.Play(Vector2.One, station);
            effects.Advance(0.1);
            Assert.That(effects.ActiveEffects, Is.EqualTo(2));
            AssertSingleVoice(effects, ship, Vector2.Zero);
            AssertSingleVoice(effects, station, Vector2.One);
            effects.Clear();
            Assert.That(effects.ActiveEffects, Is.Zero);
            foreach (var child in effects.GetChildren())
                if (child is AudioStreamPlayer2D voice)
                {
                    Assert.That(voice.Playing, Is.False);
                    Assert.That(voice.Stream, Is.Null);
                }
            effects.Advance(10);
            Assert.That(effects.ActiveEffects, Is.Zero);
            effects.Play(Vector2.One, ship);
            effects.Play(Vector2.Zero, station);
            AssertSingleVoice(effects, ship, Vector2.One);
            AssertSingleVoice(effects, station, Vector2.Zero);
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
                Assert.That(definition, Is.EqualTo(GameplayDefinitions.Current.SpaceStations.All[0].Presentation.Explosion));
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

    private static void AssertSingleVoice(ExplosionPresentationController effects, ExplosionDefinition definition, Vector2 position)
    {
        var sound = VfxAssetProvider.Current.GetExplosion(definition).Audio;
        Assert.That(sound, Is.Not.Null);
        var count = 0;
        foreach (var child in effects.GetChildren())
        {
            if (child is not AudioStreamPlayer2D voice || voice.Stream == null) continue;
            foreach (var stream in sound!.Streams)
            {
                if (stream != voice.Stream) continue;
                Assert.That(voice.Bus.ToString(), Is.EqualTo("Explosions"));
                Assert.That(voice.Playing, Is.True);
                Assert.That(voice.GlobalPosition, Is.EqualTo(position));
                count++;
            }
        }
        Assert.That(count, Is.EqualTo(1));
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
                    1200, 0, 0, 6, 2, false, false, 1);
        throw new AssertionException("Test universe requires a planet.");
    }
}
