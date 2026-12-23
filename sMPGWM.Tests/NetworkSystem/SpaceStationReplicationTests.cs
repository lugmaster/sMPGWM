using Godot;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.AsteroidSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.SpaceStationSystem;
using sMPGWM.Scripts.UniverseSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Tests.NetworkSystem;

[Category("Godot")]
public sealed class SpaceStationReplicationTests
{
    [Test]
    public void InvalidMixedBaselineLeavesMiningAndStationsUnchanged()
    {
        var world = new GameWorld();
        using var source = new WorldLootStore(new ItemStore());
        try
        {
            var station = InstallUniverse(world);
            source.Spawn("iron_ore", 1, Vector2.Zero, Vector2.Zero);
            source.Spawn("iron_ore", 1, Vector2.One, Vector2.Zero);
            var loot = source.Capture();
            loot[1] = loot[1] with { Items = loot[0].Items };
            var mining = new AsteroidMiningSnapshot(1, 100, 100, 0, 0, 0, true, 1, 1, -1);
            var replication = new WorldResourceReplication();
            Assert.That(replication.Apply(new(1, true, 0, 1, loot, [], [station], []), world),
                Is.EqualTo(WorldResourceAdmission.Rejected));
            Assert.That(world.SpaceStations, Is.Empty);
            Assert.That(world.Loot.Drops, Is.Empty);
            Assert.That(world.ValidateAsteroidMiningStates([mining], false), Is.False);
            Assert.That(replication.HasBaseline, Is.False);
        }
        finally { world.Clear(); world.Free(); }
    }

    private static SpaceStationSnapshot InstallUniverse(GameWorld world)
    {
        SpaceStationPreparation.Prepare(GameplayDefinitions.Current.SpaceStations.All);
        var universe = UniverseGenerator.GenerateDefault();
        world.InstallUniverse(universe);
        foreach (var planet in universe.Bodies)
            if (planet.Role == UniverseBodyRole.Planet)
                return new(1, 0, planet.Id, planet.Position + new Vector2(10000, 0),
                    1200, 0, 0, 6, 2, false, false, 1);
        throw new InvalidOperationException("Test universe requires a planet.");
    }

    [Test]
    public void PirateStationEnergyAndShieldRecoverySurviveJoinAndHostRestoration()
    {
        var host = new GameWorld { AuthoritativeItems = true };
        var client = new GameWorld();
        var restored = new GameWorld { AuthoritativeItems = true };
        try
        {
            var initial = InstallUniverse(host);
            client.InstallUniverse(host.Universe!);
            var definitions = GameplayDefinitions.Current.SpaceStations;
            var index = definitions.GetIndexById("pirate_station_t2");
            var pirate = definitions.All[index];
            var row = initial with
            {
                DefinitionIndex = index, Health = pirate.Health, Energy = 13.5, Shield = 10, ShieldDowntimeRemaining = 0,
                ShieldRecoveryRestored = pirate.ShieldCapacity - pirate.ShieldRecoveryPerSecond / 2
            };
            Assert.That(host.ApplySpaceStations([row], true), Is.True);
            var publisher = new WorldResourceReplication();
            publisher.PrepareBaseline(host);
            using var wire = publisher.EncodeChunk("session", 0);
            Assert.That(WorldResourceCodec.TryDecode(wire, "session", out var packet), Is.True);
            Assert.That(new WorldResourceReplication().Apply(packet, client), Is.EqualTo(WorldResourceAdmission.Complete));
            Assert.That(client.SpaceStations[0].Runtime.Energy, Is.EqualTo(13.5));
            Assert.That(client.SpaceStations[0].Runtime.ShieldRecoveryRestored, Is.EqualTo(row.ShieldRecoveryRestored));
            var invalid = row with { Revision = 2, Energy = pirate.EnergyStorage + 1 };
            Assert.That(client.ApplySpaceStations([invalid], false), Is.False);
            invalid = row with { Revision = 2, ShieldRecoveryRestored = pirate.ShieldCapacity };
            Assert.That(client.ApplySpaceStations([invalid], false), Is.False);
            invalid = row with { Revision = 2, LastRefreshTime = double.MaxValue };
            Assert.That(client.ApplySpaceStations([invalid], false), Is.False);
            Assert.That(client.CaptureSpaceStations()[0], Is.EqualTo(row));
            restored.RestoreState(host.CaptureState(120, 0));
            var runtime = restored.SpaceStations[0].Runtime;
            Assert.That(runtime.Energy, Is.EqualTo(13.5));
            Assert.That(runtime.ShieldRecoveryRestored, Is.EqualTo(row.ShieldRecoveryRestored));
            runtime.Refresh(row.LastRefreshTime + 1);
            Assert.That(runtime.ShieldRecoveryRestored, Is.Null);
            var restoredPoints = (pirate.ShieldRecoveryPerSecond + pirate.ShieldRegenerationPerSecond) / 2;
            Assert.That(runtime.Shield, Is.EqualTo(row.Shield + restoredPoints).Within(1e-9));
            Assert.That(runtime.Energy, Is.EqualTo(row.Energy + pirate.EnergyRegenerationPerSecond -
                pirate.ShieldRegenerationPerSecond * pirate.EnergyPerShieldPoint / 2).Within(1e-9));
        }
        finally
        {
            host.Clear(); host.Free();
            client.Clear(); client.Free();
            restored.Clear(); restored.Free();
        }
    }

