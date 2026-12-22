using Godot;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.AudioSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Scripts.MovementSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.SpaceStationSystem;
using sMPGWM.Scripts.VfxSystem;
using sMPGWM.Scripts.WorldSystem;
using sMPGWM.Tests.Support;

namespace sMPGWM.Tests.ShipSystem;

[Category("Godot")]
public sealed class ShipPresentationTests
{
    private static Node TestRoot => ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests");

    [Test]
    public void EngineAndRearThrustersFollowThePresentedFlightState()
    {
        using var context = new TestWorldContext(new DevelopmentLoadout());
        var world = context.GameWorld;
        world.ApproveSpawn(1, PlayerStartupData.Create());
        var ship = world.Players[1].ControlledShip!;
        var presentation = ship.ShipPresentation;
        var visuals = presentation.Visuals;
        var sample = MovementStateAdapter.Capture(1, world.Players[1], 0);
        void Present(FlightState state)
        {
            presentation.PresentRemote(sample with { FlightState = state, Input = new ShipInputState { Direction = Vector2.Right } });
            presentation.UpdateEngine(.25);
        }

        Present(FlightState.Idle);
        var idle = visuals.GetNode<AudioStreamPlayer2D>("EngineIdle");
        var high = visuals.GetNode<AudioStreamPlayer2D>("EngineAccelerating");
        var med = visuals.GetNode<AudioStreamPlayer2D>("EngineCruising");
        var max = visuals.GetNode<AudioStreamPlayer2D>("EngineAfterburner");
        var north = visuals.GetNode<ColorRect>("Thruster0/Flame");
        var south = visuals.GetNode<ColorRect>("Thruster1/Flame");
        var sparks = visuals.GetNode<GpuParticles2D>("Thruster0/Sparks");
        Assert.That(north.GetParent<Node2D>().Position, Is.EqualTo(new Vector2(-55.5f, -14.5f)));
        Assert.That(south.GetParent<Node2D>().Position, Is.EqualTo(new Vector2(-55.5f, 14.5f)));
        Assert.That(idle.Playing, Is.True);
        Assert.That(north.Visible || south.Visible || sparks.Emitting, Is.False);
        Present(FlightState.Accelerating);
        Assert.That(high.Playing && north.Visible && south.Visible && sparks.Emitting, Is.True);
        var warm = north.GetInstanceShaderParameter("throttle").AsVector3();
        Assert.That(warm.X, Is.InRange(.8f, .95f));
        Assert.That(warm.Y, Is.Zero);
        Assert.That(warm.Z, Is.Zero);
        Present(FlightState.FlyingMaxSpeed);
        Assert.That(med.Playing && !high.Playing, Is.True);
        var cruise = south.GetInstanceShaderParameter("throttle").AsVector3();
        Assert.That(cruise.X, Is.InRange(warm.X * .8f, warm.X * .95f));
        Assert.That(cruise.Y, Is.Zero);
        Assert.That(cruise.Z, Is.EqualTo(1));
        Present(FlightState.Afterburning);
        Assert.That(max.Playing && !med.Playing, Is.True);
        var boost = south.GetInstanceShaderParameter("throttle").AsVector3();
        Assert.That(boost, Is.EqualTo(new Vector3(1, 1, 0)));
        Present(FlightState.Floating);
        Assert.That(idle.Playing && !max.Playing, Is.True);
        Assert.That(north.Visible || south.Visible || sparks.Emitting, Is.False);
        Present(FlightState.Afterburning);
        ship.InstallDockingState(new StationDockingState { Phase = StationDockingPhase.Landing }, null);
        presentation.UpdateEngine(1d / 60);
        Assert.That(idle.Playing || max.Playing || north.Visible || sparks.Emitting || sparks.Visible, Is.False);
    }

