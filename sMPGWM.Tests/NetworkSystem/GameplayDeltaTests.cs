using Godot;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.StatSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Tests.NetworkSystem;

[Category("Godot")]
public sealed class GameplayDeltaTests
{
    [Test]
    public void FullAndIncrementalShieldContactsRejectMalformedOrUnconfirmedHits()
    {
        var definitions = GameplayTestData.Load();
        using var host = ShipRuntimeFixture.WithCombatSystems();
        using var publisher = new GameplayDeltaState();
        host.ResolveDamage(1);
        var state = host.CaptureForSync();
        state.LatestShieldContact = new(state.Revision, Vector2.Zero);
        using var row = GameplaySnapshotCodec.Encode(Guid.NewGuid().ToString("N"), state);
        using var rows = new Godot.Collections.Array { row };
        using var resources = publisher.Encode(1, state)![5].AsGodotArray();
        Assert.That(GameplaySnapshotCodec.TryDecode(rows, definitions, out var decoded), Is.True);
        Assert.That(decoded[0].LatestShieldContact, Is.EqualTo(state.LatestShieldContact));
        Assert.That(GameplayDeltaState.TryReadResources(resources, definitions, out var update), Is.True);
        Assert.That(update.LatestShieldContact, Is.EqualTo(state.LatestShieldContact));

        void Reject(Variant value)
        {
            row[21] = value;
            resources[13] = value;
            Assert.That(GameplaySnapshotCodec.TryDecode(rows, definitions, out _), Is.False);
            Assert.That(GameplayDeltaState.TryReadResources(resources, definitions, out _), Is.False);
        }

        using var contact = new Godot.Collections.Array { state.Revision, 0f };
        Reject(1);
        Reject(contact);
        contact.Add(float.NaN);
        Reject(contact);
        contact[2] = 0;
        Reject(contact);
        contact[2] = 0f;
        contact[0] = 0;
        Reject(contact);
        contact[0] = state.Revision + 1;
        Reject(contact);
    }

