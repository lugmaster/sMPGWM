using Godot;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.MovementSystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.StatSystem;
using sMPGWM.Scripts.WorldSystem;
using sMPGWM.Tests.Support;

namespace sMPGWM.Tests.MovementSystem;
public class EquipmentMovementTests
{
    [TestCase(1)]
    [TestCase(2)]
    [TestCase(3)]
    [TestCase(4)]
    [TestCase(5)]
    [Category("Godot")]
    public void SameTierPlayerCanEscapeAlienFighterAtCruiseAndAfterburnerSpeeds(int tier)
    {
        using var context = new TestWorldContext();
        using var abilities = new AbilityRuntime(GameplayDefinitions.Current);
        var world = context.GameWorld;
        world.ApproveSpawn(1, PlayerStartupData.Create());
        var player = world.Players[1].ControlledShip!;
        var equipment = player.EquipmentController;
        foreach (var item in GameplayDefinitions.Current.Items.All)
            if (item.Tier == tier && item.CategoryId is "engine" or "reactor")
                ItemFixture.Place(equipment.ItemStore, equipment.ItemContainer, equipment.FindSlot(item.CategoryId), item.Id);

        var id = tier == 1 ? "alien_fighter" : $"alien_fighter_t{tier}";
        var fighter = world.AgentSpawner.Spawn(id, Vector2.Zero, 0, 2);
        var enemy = fighter.Definition.Enemy!;
        var engine = player.MovementConfiguration;
        Assert.That(engine.Speed, Is.GreaterThan(fighter.MovementConfiguration.Speed));
        Assert.That(engine.AfterBurnerSpeed, Is.GreaterThan(engine.Speed));
        var tick = 0;
        var cruise = EscapeTicks(false);
        Assert.That(EscapeTicks(true), Is.LessThan(cruise));

        int EscapeTicks(bool afterburner)
        {
            fighter.Restore(Vector2.Zero, 0, Vector2.Right * fighter.MovementConfiguration.Speed, default);
            player.Restore(Vector2.Right * enemy.EngagementRange, 0, Vector2.Right * engine.Speed,
                new(Vector2.Right, 0, false, afterburner, false, true));
            fighter.Agent!.Step(world, abilities, tick);
            tick += SimulationTiming.StepsPerSecond;
            fighter.Agent.Step(world, abilities, tick);
            Assert.That(fighter.ShipInputState.FireMask, Is.EqualTo(1));
            var start = tick;
            while (tick - start < 10 * SimulationTiming.StepsPerSecond)
            {
                var step = new SimulationStep(++tick);
                player.AdvanceResources(step);
                player.Simulate(step);
                fighter.Simulate(step);
                fighter.Agent.Step(world, abilities, tick);
                if (player.GlobalPosition.DistanceTo(fighter.GlobalPosition) > enemy.RetreatRange) break;
            }
            Assert.That(player.GlobalPosition.DistanceTo(fighter.GlobalPosition), Is.GreaterThan(enemy.RetreatRange));
            Assert.That(fighter.Agent.CaptureState().TargetInstance, Is.EqualTo(Guid.Empty));
            return tick - start;
        }
    }

    [Test, Category("Godot")]
    public void LighterBatteryRestoresLightHandlingWithBothToolsMounted()
    {
        using var context = new TestWorldContext(new DevelopmentLoadout());
        context.GameWorld.ApproveSpawn(1, new("fighter_m"));
        var ship = context.GameWorld.Players[1].ControlledShip!;
        var equipment = ship.EquipmentController;
        var store = equipment.ItemStore;
        var container = equipment.ItemContainer;
        var reactor = equipment.FindSlot("reactor");
        ItemFixture.MoveAway(store, container, reactor);
        ItemFixture.Place(store, container, reactor, "fusion_reactor");
        var rotationSpeed = ship.MovementConfiguration.RotationSpeed;
        CheckTurn(483, .275f);
        ItemFixture.Place(store, container, equipment.FindSlot("tool_1"), "mining_laser_mk1");
        ItemFixture.Place(store, container, equipment.FindSlot("tool_2"), "repairing_laser_mk1");
        CheckTurn(501, .25f);

        var battery = equipment.FindSlot("battery");
        ItemFixture.MoveAway(store, container, battery);
        ItemFixture.Place(store, container, battery, "lithium_graphene_battery");
        CheckTurn(499, .275f);

        void CheckTurn(float mass, float factor)
        {
            Assert.That(ship.MovementConfiguration.Mass, Is.EqualTo(mass));
            ship.Restore(new Vector2(10000, 10000), 0, Vector2.Zero, new(Vector2.Zero, 1, true, false, false, false));
            ship.Simulate(1d / 60);
            Assert.That(ship.GlobalRotation, Is.EqualTo(rotationSpeed * factor / 60).Within(.000001f));
        }
    }