    [Test]
    public void ReverseAndStrafeUseTheirOwnNozzlesAndShareOneCruiseLoop()
    {
        using var context = new TestWorldContext(new DevelopmentLoadout());
        var world = context.GameWorld;
        world.ApproveSpawn(1, PlayerStartupData.Create());
        var ship = world.Players[1].ControlledShip!;
        var presentation = ship.ShipPresentation;
        var visuals = presentation.Visuals;
        void Step(Vector2 direction, bool brake = false)
        {
            ship.SetInput(new ShipInputState { Direction = direction.Normalized(), Brake = brake });
            ship.Simulate(1d / 60);
            presentation.UpdateEngine(.3);
        }

        Step(Vector2.Up);
        var north = visuals.GetNode<ColorRect>("NorthThruster0/Flame");
        var south = visuals.GetNode<ColorRect>("SouthThruster0/Flame");
        var rear = visuals.GetNode<ColorRect>("Thruster0/Flame");
        var upper = visuals.GetNode<ColorRect>("ReverseThruster0/Flame");
        var lower = visuals.GetNode<ColorRect>("ReverseThruster1/Flame");
        Assert.That(upper.GetParent<Node2D>().Position, Is.EqualTo(new Vector2(8.5f, -24.5f)));
        Assert.That(lower.GetParent<Node2D>().Position, Is.EqualTo(new Vector2(8.5f, 24.5f)));
        var high = visuals.GetNode<AudioStreamPlayer2D>("EngineAccelerating");
        var med = visuals.GetNode<AudioStreamPlayer2D>("EngineCruising");
        Assert.That(south.Visible && visuals.GetNode<ColorRect>("SouthYawThruster0/Flame").Visible, Is.True);
        Assert.That(north.Visible || rear.Visible || upper.Visible || lower.Visible || high.Playing, Is.False);
        Assert.That(med.Playing, Is.True);
        Assert.That(med.Stream.ResourcePath, Does.EndWith("/engine_c/engine_c_med.wav"));
        var playback = med.GetStreamPlayback();

        Step(new Vector2(1, 1));
        Assert.That(north.Visible && visuals.GetNode<ColorRect>("NorthYawThruster0/Flame").Visible, Is.True);
        Assert.That(south.Visible || upper.Visible || lower.Visible, Is.False);
        Assert.That(rear.Visible && high.Playing, Is.True);
        Assert.That(med.GetStreamPlayback(), Is.SameAs(playback));
        Step(new Vector2(-1, -1));
        Assert.That(upper.Visible && lower.Visible && south.Visible, Is.True);
        Assert.That(rear.Visible || north.Visible || high.Playing, Is.False);
        Assert.That(med.GetStreamPlayback(), Is.SameAs(playback));
        Step(Vector2.Left);
        Assert.That(upper.Visible && lower.Visible, Is.True);
        Assert.That(rear.Visible || north.Visible || south.Visible || high.Playing, Is.False);
        Assert.That(med.GetStreamPlayback(), Is.SameAs(playback));

        Step(Vector2.Right);
        Assert.That(north.Visible || south.Visible || upper.Visible || lower.Visible || med.Playing, Is.False);
        Assert.That(rear.Visible && high.Playing, Is.True);
        Step(new Vector2(-1, 1), brake: true);
        Assert.That(north.Visible || south.Visible || rear.Visible || upper.Visible || lower.Visible || med.Playing, Is.False);
    }

    [Test]
    public void TurningLightsOneYawJetUnlessReversingOrStrafing()
    {
        using var context = new TestWorldContext(new DevelopmentLoadout());
        var world = context.GameWorld;
        world.ApproveSpawn(1, PlayerStartupData.Create());
        var ship = world.Players[1].ControlledShip!;
        var presentation = ship.ShipPresentation;
        ship.Teleport(new(10000, 10000), 0, Vector2.Zero);
        void Step(float aim, Vector2 direction = default, bool afterburner = false)
        {
            ship.SetInput(new ShipInputState { HasAim = true, AimAngle = aim, Direction = direction, Afterburner = afterburner });
            ship.Simulate(1d / 60);
            presentation.UpdateEngine(.3);
        }

        Step(-1);
        var visuals = presentation.Visuals;
        var north = visuals.GetNode<ColorRect>("NorthYawThruster0/Flame");
        var south = visuals.GetNode<ColorRect>("SouthYawThruster0/Flame");
        var northSide = visuals.GetNode<ColorRect>("NorthThruster0/Flame");
        var southSide = visuals.GetNode<ColorRect>("SouthThruster0/Flame");
        Assert.That(presentation.FlightState, Is.EqualTo(FlightState.Idle));
        Assert.That(presentation.Maneuver, Is.EqualTo(ShipManeuver.TurnLeft));
        Assert.That(north.Visible && !south.Visible && !northSide.Visible && !southSide.Visible, Is.True);
        Assert.That(visuals.GetNode<AudioStreamPlayer2D>("EngineIdle").Playing, Is.True);

        Step(ship.GlobalRotation);
        Assert.That(presentation.Maneuver, Is.EqualTo(ShipManeuver.None));
        Assert.That(north.Visible || south.Visible, Is.False);
        ship.Velocity = Vector2.Right * 200;
        Step(1);
        Assert.That(presentation.FlightState, Is.EqualTo(FlightState.Floating));
        Assert.That(presentation.Maneuver, Is.EqualTo(ShipManeuver.TurnRight));
        Assert.That(south.Visible && !north.Visible && !northSide.Visible && !southSide.Visible, Is.True);

        Step(1, Vector2.Down);
        Assert.That(presentation.Maneuver, Is.EqualTo(ShipManeuver.StrafeRight));
        Assert.That(north.Visible && northSide.Visible && !south.Visible && !southSide.Visible, Is.True);
        Step(1, Vector2.Right);
        var rear = visuals.GetNode<ColorRect>("Thruster0/Flame");
        Assert.That(presentation.Maneuver, Is.EqualTo(ShipManeuver.Forward | ShipManeuver.TurnRight));
        Assert.That(rear.Visible && south.Visible && !north.Visible && !northSide.Visible && !southSide.Visible, Is.True);
        Step(-1, Vector2.Right, afterburner: true);
        Assert.That(presentation.FlightState, Is.EqualTo(FlightState.Afterburning));
        Assert.That(presentation.Maneuver, Is.EqualTo(ShipManeuver.Forward | ShipManeuver.TurnLeft));
        Assert.That(rear.Visible && north.Visible && !south.Visible && !northSide.Visible && !southSide.Visible, Is.True);
        Step(ship.GlobalRotation, Vector2.Right);
        Assert.That(rear.Visible, Is.True);
        Assert.That(north.Visible || south.Visible || northSide.Visible || southSide.Visible, Is.False);
        Step(-1, Vector2.Left);
        Assert.That(visuals.GetNode<ColorRect>("ReverseThruster0/Flame").Visible, Is.True);
        Assert.That(north.Visible || south.Visible || northSide.Visible || southSide.Visible, Is.False);
    }

