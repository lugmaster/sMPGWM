using Godot;
using sMPGWM.Scripts.MovementSystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Scripts.StatSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Tests.MovementSystem;
public class EquipmentMovementTests
{
    [Test, Category("Godot")]
    public void MassChangesRefreshCachedRotationAndBraking()
    {
        var world = new GameWorld();
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(world);
        try
        {
            world.ApproveSpawn(1, new("fighter"));
            var ship = world.Players[1].ControlledShip!;
            (float Mass, float Rotation, float Speed)[] cases =
            [
                (0, 0.53333333f, 291.75f),
                (219, 0.16164065f, 292.25653f),
                (233, 0.15474636f, 292.26661f),
                (0, 0.53333333f, 291.75f)
            ];
            foreach (var sample in cases)
            {
                ship.InstallMovementConfiguration(ship.MovementConfigurationRevision + 1,
                    new() { Speed = 350, RotationSpeed = 32, Mass = sample.Mass, HasEngine = true, OperatingPermission = true });
                ship.Restore(new Vector2(10000, 10000), 0, new Vector2(300, 0),
                    new(Vector2.Zero, 1, true, false, false, true));

                ship.Simulate(1d / 60);

                Assert.That(ship.GlobalRotation, Is.EqualTo(sample.Rotation).Within(0.000001f));
                Assert.That(ship.Velocity.X, Is.EqualTo(sample.Speed).Within(0.0001f));
                Assert.That(ship.Velocity.Y, Is.Zero);
            }
        }
        finally { world.Free(); }
    }

    [TestCase(219, 20), Category("Godot")]
    [TestCase(233, 21)]
    public void LoadedShipCompletesHalfTurnWithoutOvershooting(float mass, int steps)
    {
        var world = new GameWorld();
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(world);
        try
        {
            world.ApproveSpawn(1, new("fighter"));
            var ship = world.Players[1].ControlledShip!;
            ship.InstallMovementConfiguration(ship.MovementConfigurationRevision + 1,
                new() { RotationSpeed = 32, Mass = mass, HasEngine = true, OperatingPermission = true });
            ship.SetInput(new(Vector2.Zero, Mathf.Pi, true, false, false, false));
            for (var step = 1; step < steps; step++) ship.Simulate(1d / 60);
            Assert.That(Mathf.Abs(Mathf.AngleDifference(ship.GlobalRotation, Mathf.Pi)), Is.GreaterThan(0.001f));

            ship.Simulate(1d / 60);
            Assert.That(Mathf.Abs(Mathf.AngleDifference(ship.GlobalRotation, Mathf.Pi)), Is.LessThan(0.000001f));
            ship.Simulate(1d / 60);
            Assert.That(Mathf.Abs(Mathf.AngleDifference(ship.GlobalRotation, Mathf.Pi)), Is.LessThan(0.000001f));
        }
        finally { world.Free(); }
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
        var codec = new sMPGWM.Tests.MovementSystem.MovementCodecFixture();
        var velocity = new Vector2(300, -180);
        var result = MovementPhysics.MovementStep(velocity, Vector2.One, Vector2.Right, Vector2.Down,
            900, 50, .15f, 1f / 60, true, false);
        Assert.That(result, Is.EqualTo(velocity));
        var slow = new Vector2(1, 2);
        Assert.That(MovementPhysics.MovementStep(slow, Vector2.Zero, Vector2.Right, Vector2.Down,
            900, 0, .15f, 1f / 60, true, false), Is.EqualTo(slow));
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
                Position = new Vector2(12, 20), ConfigurationRevision = 2, AppliedFlags = 0,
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