    [Test]
    public void DestroyedStationSurvivesLateJoinAndCannotBeRevivedByOlderOrNewerRows()
    {
        var world = new GameWorld();
        var lateJoiner = new GameWorld();
        var replication = new WorldResourceReplication();
        try
        {
            var initial = InstallUniverse(world);
            InstallUniverse(lateJoiner);
            Assert.That(replication.Apply(new(1, true, 0, 1, [], [], [initial], []), world),
                Is.EqualTo(WorldResourceAdmission.Complete));
            var destroyed = initial with { Health = 0, Destroyed = true, Revision = 2 };
            Assert.That(replication.Apply(new(2, false, 0, 1, [], [], [destroyed], []), world),
                Is.EqualTo(WorldResourceAdmission.Complete));
            Assert.That(replication.Apply(new(3, false, 0, 1, [], [], [initial], []), world),
                Is.EqualTo(WorldResourceAdmission.Complete));
            Assert.That(world.SpaceStations[0].Runtime.Destroyed, Is.True);
            Assert.That(replication.Apply(new(4, false, 0, 1, [], [], [initial with { Revision = 3 }], []), world),
                Is.EqualTo(WorldResourceAdmission.Rejected));
            var publisher = new WorldResourceReplication();
            publisher.PrepareBaseline(world);
            using var wire = publisher.EncodeChunk("session", 0);
            Assert.That(WorldResourceCodec.TryDecode(wire, "session", out var baseline), Is.True);
            Assert.That(new WorldResourceReplication().Apply(baseline, lateJoiner), Is.EqualTo(WorldResourceAdmission.Complete));
            Assert.That(lateJoiner.CaptureSpaceStations(), Is.EqualTo(new[] { destroyed }));
        }
        finally { world.Clear(); world.Free(); lateJoiner.Clear(); lateJoiner.Free(); }
    }

    [Test]
    public void DuplicateStationAcrossChunksRejectsWholeStationBaseline()
    {
        var world = new GameWorld();
        var replication = new WorldResourceReplication();
        try
        {
            var initial = InstallUniverse(world);
            Assert.That(replication.Apply(new(1, true, 0, 2, [], [], [initial], []), world),
                Is.EqualTo(WorldResourceAdmission.Pending));
            Assert.That(replication.Apply(new(1, true, 1, 2, [], [], [initial], []), world),
                Is.EqualTo(WorldResourceAdmission.Rejected));
            Assert.That(world.SpaceStations, Is.Empty);
            Assert.That(replication.HasBaseline, Is.False);
        }
        finally { world.Clear(); world.Free(); }
    }

    [Test]
    public void WorldCaptureRestoresInactiveRecoveryStateAndPermanentDestruction()
    {
        var world = new GameWorld { AuthoritativeItems = true };
        var restored = new GameWorld { AuthoritativeItems = true };
        try
        {
            var initial = InstallUniverse(world);
            var destroyed = initial with { Id = 2, Position = initial.Position + new Vector2(1000, 0), Health = 0, Destroyed = true };
            Assert.That(world.ApplySpaceStations([initial, destroyed], true), Is.True);
            var saved = world.CaptureState(120, 0);
            restored.RestoreState(saved);
            Assert.That(restored.CaptureSpaceStations(), Is.EqualTo(new[] { initial, destroyed }));
            restored.SpaceStations[0].Runtime.Refresh(5);
            Assert.That(restored.SpaceStations[0].Runtime.Health, Is.EqualTo(1350));
            Assert.That(restored.SpaceStations[0].Runtime.ShieldDowntimeRemaining, Is.EqualTo(3));
            restored.SpaceStations[1].Runtime.Refresh(100);
            Assert.That(restored.SpaceStations[1].Runtime.Destroyed, Is.True);
        }
        finally { world.Clear(); world.Free(); restored.Clear(); restored.Free(); }
    }
}