    [Test]
    public void RemoteYawFollowsDisplayedRotationAcrossAngleWrapAndIgnoresSnaps()
    {
        using var context = new TestWorldContext(new DevelopmentLoadout());
        var world = context.GameWorld;
        world.ApproveSpawn(2, PlayerStartupData.Create());
        var player = world.Players[2];
        var ship = player.ControlledShip!;
        var presentation = ship.ShipPresentation;
        var remote = new RemoteMovementPresentation();
        var sample = MovementStateAdapter.Capture(2, player, 0) with { Rotation = Mathf.DegToRad(179) };
        void Render(long tick, ShipManeuver expected)
        {
            remote.RenderEntities(.1, tick, world.Entities);
            presentation.UpdateEngine(.25);
            Assert.That(presentation.Maneuver, Is.EqualTo(expected));
            Assert.That(presentation.Visuals.GetNode<ColorRect>("SouthYawThruster0/Flame").Visible,
                Is.EqualTo(expected == ShipManeuver.TurnRight));
            Assert.That(presentation.Visuals.GetNode<ColorRect>("NorthYawThruster0/Flame").Visible,
                Is.EqualTo(expected == ShipManeuver.TurnLeft));
        }

        remote.Apply(2, ship, 0, sample, true);
        Render(0, ShipManeuver.None);
        remote.Apply(2, ship, 2, sample with { Rotation = Mathf.DegToRad(-179) }, false);
        Render(1, ShipManeuver.TurnRight);
        Render(2, ShipManeuver.TurnRight);
        Render(3, ShipManeuver.None);
        remote.Apply(2, ship, 4, sample, false);
        Render(4, ShipManeuver.TurnLeft);
        remote.Apply(2, ship, 5, sample with { Rotation = 0, Revision = sample.Revision + 1 }, false);
        Render(5, ShipManeuver.None);
    }

    [Test]
    public void RemoteStrafeUsesThePresentedInputAndStopsWhenDocking()
    {
        using var context = new TestWorldContext(new DevelopmentLoadout());
        var world = context.GameWorld;
        world.ApproveSpawn(2, PlayerStartupData.Create());
        var ship = world.Players[2].ControlledShip!;
        var presentation = ship.ShipPresentation;
        ship.SetInput(new ShipInputState { Direction = Vector2.Up });
        ship.Simulate(1d / 60);
        var sample = MovementStateAdapter.Capture(2, world.Players[2], 0);
        presentation.PresentRemote(sample with { Input = sample.Input with { Direction = new Vector2(-1, 1).Normalized() } });
        presentation.UpdateEngine(.3);
        var north = presentation.Visuals.GetNode<ColorRect>("NorthThruster0/Flame");
        var south = presentation.Visuals.GetNode<ColorRect>("SouthThruster0/Flame");
        var reverse = presentation.Visuals.GetNode<ColorRect>("ReverseThruster0/Flame");
        Assert.That(north.Visible && reverse.Visible && !south.Visible, Is.True);
        presentation.Snap();
        presentation.UpdateEngine(.3);
        Assert.That(south.Visible && !north.Visible && !reverse.Visible, Is.True);
        ship.InstallDockingState(new StationDockingState { Phase = StationDockingPhase.Landing }, null);
        presentation.UpdateEngine(1d / 60);
        Assert.That(south.Visible || presentation.Visuals.GetNode<GpuParticles2D>("SouthThruster0/Sparks").Emitting ||
            presentation.Visuals.GetNode<AudioStreamPlayer2D>("EngineCruising").Playing, Is.False);
    }