    [Test, Category("Godot")]
    public void ClassChangesRefreshRotationAndBrakingInBothDirections()
    {
        using var context = new TestWorldContext(authoritative: false);
        context.GameWorld.ApproveSpawn(1, new("fighter"));
        var ship = context.GameWorld.Players[1].ControlledShip!;
        (float Mass, float Rotation, float Braking)[] cases =
        [
            (0, .30f, 1),
            (459.99f, .30f, 1),
            (460, .275f, .975f),
            (499.99f, .275f, .975f),
            (500, .25f, .95f),
            (539.99f, .25f, .95f),
            (540, .21f, .90f),
            (579.99f, .21f, .90f),
            (580, .17f, .85f),
            (900, .17f, .85f),
            (458, .30f, 1)
        ];
        foreach (var sample in cases)
        {
            ship.InstallMovementConfiguration(ship.MovementConfigurationRevision + 1,
                new() { Speed = 350, RotationSpeed = 32, Mass = sample.Mass, HasEngine = true, OperatingPermission = true });
            ship.Restore(new Vector2(10000, 10000), 0, new Vector2(300, 0),
                new(Vector2.Zero, 1, true, false, false, true));
            Assert.That(ship.ComputeBrakingDistance(), Is.EqualTo(269.14028f / sample.Braking).Within(.001f));

            ship.Simulate(1d / 60);

            Assert.That(ship.GlobalRotation, Is.EqualTo(32 * sample.Rotation / 60).Within(0.000001f));
            Assert.That(ship.Velocity.X, Is.EqualTo(300 - 7.75f * sample.Braking).Within(0.0001f));
            Assert.That(ship.Velocity.Y, Is.Zero);
        }
    }

    [Test, Category("Godot")]
    public void HeavyShipCompletesHalfTurnWithoutOvershooting()
    {
        using var context = new TestWorldContext();
        context.GameWorld.ApproveSpawn(1, new("fighter"));
        var ship = context.GameWorld.Players[1].ControlledShip!;
        ship.InstallMovementConfiguration(ship.MovementConfigurationRevision + 1,
            new() { RotationSpeed = 32, Mass = 580, HasEngine = true, OperatingPermission = true });
        ship.SetInput(new(Vector2.Zero, Mathf.Pi, true, false, false, false));
        for (var step = 1; step < 35; step++) ship.Simulate(1d / 60);
        Assert.That(Mathf.Abs(Mathf.AngleDifference(ship.GlobalRotation, Mathf.Pi)), Is.GreaterThan(.001f));
        ship.Simulate(1d / 60);
        Assert.That(Mathf.Abs(Mathf.AngleDifference(ship.GlobalRotation, Mathf.Pi)), Is.LessThan(.000001f));
        ship.Simulate(1d / 60);
        Assert.That(Mathf.Abs(Mathf.AngleDifference(ship.GlobalRotation, Mathf.Pi)), Is.LessThan(.000001f));
    }