    [Test]
    public void RepeatedShieldContactsReuseThePublicationBuffer()
    {
        using var host = ShipRuntimeFixture.WithCombatSystems();
        using var publisher = new GameplayDeltaState();
        void Publish(int i)
        {
            host.ResolveDamage(.01);
            var state = host.CaptureForSync();
            state.LatestShieldContact = new(state.Revision, new Vector2(i, -i));
            publisher.Encode(1, state);
        }

        for (var i = 0; i < 100; i++) Publish(i);
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 1000; i++) Publish(i);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.That(allocated, Is.Zero);
        using var delta = publisher.RowVariant.AsGodotArray();
        using var resources = delta[5].AsGodotArray();
        Assert.That(GameplayDeltaState.TryReadResources(resources, GameplayDefinitions.Current, out var update), Is.True);
        Assert.That(update.LatestShieldContact, Is.EqualTo(new ShieldContact(host.Revision, new(999, -999))));
    }

    [Test]
    public void HealthCapacityModifiersReplicateWithResourcesAgainstTheNewMaximum()
    {
        var definitions = GameplayTestData.Load();
        var world = new GameWorld();
        using var publisher = new GameplayDeltaState();
        using var receiver = new GameplayDeltaReceiver();
        using var host = new ShipRuntime(150);
        host.InitializeResources();
        host.SetFaction(7);
        try
        {
            world.ApproveSpawn(1, PlayerStartupData.Create());
            var ship = world.Players[1].ControlledShip!;
            string? Resolve(int index) => index == 1 ? ship.EntityId : null;
            Assert.That(receiver.Apply(new() { publisher.Encode(1, host.CaptureForSync())! }, world, definitions, Resolve), Is.True);
            var source = new StatContributionSource(StatContributionKind.Player, 1);
            host.SetStatModifiers(source, [new(ShipStat.HealthCapacity, StatModifierOperation.Flat, 150)]);
            host.SetHealthCurrent(250);
            Assert.That(receiver.Apply(new() { publisher.Encode(1, host.CaptureForSync())! }, world, definitions, Resolve), Is.True);
            Assert.That(ship.ShipRuntime.ResolvedShipStats.HealthCapacity, Is.EqualTo(300));
            Assert.That(ship.ShipRuntime.Health.Current, Is.EqualTo(250));
            host.SetHealthCurrent(200);
            var resources = publisher.Encode(1, host.CaptureForSync())!;
            Assert.That(resources[3].AsGodotArray(), Is.Empty);
            Assert.That(receiver.Apply(new() { resources }, world, definitions, Resolve), Is.True);
            host.RemoveStatModifiers(source);
            Assert.That(receiver.Apply(new() { publisher.Encode(1, host.CaptureForSync())! }, world, definitions, Resolve), Is.True);
            Assert.That(ship.ShipRuntime.ResolvedShipStats.HealthCapacity, Is.EqualTo(150));
            Assert.That(ship.ShipRuntime.Health.Current, Is.EqualTo(150));
        }
        finally { world.Clear(); world.Free(); }
    }

    [Test]
    public void ResourcePublicationReusesStorageWithoutAllocating()
    {
        using var host = new ShipRuntime(100);
        host.InitializeResources();
        using var publisher = new GameplayDeltaState();
        var first = publisher.Encode(1, host.CaptureForSync());
        for (var i = 0; i < 100; i++)
        {
            host.SetHealthCurrent(90 + i % 2);
            publisher.Encode(1, host.CaptureForSync());
        }
        var before = GC.GetAllocatedBytesForCurrentThread();
        Godot.Collections.Array? last = null;
        for (var i = 0; i < 1000; i++)
        {
            host.SetHealthCurrent(90 + i % 2);
            last = publisher.Encode(1, host.CaptureForSync());
        }
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        // Cached array Variants eliminate the warmed resource encoder wrapper allocations.
        Assert.That(allocated, Is.Zero);
        Assert.That(last, Is.SameAs(first));
        Assert.That(last![5].AsGodotArray()[9].AsDouble(), Is.EqualTo(91));
    }

    [Test]
    public void PreparedConfigurationAndEffectsMatchFullSnapshotSchema()
    {
        var definitions = GameplayTestData.Load();
        using var host = new ShipRuntime(100);
        host.ApplyTestStats(new ResolvedShipStats(10, 20, 1, 1, 1, 10, 0, 100,
            1000, 2000, 1000, 120, 0, 100) { HealthCapacity = 100 }, 1);
        host.InitializeResources();
        Assert.That(host.TrySpendEnergy(5), Is.True);
        host.SetFaction(7);
        host.SetCondition(definitions.Conditions.GetById("dead"), true);
        using var publisher = new GameplayDeltaState();
        using var full = GameplaySnapshotCodec.Encode(Guid.NewGuid().ToString("N"), host.CaptureForSync());
        var delta = publisher.Encode(1, host.CaptureForSync())!;
        using var rebuilt = full.Duplicate();
        var configuration = delta[3].AsGodotArray();
        var effects = delta[4].AsGodotArray();
        var resources = delta[5].AsGodotArray();
        for (var i = 0; i < configuration.Count; i++) rebuilt[GameplayDeltaState.ConfigurationFields[i]] = configuration[i];
        for (var i = 0; i < effects.Count; i++) rebuilt[GameplayDeltaState.EffectFields[i]] = effects[i];
        for (var i = 0; i < resources.Count; i++) rebuilt[GameplayDeltaState.ResourceFields[i]] = resources[i];
        using var fullRows = new Godot.Collections.Array { full };
        using var rebuiltRows = new Godot.Collections.Array { rebuilt };
        Assert.That(GameplaySnapshotCodec.TryDecode(fullRows, definitions, out var expected), Is.True);
        Assert.That(GameplaySnapshotCodec.TryDecode(rebuiltRows, definitions, out var actual), Is.True);
        Assert.That(actual[0].Stats, Is.EqualTo(expected[0].Stats));
        Assert.That(actual[0].Conditions, Is.EqualTo(expected[0].Conditions));
        Assert.That(actual[0].FactionId, Is.EqualTo(expected[0].FactionId));
        Assert.That(actual[0].InstalledShipConfiguration, Is.EqualTo(expected[0].InstalledShipConfiguration));
        Assert.That(actual[0].HealthCurrent, Is.EqualTo(expected[0].HealthCurrent));
    }

    [Test]
    public void ResourceChangesDoNotResendConfigurationOrEffectsAndRoundTrip()
    {
        var definitions = GameplayTestData.Load();
        var world = new GameWorld();
        using var publisher = new GameplayDeltaState();
        using var receiver = new GameplayDeltaReceiver();
        using var host = new ShipRuntime(100);
        host.ApplyTestStats(new ResolvedShipStats(10, 20, 1, 1, 1, 10, 0, 100,
            6, 15, 1000, 60, 0, 100) { HealthCapacity = 100, EnergyPerShieldPoint = 1 }, 1);
        host.InitializeResources();
        Assert.That(host.TrySpendEnergy(5), Is.True);
        try
        {
            world.ApproveSpawn(1, PlayerStartupData.Create());
            var ship = world.Players[1].ControlledShip!;
            string? Resolve(int index) => index == 1 ? ship.EntityId : null;
            var first = publisher.Encode(1, host.CaptureForSync())!;
            Assert.That(first[3].AsGodotArray().Count, Is.EqualTo(4));
            Assert.That(first[4].AsGodotArray().Count, Is.EqualTo(GameplayDeltaState.EffectFields.Length));
            Assert.That(receiver.Apply(new() { first }, world, definitions, Resolve), Is.True);
            host.AdvanceResources(1);
            var delta = publisher.Encode(1, host.CaptureForSync())!;
            Assert.That(delta[3].AsGodotArray(), Is.Empty);
            Assert.That(delta[4].AsGodotArray(), Is.Empty);
            Assert.That(receiver.Apply(new() { delta }, world, definitions, Resolve), Is.True);
            Assert.That(ship.ShipRuntime.Energy.Current, Is.EqualTo(host.Energy.Current));
            Assert.That(publisher.Encode(1, host.CaptureForSync()), Is.Null);

            Assert.That(host.TrySpendEnergy(host.Energy.Current), Is.True);
            Assert.That(receiver.Apply(new() { publisher.Encode(1, host.CaptureForSync())! }, world, definitions, Resolve), Is.True);
            Assert.That(ship.ShipRuntime.ShieldProtectionAvailable, Is.False);
            Assert.That(ship.ShipRuntime.WeaponsAvailable, Is.False);
            host.AdvanceResources(2);
            Assert.That(receiver.Apply(new() { publisher.Encode(1, host.CaptureForSync())! }, world, definitions, Resolve), Is.True);
            Assert.That(ship.ShipRuntime.Energy.Current, Is.EqualTo(1));
            Assert.That(ship.ShipRuntime.ShieldProtectionAvailable, Is.True);
            Assert.That(ship.ShipRuntime.WeaponsAvailable, Is.True);

            host.ResolveDamage(100);
            for (var tick = 3; tick <= 72; tick++) host.AdvanceResources(tick);
            host.ResolveDamage(1);
            Assert.That(receiver.Apply(new() { publisher.Encode(1, host.CaptureForSync())! }, world, definitions, Resolve), Is.True);
            Assert.That(ship.ShipRuntime.ShieldRecoveryRestored, Is.EqualTo(host.ShieldRecoveryRestored));
            Assert.That(ship.ShipRuntime.ShieldRegenerationPerSecond, Is.EqualTo(15));
            Assert.That(ship.ShipRuntime.ShieldRecoveryRestored, Is.GreaterThan(ship.ShipRuntime.Shield.Current));

            host.SetFaction(7);
            var config = publisher.Encode(1, host.CaptureForSync())!;
            Assert.That(config[3].AsGodotArray().Count, Is.EqualTo(4));
            Assert.That(config[4].AsGodotArray(), Is.Empty);
            Assert.That(receiver.Apply(new() { config }, world, definitions, Resolve), Is.True);
            Assert.That(ship.ShipRuntime.FactionId, Is.EqualTo(7));

            host.SetCondition(definitions.Conditions.GetById("dead"), true);
            var death = publisher.Encode(1, host.CaptureForSync())!;
            Assert.That(death[4].AsGodotArray().Count, Is.EqualTo(GameplayDeltaState.EffectFields.Length));
            Assert.That(receiver.Apply(new() { death }, world, definitions, Resolve), Is.True);
            Assert.That(ship.ShipRuntime.IsAlive, Is.False);
        }
        finally { world.Clear(); world.Free(); }
    }

    [Test]
    public void RejectedConfigurationAndEffectBatchCanRetryWithoutLeakingStagedState()
    {
        var definitions = GameplayTestData.Load();
        var world = new GameWorld();
        using var receiver = new GameplayDeltaReceiver();
        using var firstPublisher = new GameplayDeltaState();
        using var secondPublisher = new GameplayDeltaState();
        using var firstHost = new ShipRuntime(100);
        using var secondHost = new ShipRuntime(100);
        firstHost.InitializeResources(); secondHost.InitializeResources();
        try
        {
            world.ApproveSpawn(1, PlayerStartupData.Create());
            world.ApproveSpawn(2, PlayerStartupData.Create());
            var firstShip = world.Players[1].ControlledShip!;
            var secondShip = world.Players[2].ControlledShip!;
            string? Resolve(int index) => index == 1 ? firstShip.EntityId : index == 2 ? secondShip.EntityId : null;
            using var initial = new Godot.Collections.Array { firstPublisher.Encode(1, firstHost.CaptureForSync())!, secondPublisher.Encode(2, secondHost.CaptureForSync())! };
            Assert.That(receiver.Apply(initial, world, definitions, Resolve), Is.True);
            var firstFaction = firstShip.ShipRuntime.FactionId;
            var secondFaction = secondShip.ShipRuntime.FactionId;
            firstHost.SetFaction(7);
            firstHost.SetCondition(definitions.Conditions.GetById("jammed"), true);
            secondHost.SetFaction(8);
            secondHost.SetCondition(definitions.Conditions.GetById("silenced"), true);
            using var first = firstPublisher.Encode(1, firstHost.CaptureForSync())!.Duplicate(true);
            using var second = secondPublisher.Encode(2, secondHost.CaptureForSync())!.Duplicate(true);
            using var invalid = second.Duplicate(true);
            using (var effects = invalid[4].AsGodotArray())
            using (var conditions = effects[1].AsGodotArray()) conditions.Add("missing");
            using var rejected = new Godot.Collections.Array { first, invalid };
            Assert.That(receiver.Apply(rejected, world, definitions, Resolve), Is.False);
            Assert.That(firstShip.ShipRuntime.FactionId, Is.EqualTo(firstFaction));
            Assert.That(secondShip.ShipRuntime.FactionId, Is.EqualTo(secondFaction));
            Assert.That(firstShip.ShipRuntime.Conditions, Is.Empty);
            Assert.That(secondShip.ShipRuntime.Conditions, Is.Empty);
            using var valid = new Godot.Collections.Array { second, first };
            Assert.That(receiver.Apply(valid, world, definitions, Resolve), Is.True);
            Assert.That(firstShip.ShipRuntime.FactionId, Is.EqualTo(7));
            Assert.That(secondShip.ShipRuntime.FactionId, Is.EqualTo(8));
            Assert.That(firstShip.ShipRuntime.Conditions, Is.EquivalentTo(new[] { "jammed" }));
            Assert.That(secondShip.ShipRuntime.Conditions, Is.EquivalentTo(new[] { "silenced" }));

            firstHost.SetHealthCurrent(90); secondHost.SetHealthCurrent(80);
            using var resources = new Godot.Collections.Array { firstPublisher.Encode(1, firstHost.CaptureForSync())!, secondPublisher.Encode(2, secondHost.CaptureForSync())! };
            Assert.That(receiver.Apply(resources, world, definitions, Resolve), Is.True);
            firstHost.SetFaction(9); secondHost.SetFaction(10);
            using var configuration = new Godot.Collections.Array { firstPublisher.Encode(1, firstHost.CaptureForSync())!, secondPublisher.Encode(2, secondHost.CaptureForSync())! };
            Assert.That(receiver.Apply(configuration, world, definitions, Resolve), Is.True);
            Assert.That(firstShip.ShipRuntime.Conditions, Is.EquivalentTo(new[] { "jammed" }));
            Assert.That(secondShip.ShipRuntime.Conditions, Is.EquivalentTo(new[] { "silenced" }));
            Assert.That(firstShip.ShipRuntime.Health.Current, Is.EqualTo(90));
            Assert.That(secondShip.ShipRuntime.Health.Current, Is.EqualTo(80));
        }
        finally { world.Clear(); world.Free(); }
    }

    [Test]
    public void WarmedConfigurationAndEffectReceptionHasBoundedAllocation()
    {
        var definitions = GameplayTestData.Load();
        var world = new GameWorld();
        using var receiver = new GameplayDeltaReceiver();
        using var publisher = new GameplayDeltaState();
        using var host = new ShipRuntime(100);
        host.InitializeResources();
        try
        {
            world.ApproveSpawn(1, PlayerStartupData.Create());
            var ship = world.Players[1].ControlledShip!;
            string? Resolve(int index) => index == 1 ? ship.EntityId : null;
            Func<int, string?> resolve = Resolve;
            using var rows = new Godot.Collections.Array { publisher.Encode(1, host.CaptureForSync())! };
            Assert.That(receiver.Apply(rows, world, definitions, resolve), Is.True);
            var condition = definitions.Conditions.GetById("jammed");
            long allocated = 0;
            var valid = true;
            for (var i = 0; i < 1100; i++)
            {
                host.SetFaction(1 + i % 2);
                host.SetCondition(condition, i % 2 == 0);
                publisher.Encode(1, host.CaptureForSync());
                var before = GC.GetAllocatedBytesForCurrentThread();
                valid &= receiver.Apply(rows, world, definitions, resolve);
                var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
                if (i >= 100) allocated += bytes;
            }
            Assert.That(valid, Is.True);
            Assert.That(allocated, Is.LessThanOrEqualTo(3_600_000));
            Assert.That(ship.ShipRuntime.FactionId, Is.EqualTo(host.FactionId));
            Assert.That(ship.ShipRuntime.Conditions, Is.EqualTo(host.Conditions));
        }
        finally { world.Clear(); world.Free(); }
    }

    [Test]
    public void InvalidResourceBatchDoesNotPartiallyApplyAndSeedSupportsLateJoin()
    {
        var definitions = GameplayTestData.Load();
        var world = new GameWorld();
        using var publisher = new GameplayDeltaState();
        using var receiver = new GameplayDeltaReceiver();
        using var host = new ShipRuntime(100);
        host.InitializeResources();
        try
        {
            world.ApproveSpawn(1, PlayerStartupData.Create());
            var ship = world.Players[1].ControlledShip!;
            string? Resolve(int index) => index == 1 ? ship.EntityId : null;
            Assert.That(receiver.Apply(new() { publisher.Encode(1, host.CaptureForSync())! }, world, definitions, Resolve), Is.True);
            receiver.Seed(ship.EntityId, ship);
            host.SetHealthCurrent(90);
            var row = publisher.Encode(1, host.CaptureForSync())!;
            var revision = ship.ShipRuntime.Revision;
            using var duplicate = row.Duplicate(true);
            Assert.That(receiver.Apply(new() { row, duplicate }, world, definitions, Resolve), Is.False);
            Assert.That(ship.ShipRuntime.Revision, Is.EqualTo(revision));
            var values = duplicate[5].AsGodotArray(); values[9] = double.NaN;
            Assert.That(receiver.Apply(new() { duplicate }, world, definitions, Resolve), Is.False);
            Assert.That(ship.ShipRuntime.Revision, Is.EqualTo(revision));
            Assert.That(receiver.Apply(new() { row }, world, definitions, Resolve), Is.True);
            Assert.That(ship.ShipRuntime.Health.Current, Is.EqualTo(90));
            host.AdvanceResources(10);
            host.SetHealthCurrent(80);
            var next = publisher.Encode(1, host.CaptureForSync())!;
            using var missingConfiguration = next.Duplicate(true);
            missingConfiguration[1] = host.Revision;
            Assert.That(receiver.Apply(new() { missingConfiguration }, world, definitions, Resolve), Is.False);
            Assert.That(ship.ShipRuntime.Health.Current, Is.EqualTo(90));
            Assert.That(receiver.Apply(new() { next }, world, definitions, Resolve), Is.True);
            host.SetHealthCurrent(70);
            var later = publisher.Encode(1, host.CaptureForSync())!;
            using var backwards = later.Duplicate(true);
            backwards[5].AsGodotArray()[4] = 9L;
            Assert.That(receiver.Apply(new() { backwards }, world, definitions, Resolve), Is.False);
            Assert.That(ship.ShipRuntime.Health.Current, Is.EqualTo(80));
            Assert.That(receiver.Apply(new() { later }, world, definitions, Resolve), Is.True);
        }
        finally { world.Clear(); world.Free(); }
    }
}