    [Test]
    public void AlienThrustersAndSingleLoopFollowPresentedMovementRegardlessOfInput()
    {
        using var context = new TestWorldContext();
        var ship = context.GameWorld.AgentSpawner.Spawn("alien_fighter", Vector2.Zero, 0, 2);
        var presentation = ship.ShipPresentation;
        var visuals = presentation.Visuals;
        ship.Velocity = Vector2.Left * 100;
        ship.Simulate(1d / 60);
        Assert.That(ship.FlightState, Is.EqualTo(FlightState.Floating));
        presentation.UpdateEngine(.3);
        var med = visuals.GetNode<AudioStreamPlayer2D>("EngineCruising");
        var upper = visuals.GetNode<ColorRect>("Thruster0/Flame");
        var lower = visuals.GetNode<ColorRect>("Thruster1/Flame");
        Assert.That(visuals.HasNode("NorthThruster0") || visuals.HasNode("SouthThruster0") || visuals.HasNode("ReverseThruster0"), Is.False);
        Assert.That(upper.GetParent<Node2D>().Position, Is.EqualTo(new Vector2(-23.5f, -4.5f)));
        Assert.That(lower.GetParent<Node2D>().Position, Is.EqualTo(new Vector2(-23.5f, 4.5f)));
        Assert.That(upper.Visible && lower.Visible && med.Playing, Is.True);
        Assert.That(med.VolumeDb, Is.EqualTo(-22 + AudioSettings.EngineGainDb - 6).Within(.001f));
        Assert.That(visuals.HasNode("EngineIdle") || visuals.HasNode("EngineAccelerating") ||
            visuals.HasNode("EngineAfterburner"), Is.False);
        Assert.That(med.Stream.ResourcePath, Does.EndWith("/engine_d/engine_d_med.wav"));
        Assert.That(((AudioStreamWav)med.Stream).LoopMode, Is.EqualTo(AudioStreamWav.LoopModeEnum.Forward));
        var playback = med.GetStreamPlayback();
        var flame = upper.GetInstanceShaderParameter("throttle").AsVector3();
        var moving = ship.CaptureMovementSyncState(0, 0, 0) with
        {
            Velocity = Vector2.Right * ship.MovementConfiguration.Speed,
            FlightState = FlightState.FlyingMaxSpeed
        };
        ship.Velocity = Vector2.Zero;
        presentation.PresentRemote(moving);
        presentation.UpdateEngine(.3);
        Assert.That(med.GetStreamPlayback(), Is.SameAs(playback));
        Assert.That(upper.GetInstanceShaderParameter("throttle").AsVector3(), Is.EqualTo(flame));
        presentation.PresentRemote(moving with { FlightState = FlightState.Idle });
        presentation.UpdateEngine(1d / 60);
        Assert.That(upper.Visible || lower.Visible || med.Playing, Is.False);
    }

    [Test]
    public void RemoteCruiseFollowsTheHostStateUntilControlIsLost()
    {
        using var context = new TestWorldContext(new DevelopmentLoadout());
        context.GameWorld.ApproveSpawn(2, PlayerStartupData.Create());
        var player = context.GameWorld.Players[2];
        var ship = player.ControlledShip!;
        var presentation = ship.ShipPresentation;
        ship.Velocity = Vector2.Zero;
        var sample = MovementStateAdapter.Capture(2, player, 0) with
        {
            FlightState = FlightState.FlyingMaxSpeed, Velocity = Vector2.Up * ship.MovementConfiguration.Speed * .8f,
            Input = new ShipInputState { Direction = Vector2.Right }
        };
        presentation.PresentRemote(sample);
        presentation.UpdateEngine(.3);
        var med = presentation.Visuals.GetNode<AudioStreamPlayer2D>("EngineCruising");
        Assert.That(med.Playing, Is.True);
        player.AssignShip(null);
        presentation.UpdateEngine(.01);
        Assert.That(med.Playing, Is.False);
        Assert.That(presentation.Visuals.GetNode<ColorRect>("Thruster0/Flame").Visible, Is.False);
    }

    [Test]
    public void ShieldMaskGrowsBeyondTheTextureAndRemovesOverlappingEdges()
    {
        using var hull = Image.CreateEmpty(14, 8, false, Image.Format.Rgba8);
        hull.FillRect(new Rect2I(0, 0, 5, 8), Colors.White);
        hull.FillRect(new Rect2I(9, 0, 5, 8), Colors.White);
        using var shield = ShieldMask.Create(hull, 3);
        using var mask = shield.GetImage();
        var margin = (mask.GetWidth() - hull.GetWidth()) / 2;
        var y = margin + 4;
        Assert.That(mask.GetPixel(margin - 4, y).R, Is.LessThan(.5f));
        Assert.That(mask.GetPixel(margin - 3, y).R, Is.GreaterThan(.5f));
        Assert.That(mask.GetPixel(margin + 7, y).R, Is.GreaterThan(.6f));
        Assert.That(mask.GetPixel(margin - 3, margin - 3).R, Is.LessThan(.5f));
    }