    [Test, Category("Godot")]
    public void ChangingMassScalesBothAccelerationsAndPreservesBothTopSpeeds()
    {
        using var context = new TestWorldContext(authoritative: false);
        context.GameWorld.ApproveSpawn(1, new("fighter"));
        var ship = context.GameWorld.Players[1].ControlledShip!;
        foreach (var (mass, factor) in new[] { (458, 1f), (460, .96f), (500, .92f), (540, .84f), (580, .76f) })
        {
            ship.InstallMovementConfiguration(ship.MovementConfigurationRevision + 1,
                new(360, 600, 32, 2, 4, mass, true, true));
            CheckThrust(false, 12 * factor, 360);
            CheckThrust(true, 40 * factor, 600);
        }

        void CheckThrust(bool afterburner, float firstStep, float topSpeed)
        {
            var start = new Vector2(10000, 10000);
            ship.Restore(start, 0, Vector2.Zero, new(Vector2.Right, 0, false, afterburner, false, false));
            ship.Simulate(1d / 60);
            Assert.That(ship.Velocity.X, Is.EqualTo(firstStep).Within(.0001f));
            ship.Restore(start, 0, new Vector2(topSpeed, 0), ship.ShipInputState);
            ship.Simulate(1d / 60);
            Assert.That(ship.Velocity.X, Is.EqualTo(topSpeed));
        }
    }

    [Test, Category("Godot")]
    public void MassModifierChangesHandlingAndReplicatesUnadjustedEngineStats()
    {
        using var host = new TestWorldContext(new StartLoadout());
        using var client = new TestWorldContext(authoritative: false);
        client.GameWorld.Spawn(host.GameWorld.ApproveSpawn(1, new("fighter")));
        var ship = host.GameWorld.Players[1].ControlledShip!;
        var replica = client.GameWorld.Players[1].ControlledShip!;
        var initial = ship.MovementConfiguration;
        var source = new StatContributionSource(StatContributionKind.Player, 1);
        Assert.That(initial.Mass, Is.GreaterThanOrEqualTo(500f).And.LessThan(540f));
        const float heavyMass = 540.5f;
        Assert.That(ship.ShipRuntime.SetStatModifiers(source,
            [new StatModifier(ShipStat.Mass, StatModifierOperation.Flat, heavyMass - initial.Mass)]), Is.True);
        Assert.That(ship.MovementConfiguration, Is.EqualTo(initial with { Mass = heavyMass }));

        var start = new Vector2(10000, 10000);
        ship.Restore(start, 0, Vector2.Zero, new(Vector2.Right, 1, true, false, false, false));
        var codec = new MovementCodecFixture();
        var sample = MovementStateAdapter.Capture(1, host.GameWorld.Players[1], 0);
        var packet = codec.Snapshot(Guid.NewGuid(), 0, [sample]);
        Assert.That(codec.ReadSnapshot(packet, out _, out _, out var decoded), Is.True);
        MovementStateAdapter.Restore(replica, decoded[0] with { Position = -start });
        Assert.That(replica.MovementConfiguration, Is.EqualTo(ship.MovementConfiguration));
        ship.Simulate(1d / 60);
        replica.Simulate(1d / 60);
        Assert.That(ship.GlobalRotation, Is.EqualTo(32 * .21f / 60).Within(.000001f));
        Assert.That(replica.GlobalRotation, Is.EqualTo(ship.GlobalRotation));
        Assert.That(replica.Velocity, Is.EqualTo(ship.Velocity));

        Assert.That(ship.ShipRuntime.RemoveStatModifiers(source), Is.True);
        Assert.That(ship.MovementConfiguration, Is.EqualTo(initial));
        ship.Restore(start, 0, Vector2.Zero, sample.Input);
        ship.Simulate(1d / 60);
        Assert.That(ship.GlobalRotation, Is.EqualTo(32 * .25f / 60).Within(.000001f));
    }