    [Test]
    public void ShieldSweepsOnceOnStartupAndRecoveryAndTheBreakingHitStillRipples()
    {
        var world = new GameWorld { AuthoritativeItems = true, Loadout = new DevelopmentLoadout() };
        TestRoot.AddChild(world);
        try
        {
            var ship = world.Entities[world.ApproveSpawn(1, PlayerStartupData.Create()).EntityId];
            var other = world.Entities[world.ApproveSpawn(2, PlayerStartupData.Create()).EntityId];
            var shield = ship.ShipPresentation.Shield;
            var runtime = ship.ShipRuntime;
            var flash = ship.GetNode<AnimationPlayer>("ShipVisuals/HitFlash");
            Assert.That(shield.Texture, Is.SameAs(other.ShipPresentation.Shield.Texture));
            Assert.That(shield.Visible && shield.IsProcessing(), Is.True);
            shield._Process(1.3);
            Assert.That(shield.Visible || shield.IsProcessing(), Is.False);
            runtime.ResolveDamage(1);
            Assert.That(flash.IsPlaying(), Is.False);
            runtime.AdvanceResources(1);
            Assert.That(shield.Visible, Is.False);
            runtime.ResolveDamage(runtime.Shield.Current);
            Assert.That(runtime.ShieldProtectionAvailable, Is.False);
            Assert.That(flash.IsPlaying(), Is.False);
            ship.ShipPresentation.RippleShield(new(5, -12));
            shield._Process(.1);
            ship.ShipPresentation.RippleShield(new(-3, 10));
            Assert.That(shield.Visible, Is.True);
            Assert.That(shield.GetInstanceShaderParameter("hit_a").AsVector2(), Is.EqualTo(new Vector2(5, -12)));
            Assert.That(shield.GetInstanceShaderParameter("hit_b").AsVector2(), Is.EqualTo(new Vector2(-3, 10)));
            Assert.That(shield.GetInstanceShaderParameter("ripples").AsVector4().X, Is.InRange(.17f, .19f));
            shield._Process(.6);
            Assert.That(shield.Visible || shield.IsProcessing(), Is.False);
            runtime.ResolveDamage(1);
            Assert.That(flash.IsPlaying(), Is.True);
            runtime.AdvanceResources(runtime.ShieldDowntimeDeadline);
            Assert.That(runtime.ShieldProtectionAvailable && shield.Visible, Is.True);
            Assert.That(flash.IsPlaying(), Is.False);
            Assert.That(ship.ShipPresentation.Sprite.GetInstanceShaderParameter("hit_flash").AsSingle(), Is.Zero);
            shield._Process(.3);
            runtime.AdvanceResources(runtime.AuthoritativeTick + 1);
            Assert.That(shield.GetInstanceShaderParameter("activation").AsSingle(), Is.EqualTo(.25f).Within(.001));
            runtime.SetShieldCurrent(0);
            Assert.That(shield.Visible, Is.False);
        }
        finally { world.Clear(); world.Free(); }
    }

    [Test]
    public void HoverAndHitFlashAreIndependentAndLocalToOneSprite()
    {
        var world = new GameWorld { AuthoritativeItems = true };
        TestRoot.AddChild(world);
        try
        {
            var ship = world.Entities[world.ApproveSpawn(1, new("fighter")).EntityId];
            var other = world.Entities[world.ApproveSpawn(2, new("fighter")).EntityId];
            var sprite = ship.ShipPresentation.Sprite;
            var flash = ship.GetNode<AnimationPlayer>("ShipVisuals/HitFlash");
            Assert.That(sprite.Material, Is.SameAs(other.ShipPresentation.Sprite.Material));
            ship.ShipPresentation.SetHovered(true);
            Assert.That(sprite.GetInstanceShaderParameter("hovered").AsBool(), Is.True);
            Assert.That(other.ShipPresentation.Sprite.GetInstanceShaderParameter("hovered").AsBool(), Is.False);
            ship.ShipRuntime.ResolveDamage(0);
            Assert.That(flash.IsPlaying(), Is.False);
            Assert.That(ship.ShipRuntime.ResolveDamage(1).HealthDamage, Is.Positive);
            Assert.That(sprite.GetInstanceShaderParameter("hit_flash").AsSingle(), Is.EqualTo(1));
            Assert.That(other.ShipPresentation.Sprite.GetInstanceShaderParameter("hit_flash").AsSingle(), Is.Zero);
            flash.Advance(.09);
            Assert.That(sprite.GetInstanceShaderParameter("hit_flash").AsSingle(), Is.InRange(.4f, .6f));
            flash.Advance(.1);
            Assert.That(sprite.GetInstanceShaderParameter("hit_flash").AsSingle(), Is.Zero);
            Assert.That(sprite.GetInstanceShaderParameter("hovered").AsBool(), Is.True);
            ship.ShipPresentation.SetHovered(false);
            Assert.That(sprite.GetInstanceShaderParameter("hovered").AsBool(), Is.False);
            ship.ShipRuntime.ResolveDamage(1);
            Assert.That(flash.IsPlaying(), Is.True);
        }
        finally { world.Clear(); world.Free(); }
    }

    [TestCase(true)]
    [TestCase(false)]
    public void NewLifeClearsThePreviousHitOnTheReusedShipAndItsNewReplica(bool enemy)
    {
        using var host = new TestWorldContext();
        using var client = new TestWorldContext(authoritative: false);
        var world = host.GameWorld;
        if (enemy)
        {
            world.AgentSpawner.Request = new("alien_fighter", Vector2.Zero, 0, 2);
            world.AgentSpawner.SpawnInterval = 1;
            world.AgentSpawner.Step(1);
        }
        else world.ApproveSpawn(1, new("fighter"));

        var previousId = world.CaptureTopology().Entities[0].EntityId;
        var ship = world.Entities[previousId];
        var flash = ship.GetNode<AnimationPlayer>("ShipVisuals/HitFlash");
        ship.ShipRuntime.ResolveDamage(1_000_000);
        Assert.That(ship.ShipRuntime.IsAlive, Is.False);
        Assert.That(flash.IsPlaying(), Is.True);

        if (enemy) world.AgentSpawner.Step(1);
        else
        {
            Assert.That(world.RequestRespawn(1, previousId, world.Players[1].ControlGeneration), Is.True);
            world.StepPlayerRespawns(1, _ => true);
        }
        Assert.That(ship.EntityId, Is.Not.EqualTo(previousId));
        Assert.That(world.Entities[ship.EntityId], Is.SameAs(ship));
        Assert.That(ship.ShipRuntime.LastHitRevision, Is.Zero);
        Assert.That(flash.IsPlaying(), Is.False);
        Assert.That(ship.ShipPresentation.Sprite.GetInstanceShaderParameter("hit_flash").AsSingle(), Is.Zero);

        client.GameWorld.ApplyTopology(world.CaptureTopology());
        var replica = client.GameWorld.Entities[ship.EntityId];
        var replicaFlash = replica.GetNode<AnimationPlayer>("ShipVisuals/HitFlash");
        using var publisher = new GameplayDeltaState();
        using var receiver = new GameplayDeltaReceiver();
        void Publish()
        {
            using var rows = new Godot.Collections.Array { publisher.Encode(1, ship.ShipRuntime.CaptureForSync())! };
            Assert.That(receiver.Apply(rows, client.GameWorld, GameplayDefinitions.Current, _ => ship.EntityId), Is.True);
        }

        Publish();
        Assert.That(replicaFlash.IsPlaying(), Is.False);
        ship.ShipRuntime.ResolveDamage(1);
        Publish();
        Assert.That(flash.IsPlaying() && replicaFlash.IsPlaying(), Is.True);
    }