    [Test, Category("Godot")]
    public void PersonalSpeedModifierRefreshesMovementWithoutEquipmentChange()
    {
        var world = new GameWorld { AuthoritativeItems = true, Loadout = new StartLoadout() };
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(world);
        try
        {
            world.ApproveSpawn(1, new("fighter"));
            var ship = world.Players[1].ControlledShip!;
            var speed = ship.MovementConfiguration.Speed;
            var equipment = ship.EquipmentController.EquipmentSnapshot;
            var revision = ship.MovementConfigurationRevision;
            var source = new StatContributionSource(StatContributionKind.Player, 1);
            Assert.That(ship.ShipRuntime.SetStatModifiers(source,
                [new StatModifier(ShipStat.Speed, StatModifierOperation.Increased, .25)]), Is.True);
            Assert.That(ship.MovementConfiguration.Speed, Is.EqualTo(ship.ShipRuntime.ResolvedShipStats.Speed));
            Assert.That(ship.MovementConfiguration.Speed, Is.EqualTo(speed * 1.25f));
            Assert.That(ship.MovementConfigurationRevision, Is.GreaterThan(revision));
            Assert.That(ship.MovementConfigurationRevision, Is.EqualTo(ship.ShipRuntime.ConfigurationRevision));
            Assert.That(ship.EquipmentController.EquipmentSnapshot, Is.SameAs(equipment));
            Assert.That(ship.ShipRuntime.RemoveStatModifiers(source), Is.True);
            Assert.That(ship.MovementConfiguration.Speed, Is.EqualTo(speed));
            Assert.That(ship.MovementConfigurationRevision, Is.EqualTo(ship.ShipRuntime.ConfigurationRevision));
        }
        finally { world.Free(); }
    }