    [Test]
    public void ShieldContactSurvivesRecoveryWithoutReplayingJoinHistoryOrDuplicateShots()
    {
        using var host = new TestWorldContext(new DevelopmentLoadout());
        using var client = new TestWorldContext(authoritative: false);
        using var publisher = new GameplayDeltaState();
        using var receiver = new GameplayDeltaReceiver();
        var id = host.GameWorld.ApproveSpawn(1, PlayerStartupData.Create()).EntityId;
        var target = host.GameWorld.Entities[id];
        client.GameWorld.ApplyTopology(host.GameWorld.CaptureTopology());
        var replica = client.GameWorld.Entities[id];
        var presentation = replica.ShipPresentation;
        var shield = presentation.Shield;
        var state = new ShipGameplaySyncState();
        var definitions = GameplayDefinitions.Current;

        ShieldContact Hit(Vector2 point)
        {
            target.ShipRuntime.AdvanceResources(target.ShipRuntime.AuthoritativeTick + 1);
            var before = target.ShipRuntime.Revision;
            Assert.That(target.ShipRuntime.ResolveDamage(1).ShieldDamage, Is.Positive);
            var impact = target.RecordShieldImpact(1, point, before);
            target.CaptureGameplaySyncState(state);
            Assert.That(impact.Revision, Is.GreaterThan(before));
            Assert.That(state.LatestShieldContact, Is.EqualTo(new ShieldContact(impact.Revision, point)));
            return state.LatestShieldContact;
        }

        void Baseline(bool joining)
        {
            target.CaptureGameplaySyncState(state);
            using var row = GameplaySnapshotCodec.Encode(id, state);
            using var rows = new Godot.Collections.Array { row };
            Assert.That(GameplaySnapshotCodec.TryDecode(rows, definitions, out var decoded), Is.True);
            Assert.That(replica.ApplyGameplaySyncState(decoded[0], presentDestruction: !joining), Is.True);
            receiver.Seed(id, replica);
        }

        void Publish(bool hasContact)
        {
            target.CaptureGameplaySyncState(state);
            using var rows = new Godot.Collections.Array { publisher.Encode(1, state)! };
            using var delta = rows[0].AsGodotArray();
            using var resources = delta[5].AsGodotArray();
            using var contact = resources[13];
            Assert.That(contact.VariantType, Is.EqualTo(hasContact ? Variant.Type.Array : Variant.Type.Int));
            Assert.That(receiver.Apply(rows, client.GameWorld, definitions, _ => id), Is.True);
        }

        var historical = Hit(new(1, 2));
        Baseline(joining: true);
        shield._Process(2);
        presentation.AdvanceShieldContacts(1);
        presentation.PresentShieldContact(historical);
        Assert.That(shield.Visible, Is.False);

        var realtimeFirst = Hit(new(3, 4));
        Publish(hasContact: true);
        presentation.PresentShieldContact(realtimeFirst);
        presentation.AdvanceShieldContacts(2);
        Assert.That(shield.GetInstanceShaderParameter("hit_a").AsVector2(), Is.EqualTo(realtimeFirst.LocalPoint));
        Assert.That(shield.GetInstanceShaderParameter("ripples").AsVector4().Y, Is.EqualTo(1));

        var earlier = Hit(new(-5, 6));
        var latest = Hit(new(7, -8));
        Publish(hasContact: true);
        presentation.AdvanceShieldContacts(3.99);
        Assert.That(shield.GetInstanceShaderParameter("ripples").AsVector4().Y, Is.EqualTo(1));
        presentation.AdvanceShieldContacts(4);
        Assert.That(shield.GetInstanceShaderParameter("hit_b").AsVector2(), Is.EqualTo(latest.LocalPoint));
        presentation.PresentShieldContact(latest);
        presentation.PresentShieldContact(earlier);
        presentation.PresentShieldContact(earlier);
        Assert.That(shield.GetInstanceShaderParameter("hit_b").AsVector2(), Is.EqualTo(latest.LocalPoint));
        Assert.That(shield.GetInstanceShaderParameter("hit_c").AsVector2(), Is.EqualTo(earlier.LocalPoint));
        Assert.That(shield.GetInstanceShaderParameter("ripples").AsVector4().W, Is.EqualTo(1));

        target.ShipRuntime.SetFaction(7);
        Publish(hasContact: false);
        shield._Process(2);
        Assert.That(shield.Visible, Is.False);
        var missed = Hit(new(9, -10));
        Baseline(joining: false);
        presentation.AdvanceShieldContacts(4.99);
        Assert.That(shield.Visible, Is.False);
        presentation.AdvanceShieldContacts(5);
        Assert.That(shield.GetInstanceShaderParameter("hit_d").AsVector2(), Is.EqualTo(missed.LocalPoint));
        shield._Process(2);
        target.ShipRuntime.SetFaction(8);
        Baseline(joining: false);
        presentation.AdvanceShieldContacts(6);
        Assert.That(shield.Visible, Is.False);
    }

    [Test]
    public void EarlyShotWhileCloakedDoesNotConsumeTheReliableContactAfterDecloak()
    {
        using var context = new TestWorldContext(new DevelopmentLoadout());
        var world = context.GameWorld;
        var ship = world.Entities[world.ApproveSpawn(1, PlayerStartupData.Create()).EntityId];
        var presentation = ship.ShipPresentation;
        ship.ShipRuntime.AdvanceResources(0);
        ship.ShipRuntime.StartCloak("cloak", 1, 40, 0, 1, null);
        Assert.That(ship.ShipRuntime.IsCloaked, Is.True);
        var contact = new ShieldContact(ship.ShipRuntime.Revision + 1, new(8, -9));
        presentation.PresentShieldContact(contact);
        Assert.That(presentation.Shield.Visible, Is.False);
        ship.ShipRuntime.Decloak(1);
        presentation.QueueShieldContact(contact);
        presentation.AdvanceShieldContacts(1);
        Assert.That(presentation.Shield.Visible, Is.True);
        Assert.That(presentation.Shield.GetInstanceShaderParameter("hit_a").AsVector2(), Is.EqualTo(contact.LocalPoint));
    }

    [Test]
    public void FullyBlockedHitsQueueOnlyTheFourLatestRipplesAndDoNotFlash()
    {
        using var host = new TestWorldContext(new DevelopmentLoadout());
        using var client = new TestWorldContext(authoritative: false);
        using var publisher = new GameplayDeltaState();
        using var receiver = new GameplayDeltaReceiver();
        var id = host.GameWorld.ApproveSpawn(1, PlayerStartupData.Create()).EntityId;
        var target = host.GameWorld.Entities[id];
        client.GameWorld.ApplyTopology(host.GameWorld.CaptureTopology());
        var replica = client.GameWorld.Entities[id];
        var presentation = replica.ShipPresentation;
        var shield = presentation.Shield;
        var state = new ShipGameplaySyncState();
        var data = GameplayDefinitions.Current;
        var block = (ShieldBlockEffect)data.Effects.GetById("shieldBlock");
        target.ShipRuntime.StartShieldBlock(1, block with { Reduction = 1 }, data.AbilityDefinitions.GetById("shieldBlock"), null);
        for (var tick = 1; tick <= 5; tick++)
        {
            target.ShipRuntime.AdvanceResources(tick);
            var before = target.ShipRuntime.Revision;
            var damage = target.ShipRuntime.ResolveDamage(1);
            Assert.That(damage.ShieldContact, Is.True);
            Assert.That(damage.ShieldDamage, Is.Zero);
            var impact = target.RecordShieldImpact(1, new(tick, -tick), before);
            Assert.That(impact.Revision, Is.GreaterThan(before));
            target.CaptureGameplaySyncState(state);
            using var rows = new Godot.Collections.Array { publisher.Encode(1, state)! };
            Assert.That(receiver.Apply(rows, client.GameWorld, GameplayDefinitions.Current, _ => id), Is.True);
        }
        Assert.That(replica.ShipRuntime.LastHitRevision, Is.Zero);
        Assert.That(replica.GetNode<AnimationPlayer>("ShipVisuals/HitFlash").IsPlaying(), Is.False);
        shield._Process(2);
        presentation.AdvanceShieldContacts(1.99);
        Assert.That(shield.Visible, Is.True);
        Assert.That(shield.GetInstanceShaderParameter("hit_a").AsVector2(), Is.EqualTo(Vector2.Zero));
        presentation.AdvanceShieldContacts(2);
        Assert.That(shield.GetInstanceShaderParameter("hit_a").AsVector2(), Is.EqualTo(new Vector2(2, -2)));
        presentation.AdvanceShieldContacts(5);
        Assert.That(shield.GetInstanceShaderParameter("hit_d").AsVector2(), Is.EqualTo(new Vector2(5, -5)));
    }

    [Test]
    public void SnapshotsSkipHistoricalHitsAndDeltasFlashOnlyForUnshieldedDamage()
    {
        var world = new GameWorld();
        TestRoot.AddChild(world);
        using var host = ShipRuntimeFixture.WithCombatSystems();
        using var publisher = new GameplayDeltaState();
        using var receiver = new GameplayDeltaReceiver();
        try
        {
            var ship = world.Entities[world.ApproveSpawn(1, new("fighter")).EntityId];
            var flash = ship.GetNode<AnimationPlayer>("ShipVisuals/HitFlash");
            var definitions = GameplayDefinitions.Current;
            string? Resolve(int index) => index == 1 ? ship.EntityId : null;
            void Publish()
            {
                using var rows = new Godot.Collections.Array { publisher.Encode(1, host.CaptureForSync())! };
                Assert.That(receiver.Apply(rows, world, definitions, Resolve), Is.True);
            }

            host.SetShieldCurrent(0);
            Assert.That(host.ResolveDamage(1).HealthDamage, Is.Positive);
            using var row = GameplaySnapshotCodec.Encode(ship.EntityId, host.CaptureForSync());
            using var baseline = new Godot.Collections.Array { row };
            Assert.That(GameplaySnapshotCodec.TryDecode(baseline, definitions, out var entries), Is.True);
            Assert.That(ship.ApplyGameplaySyncState(entries[0], presentDestruction: false), Is.True);
            Assert.That(ship.ShipRuntime.LastHitRevision, Is.EqualTo(host.LastHitRevision));
            Assert.That(flash.IsPlaying(), Is.False);
            row[20] = host.Revision + 1;
            Assert.That(GameplaySnapshotCodec.TryDecode(baseline, definitions, out _), Is.False);
            host.AdvanceResources(host.ShieldDowntimeDeadline);
            host.SetShieldCurrent(30);
            Publish();
            Assert.That(flash.IsPlaying(), Is.False);
            Assert.That(host.ResolveDamage(5).ShieldDamage, Is.Positive);
            host.SetShieldCurrent(30);
            Publish();
            Assert.That(flash.IsPlaying(), Is.False);
            Assert.That(host.ResolveDamage(31).HealthDamage, Is.Positive);
            Publish();
            Assert.That(flash.IsPlaying(), Is.False);
            host.ResolveDamage(5);
            Publish();
            Assert.That(flash.IsPlaying(), Is.True);
            flash.Advance(.2);
            host.SetFaction(7);
            Publish();
            Assert.That(flash.IsPlaying(), Is.False);
            host.ResolveDamage(5);
            host.SetFaction(8);
            Publish();
            Assert.That(flash.IsPlaying(), Is.True);
            flash.Advance(.2);
            host.ResolveDamage(5);
            host.AdvanceResources(host.ShieldDowntimeDeadline);
            host.SetShieldCurrent(30);
            Publish();
            Assert.That(ship.ShipRuntime.ShieldProtectionAvailable, Is.True);
            Assert.That(flash.IsPlaying(), Is.False);
        }
        finally { world.Clear(); world.Free(); }
    }
}