    [Test]
    public void UnpoweredMovementPreservesVelocityDespiteEveryControl()
    {
        var velocity = new Vector2(300, -180);
        var result = MovementPhysics.MovementStep(velocity, Vector2.One, Vector2.Right, Vector2.Down,
            900, 50, .85f, 1f / 60, true, false);
        Assert.That(result, Is.EqualTo(velocity));
        var slow = new Vector2(1, 2);
        Assert.That(MovementPhysics.MovementStep(slow, Vector2.Zero, Vector2.Right, Vector2.Down,
            900, 0, .85f, 1f / 60, true, false), Is.EqualTo(slow));
    }
    [Test]
    public void TenConfiguredShipsFitAndRoundTrip()
    {
        var codec = new sMPGWM.Tests.MovementSystem.MovementCodecFixture();
        var samples = new MovementSample[10];
        for (var i = 0; i < samples.Length; i++)
            samples[i] = new(i + 1, Guid.NewGuid().ToString("N"), 1, 0, new Vector2(i, i), .5f,
                Vector2.One, default, 20, 0, 7, new() { Speed = 350, AfterBurnerSpeed = 600, RotationSpeed = 3, Acceleration = 2, AfterBurnerAcceleration = 4, Mass = 9, HasEngine = true, OperatingPermission = i % 2 == 0 });
        var bytes = codec.Snapshot(Guid.NewGuid(), 20, samples);
        Assert.That(bytes.Length, Is.EqualTo(1105));
        Assert.That(bytes.Length, Is.LessThanOrEqualTo(MovementWire.MaxBaselineBytes));
        Assert.That(codec.ReadSnapshot(bytes, out _, out _, out var decoded), Is.True);
        Assert.That(decoded, Is.EqualTo(samples));
    }
    [Test]
    public void MalformedMovementConfigurationIsRejected()
    {
        var codec = new sMPGWM.Tests.MovementSystem.MovementCodecFixture();
        var sample = new MovementSample(1, Guid.NewGuid().ToString("N"), 1, 0, Vector2.Zero, 0,
            Vector2.Zero, default, 20, 0, 7, new() { Speed = 350, AfterBurnerSpeed = 600, RotationSpeed = 3, Acceleration = 2, AfterBurnerAcceleration = 4, Mass = 9, HasEngine = true, OperatingPermission = true });
        var bytes = codec.Snapshot(Guid.NewGuid(), 20, new[] { sample });
        bytes[^1] = 4;
        Assert.That(codec.ReadSnapshot(bytes, out _, out _, out _), Is.False);
        var invalid = sample with { Configuration = sample.Configuration with { Speed = float.NaN } };
        Assert.That(codec.ReadSnapshot(codec.Snapshot(Guid.NewGuid(), 20, new[] { invalid }),
            out _, out _, out _), Is.False);
        invalid = sample with { ConfigurationRevision = -1 };
        Assert.That(codec.ReadSnapshot(codec.Snapshot(Guid.NewGuid(), 20, new[] { invalid }),
            out _, out _, out _), Is.False);
    }
    [Test, Category("Godot")]
    public void ConfigurationChangesDiscardIncompatiblePredictionHistory()
    {
        var codec = new sMPGWM.Tests.MovementSystem.MovementCodecFixture();
        var world = new GameWorld();
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(world);
        try
        {
            world.ApproveSpawn(1, new("fighter"));
            var owner = world.Players[1];
            var ship = owner.ControlledShip!;
            ship.InstallMovementConfiguration(1, new() { Speed = 350, AfterBurnerSpeed = 600, RotationSpeed = 3, Acceleration = 2, AfterBurnerAcceleration = 4, Mass = 9, HasEngine = true, OperatingPermission = true });
            var prediction = new LocalMovementPrediction();
            prediction.ApplyBaseline(0, MovementStateAdapter.Capture(1, owner, 0), ship);
            ship.SetInput(new(Vector2.Right, 0, false, false, false, false));
            for (var tick = 1; tick <= 6; tick++) prediction.Step(1, owner);
            var authoritative = MovementStateAdapter.Capture(1, owner, 4) with
            {
                Position = new Vector2(12, 20), ConfigurationRevision = 2, FlightState = FlightState.Floating,
                Configuration = ship.MovementConfiguration with { OperatingPermission = false }
            };
            var session = Guid.NewGuid();
            var cache = new MovementConfigurationCache();
            cache.Remember(new(ship.EntityId, ship.MovementConfigurationRevision, ship.MovementConfiguration));
            var samples = new[] { authoritative };
            var packet = new byte[MovementWire.SnapshotHeaderBytes + MovementWire.SampleBytes];
            MovementWire.SnapshotInto(session, 4, samples, codec.Index, packet);
            var received = new List<MovementSample>();
            Assert.That(MovementWire.ReadSnapshot(packet, codec.Resolve, cache, received, out _, out _), Is.False);
            Assert.That(prediction.Tick, Is.EqualTo(6));
            var configurationPacket = new byte[MovementConfigurationWire.HeaderBytes + MovementConfigurationWire.StateBytes];
            MovementConfigurationWire.EncodeInto(session, samples, codec.Index, configurationPacket);
            var configurations = new MovementConfigurationState[1];
            Assert.That(MovementConfigurationWire.TryDecode(configurationPacket, codec.Resolve, configurations, out _, out _), Is.True);
            Assert.That(cache.Remember(configurations[0]), Is.True);
            Assert.That(ship.MovementConfigurationRevision, Is.EqualTo(1));
            Assert.That(prediction.Tick, Is.EqualTo(6));
            Assert.That(MovementWire.ReadSnapshot(packet, codec.Resolve, cache, received, out _, out _), Is.True);
            Assert.That(prediction.Reconcile(1, owner, 4, received[0]), Is.True);
            Assert.That(prediction.Tick, Is.EqualTo(4));
            Assert.That(prediction.CopyRecentCommands(new MovementCommand[MovementWire.MaxCommands]), Is.Zero);
            Assert.That(ship.GlobalPosition, Is.EqualTo(authoritative.Position));
            Assert.That(ship.MovementEnabled, Is.False);
            var energy = ship.ShipRuntime.Energy.Current;
            prediction.Step(1, owner);
            Assert.That(ship.ShipRuntime.Energy.Current, Is.EqualTo(energy));
            Assert.That(prediction.Reconcile(1, owner, 3, authoritative with { ConfigurationRevision = 1 }), Is.True);
            Assert.That(ship.MovementConfigurationRevision, Is.EqualTo(2));
        }
        finally { world.Free(); }
    }
}
