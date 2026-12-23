using Godot;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.CombatSystem;
using sMPGWM.Scripts.GameConfigSystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Scripts.MovementSystem;
using sMPGWM.Scripts.ProjectileSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.WorldSystem;
using sMPGWM.Tests.Support;

namespace sMPGWM.Tests.ShipSystem;

[Category("Godot")]
public class EnemySpawningTests
{
    [TestCase("alien_fighter")]
    [TestCase("alien_frigate")]
    [TestCase("alien_destroyer")]
    [TestCase(GameplayTestData.SupportFighterId)]
    public void EnemyAcquiresFiresAndDisengagesAtItsConfiguredDistances(string id)
    {
        using var host = new TestWorldContext();
        using var abilities = new AbilityRuntime(GameplayTestData.Load());
        var world = host.GameWorld;
        world.ApproveSpawn(1, new("fighter"));
        var target = world.Players[1].ControlledShip!;
        var enemy = world.AgentSpawner.Spawn(id, Vector2.Zero, 0, 2);
        var definition = enemy.Definition.Enemy!;
        var range = (float)definition.Weapon.Range;
        var engage = definition.EngagementRange;
        var retreat = definition.RetreatRange;
        var delay = Math.Max(GameConfig.EnemyReactionTicks, GameConfig.EnemyAimDelayTicks);
        enemy.GlobalPosition = new Vector2(240, 0);
        var tick = 0;
        void StepAt(float distance)
        {
            target.GlobalPosition = enemy.GlobalPosition + Vector2.Right * distance;
            enemy.Agent!.Step(world, abilities, tick++);
        }

        StepAt(engage + 1);
        tick += delay;
        StepAt(engage + 1);
        Assert.That(enemy.ShipRuntime.ShieldProtectionAvailable, Is.False);
        Assert.That(enemy.ShipInputState.FireMask, Is.Zero);
        StepAt(engage);
        tick += delay;
        if (range < retreat)
        {
            StepAt((range + retreat) * .5f);
            Assert.That(enemy.ShipRuntime.ShieldProtectionAvailable, Is.True);
            Assert.That(enemy.ShipInputState.FireMask, Is.Zero);
        }
        StepAt(Math.Min(range, retreat));
        Assert.That(enemy.ShipRuntime.ShieldProtectionAvailable, Is.True);
        Assert.That(enemy.ShipInputState.FireMask, Is.EqualTo(1));
        Assert.That(enemy.ShipInputState.Brake, Is.False);
        StepAt(range * .75f);
        Assert.That(enemy.ShipInputState.Brake, Is.True);
        StepAt(retreat);
        Assert.That(enemy.ShipRuntime.ShieldProtectionAvailable, Is.True);
        Assert.That(enemy.ShipInputState.FireMask, Is.EqualTo(retreat > range ? 0 : 1));
        StepAt(retreat + 1);
        Assert.That(enemy.ShipRuntime.ShieldProtectionAvailable, Is.False);
        Assert.That(enemy.ShipInputState.FireMask, Is.Zero);
        StepAt(retreat - 1);
        Assert.That(enemy.ShipRuntime.ShieldProtectionAvailable, Is.False);
        Assert.That(enemy.Agent!.CaptureState().TargetInstance, Is.EqualTo(Guid.Empty));
        StepAt(engage);
        Assert.That(enemy.ShipRuntime.ShieldProtectionAvailable, Is.False);
        Assert.That(enemy.ShipInputState.HasAim, Is.False);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void SquadTracksThroughItsLastLivingObserverRegardlessOfStepOrder(bool observerFirst)
    {
        using var host = new TestWorldContext();
        using var abilities = new AbilityRuntime(GameplayDefinitions.Current);
        var world = host.GameWorld;
        world.ApproveSpawn(1, new("fighter"));
        var player = world.Players[1].ControlledShip!;
        var observer = world.AgentSpawner.Spawn(new HostileSpawnRequest("alien_destroyer", Vector2.Zero, 0, 2) { SquadId = 7 });
        var distant = new HostileSpawnRequest("alien_fighter", new(-2000, 0), 0, 2);
        var wing = world.AgentSpawner.Spawn(distant with { SquadId = 7 });
        var other = world.AgentSpawner.Spawn(distant with { SquadId = 8 });
        var solo = world.AgentSpawner.Spawn(distant);
        var ranges = observer.Definition.Enemy!;

        void Check(float distance, int tick, bool tracking)
        {
            player.GlobalPosition = new(distance, 0);
            if (observerFirst) observer.Agent!.Step(world, abilities, tick);
            wing.Agent!.Step(world, abilities, tick);
            if (!observerFirst) observer.Agent!.Step(world, abilities, tick);
            other.Agent!.Step(world, abilities, tick);
            solo.Agent!.Step(world, abilities, tick);
            Assert.That(wing.Agent.CaptureState().TargetInstance, Is.EqualTo(tracking ? player.ShipInstanceId : Guid.Empty));
            Assert.That(wing.ShipInputState.FireMask, Is.Zero);
            Assert.That(other.Agent.CaptureState().TargetInstance, Is.EqualTo(Guid.Empty));
            Assert.That(solo.Agent.CaptureState().TargetInstance, Is.EqualTo(Guid.Empty));
        }

        Check(ranges.EngagementRange + 1, 0, false);
        Check(ranges.EngagementRange, 1, true);
        var reaction = 1 + GameConfig.EnemyReactionTicks;
        Check(ranges.RetreatRange, reaction, true);
        Assert.That(wing.ShipRuntime.ShieldProtectionAvailable, Is.True);
        Assert.That(wing.ShipInputState.Direction, Is.EqualTo(Vector2.Right));
        Check(ranges.RetreatRange + 1, reaction + 1, false);
        Check(ranges.EngagementRange, reaction + 2, true);
        observer.ShipRuntime.SetHealthCurrent(0);
        Check(ranges.EngagementRange, reaction + 3, false);
    }

    [Test]
    public void SquadMembersChooseTheirOwnClosestPlayerAndOnlyTheShipHitTurnsToTheAttacker()
    {
        using var host = new TestWorldContext(new StartLoadout());
        using var abilities = new AbilityRuntime(GameplayDefinitions.Current);
        var world = host.GameWorld;
        world.ApproveSpawn(1, new("fighter"));
        world.ApproveSpawn(2, new("fighter"));
        var left = world.Players[1].ControlledShip!;
        var right = world.Players[2].ControlledShip!;
        left.GlobalPosition = new(-400, 0);
        right.GlobalPosition = new(400, 0);
        var request = new HostileSpawnRequest("alien_fighter", new(-100, 0), 0, 2) { SquadId = 3 };
        var first = world.AgentSpawner.Spawn(request);
        var second = world.AgentSpawner.Spawn(request with { Position = new(-200, 0) });
        var third = world.AgentSpawner.Spawn(request with { Position = new(200, 0) });
        void Step(int tick)
        {
            first.Agent!.Step(world, abilities, tick);
            second.Agent!.Step(world, abilities, tick);
            third.Agent!.Step(world, abilities, tick);
        }

        Step(0);
        Assert.That(first.Agent!.CaptureState().TargetInstance, Is.EqualTo(left.ShipInstanceId));
        Assert.That(second.Agent!.CaptureState().TargetInstance, Is.EqualTo(left.ShipInstanceId));
        Assert.That(third.Agent!.CaptureState().TargetInstance, Is.EqualTo(right.ShipInstanceId));
        right.GlobalPosition = new(3000, 0);
        var hit = GameConfig.EnemyReactionTicks;
        Step(hit);
        Assert.That(third.Agent.CaptureState().TargetInstance, Is.EqualTo(left.ShipInstanceId));
        first.ShipRuntime.ResolveDamage(DamageRequest.Neutral(5), hit, attackerInstance: right.ShipInstanceId);
        first.ShipRuntime.ResolveDamage(DamageRequest.Neutral(5), hit, attackerInstance: left.ShipInstanceId);
        Step(hit + 1);
        Assert.That(first.Agent.CaptureState().TargetInstance, Is.EqualTo(right.ShipInstanceId));
        Assert.That(second.Agent.CaptureState().TargetInstance, Is.EqualTo(left.ShipInstanceId));
        Assert.That(third.Agent.CaptureState().TargetInstance, Is.EqualTo(left.ShipInstanceId));
        left.ShipRuntime.StartCloak("cloak", hit + 2, 40, 360, 1, null);
        Assert.That(left.ShipRuntime.IsCloaked, Is.True);
        Step(hit + 2);
        Assert.That(second.Agent.CaptureState().TargetInstance, Is.EqualTo(right.ShipInstanceId));
        right.ShipRuntime.StartCloak("cloak", hit + 3, 40, 360, 1, null);
        Assert.That(right.ShipRuntime.IsCloaked, Is.True);
        Step(hit + 3);
        Assert.That(first.Agent.CaptureState().TargetInstance, Is.EqualTo(Guid.Empty));
        Assert.That(second.Agent.CaptureState().TargetInstance, Is.EqualTo(Guid.Empty));
        Assert.That(third.Agent.CaptureState().TargetInstance, Is.EqualTo(Guid.Empty));
    }

    [Test]
    public void SquadAndSoloDetectionReuseTheirBuffersAtPlayerCapacity()
    {
        using var host = new TestWorldContext();
        var world = host.GameWorld;
        for (var peer = 1; peer <= MovementWire.MaxPlayers; peer++)
        {
            world.ApproveSpawn(peer, new("fighter"));
            world.Players[peer].ControlledShip!.GlobalPosition = new(40 * peer, 0);
        }
        var request = new HostileSpawnRequest("alien_fighter", Vector2.Zero, 0, 2);
        var solo = world.AgentSpawner.Spawn(request).Agent!;
        var scout = world.AgentSpawner.Spawn(request with { SquadId = 7 }).Agent!;
        var wing = world.AgentSpawner.Spawn(request with { SquadId = 7, Position = new(-3000, 0) }).Agent!;
        var squads = world.SquadMembershipIndex;
        int Count(int tick) => squads.GetDetectedPlayers(world, solo, tick).Length +
            squads.GetDetectedPlayers(world, scout, tick).Length + squads.GetDetectedPlayers(world, wing, tick).Length;

        for (var tick = 0; tick < 100; tick++) Count(tick);
        var count = 0;
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var tick = 100; tick < 1100; tick++) count += Count(tick);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.That(count, Is.EqualTo(3000 * MovementWire.MaxPlayers));
        Assert.That(allocated, Is.Zero);
    }

    [Test]
    public void IdleObserverSharesDistantHitForTheFullAlertWhileChoosingTheCloserPlayer()
    {
        using var host = new TestWorldContext();
        using var abilities = new AbilityRuntime(GameplayDefinitions.Current);
        var world = host.GameWorld;
        world.ApproveSpawn(1, new("fighter"));
        world.ApproveSpawn(2, new("fighter"));
        var close = world.Players[1].ControlledShip!;
        var attacker = world.Players[2].ControlledShip!;
        close.GlobalPosition = new(100, 0);
        attacker.GlobalPosition = new(5000, 0);
        var request = new HostileSpawnRequest("alien_fighter", Vector2.Zero, 0, 2) { SquadId = 7 };
        var observer = world.AgentSpawner.Spawn(request);
        var wing = world.AgentSpawner.Spawn(request with { Position = new(3100, 0) });
        observer.ShipRuntime.ResolveDamage(DamageRequest.Neutral(10), 0, attackerInstance: attacker.ShipInstanceId);

        void Check(int tick, ShipController expected)
        {
            observer.Agent!.Step(world, abilities, tick);
            wing.Agent!.Step(world, abilities, tick);
            Assert.That(observer.Agent.CaptureState().TargetInstance, Is.EqualTo(close.ShipInstanceId));
            Assert.That(wing.Agent.CaptureState().TargetInstance, Is.EqualTo(expected.ShipInstanceId));
        }

        Check(0, attacker);
        Check(GameConfig.EnemyDamageAlertTicks - 1, attacker);
        Check(GameConfig.EnemyDamageAlertTicks, close);
    }

    [Test]
    public void BlastDamageBeyondRetreatTracksOnlyTheAttackerAndRefreshesUntilExpiryAcrossRestoration()
    {
        using var host = new TestWorldContext();
        using var resumed = new TestWorldContext();
        using var abilities = new AbilityRuntime(GameplayDefinitions.Current);
        var world = host.GameWorld;
        world.ApproveSpawn(1, new("fighter"));
        world.ApproveSpawn(2, new("fighter"));
        var shooter = world.Players[1].ControlledShip!;
        shooter.GlobalPosition = new(2000, 0);
        world.Players[2].ControlledShip!.GlobalPosition = new(0, 1300);
        var enemy = world.AgentSpawner.Spawn("alien_fighter", Vector2.Zero, 0, 2);
        const int hit = 100;
        ProjectileBlast.Apply(world, new(40, 0), 100, shooter.EntityId, shooter.ShipRuntime.FactionId,
            TargetCategories.Enemy, TargetCategories.Enemy, null, 0, DamageRequest.Neutral(5), hit,
            new ShipController[3], out var survivors, shooterInstanceId: shooter.ShipInstanceId);
        Assert.That(survivors, Is.EqualTo(1));
        resumed.GameWorld.RestoreState(world.CaptureState(hit, 0));
        var restored = resumed.GameWorld.Entities[enemy.EntityId];
        var agent = restored.Agent!;
        agent.Step(resumed.GameWorld, abilities, hit + 1);
        Assert.That(agent.CaptureState().TargetInstance, Is.EqualTo(shooter.ShipInstanceId));
        var reaction = hit + GameConfig.EnemyReactionTicks;
        agent.Step(resumed.GameWorld, abilities, reaction);
        Assert.That(restored.ShipRuntime.ShieldProtectionAvailable, Is.True);
        Assert.That(restored.ShipInputState.FireMask, Is.Zero);
        var secondHit = reaction + 1;
        var result = restored.ShipRuntime.ResolveDamage(DamageRequest.Neutral(1), secondHit, attackerInstance: shooter.ShipInstanceId);
        Assert.That(result.ShieldDamage, Is.Positive);
        var expiry = secondHit + GameConfig.EnemyDamageAlertTicks;
        agent.Step(resumed.GameWorld, abilities, expiry - 1);
        Assert.That(restored.ShipRuntime.ShieldProtectionAvailable, Is.True);
        agent.Step(resumed.GameWorld, abilities, expiry);
        Assert.That(restored.ShipRuntime.ShieldProtectionAvailable, Is.False);
        Assert.That(agent.CaptureState().TargetInstance, Is.EqualTo(Guid.Empty));
    }

    [Test]
    public void DamageAbilityAlertsTheEnemyButCannotRevealACloakedAttacker()
    {
        using var host = new TestWorldContext(new StartLoadout());
        var world = host.GameWorld;
        var data = GameplayDefinitions.Current;
        using var abilities = new AbilityRuntime(data);
        abilities.Bind(world);
        world.ApproveSpawn(1, new("fighter"));
        var shooter = world.Players[1].ControlledShip!;
        shooter.GlobalPosition = new(2000, 0);
        var enemy = world.AgentSpawner.Spawn("alien_frigate", Vector2.Zero, 0, 2);
        var effect = data.Effects.GetById("physicalExplosionDamage");
        abilities.Execute(enemy.ShipRuntime, effect, 0, 1, shooter.EntityId, shooter.ShipRuntime.FactionId);
        enemy.Agent!.Step(world, abilities, 0);
        Assert.That(enemy.Agent.CaptureState().TargetInstance, Is.EqualTo(shooter.ShipInstanceId));
        shooter.ShipRuntime.StartCloak("cloak", 1, 40, 360, 1, null);
        Assert.That(shooter.ShipRuntime.IsCloaked, Is.True);
        enemy.Agent.Step(world, abilities, 1);
        Assert.That(enemy.Agent.CaptureState().TargetInstance, Is.EqualTo(Guid.Empty));
        shooter.ShipRuntime.Decloak(2);
        enemy.Agent.Step(world, abilities, 2);
        Assert.That(enemy.Agent.CaptureState().TargetInstance, Is.EqualTo(Guid.Empty));
    }

    [Test]
    public void CloseAmbushHitsHullUntilTheReactionTickEvenAcrossRestoration()
    {
        using var host = new TestWorldContext();
        using var resumed = new TestWorldContext();
        using var abilities = new AbilityRuntime(GameplayTestData.Load());
        var world = host.GameWorld;
        world.ApproveSpawn(1, new("fighter"));
        var player = world.Players[1].ControlledShip!;
        var enemy = world.AgentSpawner.Spawn("alien_fighter", Vector2.Zero, 0, 2);
        player.GlobalPosition = new Vector2(0, 150);
        const int detection = 100;
        var reaction = detection + GameConfig.EnemyReactionTicks;
        enemy.Agent!.Step(world, abilities, detection);
        enemy.Simulate(SimulationTiming.DeltaSeconds);
        Assert.That(enemy.GlobalRotation, Is.Zero);
        Assert.That(enemy.ShipRuntime.ShieldProtectionAvailable, Is.False);
        resumed.GameWorld.RestoreState(world.CaptureState(detection, 0));
        var restored = resumed.GameWorld.Entities[enemy.EntityId];
        restored.Agent!.Step(resumed.GameWorld, abilities, reaction - 1);
        Assert.That(restored.ShipInputState.HasAim, Is.False);
        var runtime = restored.ShipRuntime;
        var hit = runtime.ResolveDamage(10);
        Assert.That(hit.HealthDamage, Is.Positive);
        Assert.That(hit.ShieldContact, Is.False);
        Assert.That(runtime.Shield.Current, Is.EqualTo(runtime.Shield.Capacity));
        restored.Agent.Step(resumed.GameWorld, abilities, reaction);
        Assert.That(restored.ShipInputState.HasAim, Is.True);
        var targetAngle = (player.GlobalPosition - restored.GlobalPosition).Angle();
        Assert.That(restored.ShipInputState.AimAngle, Is.EqualTo(targetAngle));
        Assert.That(runtime.ShieldProtectionAvailable, Is.True);
        Assert.That(runtime.ResolveDamage(10).ShieldDamage, Is.EqualTo(10));
        Assert.That(restored.ShipInputState.FireMask, Is.Zero);
    }

    [TestCase(0, 0, 0, 0)]
    [TestCase(0, 101, 0, 7)]
    [TestCase(300, 0, 18, 0)]
    [TestCase(200, 100, 12, 6)]
    public void ReactionAndAimingUseIndependentConfigDelays(int reactionMs, int aimMs, int reaction, int aim)
    {
        var config = ConfigLoader.Instance;
        using var previousReaction = config.GetValue("enemies", "reaction_time_ms");
        using var previousAim = config.GetValue("enemies", "aim_delay_ms");
        try
        {
            config.SetValue("enemies", "reaction_time_ms", reactionMs);
            config.SetValue("enemies", "aim_delay_ms", aimMs);
            GameConfig.Load();
            Assert.That(GameConfig.EnemyReactionTicks, Is.EqualTo(reaction));
            Assert.That(GameConfig.EnemyAimDelayTicks, Is.EqualTo(aim));
            using var host = new TestWorldContext();
            using var abilities = new AbilityRuntime(GameplayTestData.Load());
            var world = host.GameWorld;
            world.ApproveSpawn(1, new("fighter"));
            world.Players[1].ControlledShip!.GlobalPosition = new(200, 0);
            var enemy = world.AgentSpawner.Spawn("alien_fighter", Vector2.Zero, 0, 2);
            var fire = Math.Max(reaction, aim);
            for (var tick = 0; tick <= fire; tick++)
            {
                enemy.Agent!.Step(world, abilities, tick);
                Assert.That(enemy.ShipRuntime.ShieldProtectionAvailable, Is.EqualTo(tick >= reaction));
                Assert.That(enemy.ShipInputState.HasAim, Is.EqualTo(tick >= reaction));
                Assert.That(enemy.ShipInputState.FireMask, Is.EqualTo(tick >= fire ? 1 : 0));
            }
            using var restored = new HostileShipAgent(enemy.Agent!.CaptureState());
        }
        finally
        {
            config.SetValue("enemies", "reaction_time_ms", previousReaction);
            config.SetValue("enemies", "aim_delay_ms", previousAim);
            GameConfig.Load();
        }
    }

    [TestCase("reaction_time_ms")]
    [TestCase("aim_delay_ms")]
    [TestCase("damage_alert_ms")]
    public void EnemyDelaysMustBeBoundedNumbers(string key)
    {
        var config = ConfigLoader.Instance;
        using var previous = config.GetValue("enemies", key);
        try
        {
            foreach (var value in new Variant[] { -1, 60001, double.NaN, "250", false })
            {
                config.SetValue("enemies", key, value);
                Assert.That(() => GameConfig.EnemyDelay(key), Throws.InvalidOperationException.With.Message.Contains(key));
            }
        }
        finally { config.SetValue("enemies", key, previous); }
    }

    [Test]
    public void EnemyShieldStateReplicatesAndSurvivesSwitchingPlayersWithoutRefilling()
    {
        using var host = new TestWorldContext();
        using var client = new TestWorldContext(authoritative: false);
        using var abilities = new AbilityRuntime(GameplayDefinitions.Current);
        using var publisher = new GameplayDeltaState();
        using var receiver = new GameplayDeltaReceiver();
        var world = host.GameWorld;
        world.ApproveSpawn(1, new("fighter"));
        world.ApproveSpawn(2, new("fighter"));
        var first = world.Players[1].ControlledShip!;
        var second = world.Players[2].ControlledShip!;
        var enemy = world.AgentSpawner.Spawn("alien_fighter", Vector2.Zero, 0, 2);
        first.GlobalPosition = new(400, 0);
        second.GlobalPosition = new(600, 0);
        client.GameWorld.ApplyTopology(world.CaptureTopology());
        var replica = client.GameWorld.Entities[enemy.EntityId];

        void Publish(bool shieldUp)
        {
            using var rows = new Godot.Collections.Array { publisher.Encode(1, enemy.ShipRuntime.CaptureForSync())! };
            Assert.That(receiver.Apply(rows, client.GameWorld, GameplayDefinitions.Current, _ => enemy.EntityId), Is.True);
            Assert.That(replica.ShipRuntime.ShieldProtectionAvailable, Is.EqualTo(shieldUp));
            Assert.That(replica.ShipRuntime.Shield.Current, Is.EqualTo(enemy.ShipRuntime.Shield.Current));
        }

        enemy.Agent!.Step(world, abilities, 0);
        Publish(false);
        var tick = GameConfig.EnemyAimDelayTicks;
        enemy.Agent.Step(world, abilities, tick);
        Publish(true);
        Assert.That(replica.ShipPresentation.Shield.Visible, Is.True);
        second.GlobalPosition = new(0, 200);
        enemy.Agent.Step(world, abilities, ++tick);
        Assert.That(enemy.Agent.CaptureState().TargetInstance, Is.EqualTo(first.ShipInstanceId));
        Assert.That(enemy.ShipInputState.FireMask, Is.EqualTo(1));
        second.GlobalPosition = new(0, 600);
        var damage = enemy.ShipRuntime.ResolveDamage(DamageRequest.Neutral(10), tick, attackerInstance: second.ShipInstanceId);
        Assert.That(damage.ShieldDamage, Is.EqualTo(10));
        enemy.Agent.Step(world, abilities, ++tick);
        Assert.That(enemy.Agent.CaptureState().TargetInstance, Is.EqualTo(second.ShipInstanceId));
        Assert.That(enemy.ShipInputState.AimAngle, Is.EqualTo(Mathf.Pi / 2));
        Assert.That(enemy.ShipInputState.FireMask, Is.Zero);
        Publish(true);
        tick += GameConfig.EnemyDamageAlertTicks;
        enemy.Agent.Step(world, abilities, tick);
        Assert.That(enemy.Agent.CaptureState().TargetInstance, Is.EqualTo(second.ShipInstanceId));
        first.GlobalPosition = second.GlobalPosition = new(enemy.Definition.Enemy!.RetreatRange + 1, 0);
        enemy.Agent.Step(world, abilities, ++tick);
        Publish(false);
        first.GlobalPosition = new(400, 0);
        enemy.Agent.Step(world, abilities, ++tick);
        enemy.Agent.Step(world, abilities, tick + GameConfig.EnemyReactionTicks);
        Publish(true);
        Assert.That(replica.ShipRuntime.Shield.Current, Is.EqualTo(replica.ShipRuntime.Shield.Capacity - 10));
    }

    [TestCase(-6)]
    [TestCase(6)]
    public void AgentFireAndTrackingLagStrafingTargetsByAQuarterSecond(int strafePerTick)
    {
        using var host = new TestWorldContext();
        using var abilities = new AbilityRuntime(GameplayTestData.Load());
        var world = host.GameWorld;
        world.ApproveSpawn(1, new("fighter"));
        var target = world.Players[1].ControlledShip!;
        var enemy = world.AgentSpawner.Spawn("alien_fighter", Vector2.Zero, 0, 2);
        target.GlobalPosition = new(400, 0);
        var delay = SimulationTiming.MillisecondsToTicks(250);
        for (var tick = 0; tick < delay; tick++)
        {
            enemy.Agent!.Step(world, abilities, tick);
            Assert.That(enemy.ShipInputState.FireMask, Is.Zero);
        }
        enemy.Agent!.Step(world, abilities, delay);
        Assert.That(enemy.ShipInputState.FireMask, Is.EqualTo(1));

        for (var tick = 1; tick <= delay; tick++)
        {
            target.GlobalPosition += new Vector2(0, strafePerTick);
            enemy.Agent.Step(world, abilities, delay + tick);
            Assert.That(enemy.ShipInputState.AimAngle, Is.Zero);
            Assert.That(enemy.ShipInputState.FireMask, Is.EqualTo(1));
        }

        using var resumed = new TestWorldContext();
        resumed.GameWorld.RestoreState(world.CaptureState(2 * delay, 0));
        var restored = resumed.GameWorld.Entities[enemy.EntityId];
        Assert.That(restored.ShipRuntime.ShieldProtectionAvailable, Is.True);
        for (var tick = 1; tick <= delay; tick++)
        {
            restored.Agent!.Step(resumed.GameWorld, abilities, 2 * delay + tick);
            Assert.That(restored.ShipInputState.AimAngle, Is.EqualTo(new Vector2(400, tick * strafePerTick).Angle()));
        }
    }

    [Test]
    public void AlienFighterUsesItsMassClassForSteeringAndPatrolBraking()
    {
        using var host = new TestWorldContext();
        var world = host.GameWorld;
        var ship = world.AgentSpawner.Spawn("alien_fighter", Vector2.Zero, 0, 2);
        Assert.That(ship.MovementConfiguration.Mass, Is.EqualTo(200));
        ship.Velocity = new Vector2(300, 0);

        // The waypoint is 310 units ahead, between the light and heavy braking thresholds.
        ship.Position = new Vector2(-70, 0);
        ship.Agent!.Step(world);
        Assert.That(ship.ShipInputState.Brake, Is.False);

        ship.SetInput(new(Vector2.Zero, 1, true, false, true, true));
        ship.Simulate(1d / 60);
        Assert.That(ship.GlobalRotation, Is.EqualTo(0.16f).Within(0.000001f));
        Assert.That(ship.Velocity.X, Is.EqualTo(292.25f).Within(0.0001f));

        ship.InstallMovementConfiguration(ship.MovementConfigurationRevision + 1,
            ship.MovementConfiguration with { Mass = 540 });
        ship.Restore(new Vector2(-70, 0), 0, new Vector2(300, 0), default);
        ship.Agent!.Step(world);
        Assert.That(ship.ShipInputState.Brake, Is.True);
    }

    [Test]
    public void EnemyReplicasNeedNoItemStateAndOnlyTheHostSpawnsLoot()
    {
        using var host = new TestWorldContext();
        using var client = new TestWorldContext(authoritative: false);
        var world = host.GameWorld;
        var ship = world.AgentSpawner.Spawn("alien_fighter", new(100, 200), 0, 2);
        var topology = world.CaptureTopology();
        var invalid = new WorldTopology([new(1, 1, ship.EntityId)], topology.Entities);
        Assert.That(invalid.IsValid(), Is.False);
        client.GameWorld.ApplyTopology(topology);
        var replica = client.GameWorld.Entities[ship.EntityId];
        var state = new ShipGameplaySyncState();
        ship.CaptureGameplaySyncState(state);
        Assert.That(replica.ApplyGameplaySyncState(state), Is.True);
        Assert.That(replica.ResolvedShipStats, Is.EqualTo(ship.Definition.Enemy!.Stats));
        Assert.That(replica.ShipRuntime.Energy.Current, Is.EqualTo(ship.Definition.Enemy.Stats.EnergyStorage));
        Assert.That(replica.MovementEnabled, Is.True);
        Assert.That(replica.ShipRuntime.ShieldProtectionAvailable, Is.False);
        Assert.That(replica.ShipRuntime.WeaponsAvailable, Is.True);
        Assert.That(world.ItemStore.IsEmpty, Is.True);
        Assert.That(client.GameWorld.ItemStore.IsEmpty, Is.True);
        ship.ShipRuntime.ResolveDamage(1000);
        ship.ShipRuntime.ResolveDamage(1000);
        ship.CaptureGameplaySyncState(state);
        Assert.That(replica.ApplyGameplaySyncState(state), Is.True);
        Assert.That(replica.ShipRuntime.IsAlive, Is.False);
        Assert.That(client.GameWorld.Loot.Drops, Is.Empty);
        Assert.That(world.Loot.Drops, Has.Count.EqualTo(1));
        var item = world.ItemStore.GetItem(world.Loot.Drops[0].ItemId);
        Assert.That(item.DefinitionId, Is.EqualTo("iron_ore"));
        Assert.That(item.Count, Is.EqualTo(1));
    }

    [Test]
    public void AutomaticSpawnsLeaveRoomForEveryRemainingPlayer()
    {
        using var host = new TestWorldContext();
        var world = host.GameWorld;
        world.ApproveSpawn(1, new("fighter"));
        var spawner = world.AgentSpawner;
        spawner.Request = new HostileSpawnRequest("alien_fighter", Vector2.Zero, 0, 2);
        spawner.MaximumSpawnAmount = WorldTopology.MaxEntities;
        spawner.SpawnInterval = 1000;
        var agentLimit = WorldTopology.MaxEntities - MovementWire.MaxPlayers;
        for (var i = 0; i <= agentLimit; i++) spawner.Step(1);
        Assert.That(world.Entities, Has.Count.EqualTo(agentLimit + 1));

        for (var peer = 2; peer <= MovementWire.MaxPlayers; peer++)
        {
            world.ApproveSpawn(peer, new("fighter"));
            spawner.Step(1);
        }
        Assert.That(world.Entities, Has.Count.EqualTo(WorldTopology.MaxEntities));
        Assert.That(world.CaptureTopology().IsValid(), Is.True);
    }

    [Test]
    public void SpawnerCapsPopulationAndRecyclesDeadShipsWithinRadius()
    {
        var world = new GameWorld { AuthoritativeItems = true };
        var root = ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests");
        root.AddChild(world);
        try
        {
            var spawner = world.AgentSpawner;
            spawner.MaximumSpawnAmount = 1;
            spawner.SpawnInterval = 2000;
            spawner.Radius = 50;
            spawner.Request = new HostileSpawnRequest("alien_fighter", new Vector2(640, 200), 0, 2);
            spawner.Step(1);
            Assert.That(world.Entities, Is.Empty);
            spawner.Step(1);
            ShipController ship = null!;
            foreach (var entity in world.Entities.Values) ship = entity;
            var identity = ship.EntityId;
            Assert.That(ship.GlobalPosition.DistanceTo(spawner.Request.Position), Is.LessThanOrEqualTo(50));
            spawner.Step(0.5);
            Assert.That(world.Entities.Count, Is.EqualTo(1));
            ship.ShipRuntime.SetHealthCurrent(0);
            spawner.Step(0);
            Assert.That(world.Entities, Is.Empty);
            Assert.That(ship.Visible, Is.False);
            spawner.Step(1.5);
            Assert.That(world.Entities[ship.EntityId], Is.SameAs(ship));
            Assert.That(ship.EntityId, Is.Not.EqualTo(identity));
            Assert.That(ship.ShipRuntime.IsAlive, Is.True);
            Assert.That(ship.ShipRuntime.Energy.Current, Is.EqualTo(ship.Definition.Enemy!.Stats.EnergyStorage));
            Assert.That(ship.Visible, Is.True);
            Assert.That(ship.ShipRuntime.ShieldProtectionAvailable, Is.False);
            Assert.That(world.Loot.Drops, Has.Count.EqualTo(1));
            ship.ShipRuntime.SetHealthCurrent(0);
            Assert.That(world.Loot.Drops, Has.Count.EqualTo(2));
        }
        finally { world.Free(); }
    }

    [Test]
    public void AgentProgressSurvivesRestorationWithoutItemContainers()
    {
        var world = new GameWorld { AuthoritativeItems = true };
        var restored = new GameWorld { AuthoritativeItems = true };
        var root = ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests");
        root.AddChild(world);
        root.AddChild(restored);
        try
        {
            var ship = world.AgentSpawner.Spawn(GameplayTestData.SupportFighterId, Vector2.Zero, 0, 2);
            Assert.That(world.ItemStore.IsEmpty, Is.True);
            ship.Position = new Vector2(240, 0);
            ship.Agent!.Step(world);
            var agentState = ship.Agent.CaptureState();
            Assert.That(agentState.Waypoint, Is.EqualTo(1));
            using var abilities = new AbilityRuntime(GameplayTestData.Load());
            ship.ShipRuntime.CommitConfiguration(1);
            ship.Agent.Step(world, abilities, 1);
            var saved = world.CaptureState(1, abilities.CaptureSequence());
            Assert.That(saved.Ships[0].Equipment, Is.Null);
            Assert.That(saved.Ships[0].Inventory, Is.Null);
            Assert.That(saved.Ships[0].Runtime.EnergyCurrent, Is.EqualTo(15));
            Assert.That(saved.Ships[0].AbilitySelection, Is.Empty);
            restored.RestoreState(saved);
            var replica = restored.Entities[ship.EntityId];
            Assert.That(restored.ItemStore.IsEmpty, Is.True);
            Assert.That(replica.ShipRuntime.Energy.Current, Is.EqualTo(15));
            Assert.That(replica.Agent!.ControlledShip, Is.SameAs(replica));
            Assert.That(replica.Agent.CaptureState(), Is.EqualTo(agentState));
            Assert.That(replica.ShipRuntime.IsEnemyAbilityOnCooldown("shieldCapacityBoost", 1800), Is.True);
            Assert.That(replica.ShipRuntime.IsEnemyAbilityOnCooldown("shieldCapacityBoost", 1801), Is.False);
        }
        finally { world.Free(); restored.Free(); }
    }

    [Test]
    public void AgentCleanupLeavesPlayerContainersAlone()
    {
        var world = new GameWorld { AuthoritativeItems = true };
        try
        {
            world.ApproveSpawn(1, new("fighter"));
            var player = world.Players[1];
            var original = player.ControlledShip!;
            var hostile = world.AgentSpawner.Spawn("alien_fighter", Vector2.Zero, 0, 2);
            var agent = hostile.Agent!;
            var inventory = original.InventoryController;
            Assert.That(world.ItemStore.CreateItems(inventory.ItemContainer, "ion_thruster", 1), Is.EqualTo(InventoryResult.Success));
            var item = inventory.InventorySnapshot.Slots[0]!;
            Assert.That(player.ControlledShip, Is.SameAs(original));
            Assert.That(player.InventoryController, Is.SameAs(inventory));
            Assert.That(inventory.InventorySnapshot.Slots[0]!.Id, Is.EqualTo(item.Id));
            agent.AssignShip(hostile);
            Assert.That(agent.ControlledShip, Is.SameAs(hostile));
            Assert.That(hostile.ControllingPlayer, Is.Null);
            Assert.That(hostile.Agent, Is.SameAs(agent));
            world.DestroyEntity(hostile.EntityId);
            Assert.That(agent.ControlledShip, Is.Null);
            Assert.Throws<ObjectDisposedException>(() => agent.AssignShip(original));
            world.Clear();
            Assert.That(world.ItemStore.IsEmpty, Is.True);
        }
        finally { world.Free(); }
    }

    [Test]
    public void DirectShipFreeRemovesWorldEntityAndDisposesItsAgent()
    {
        var world = new GameWorld { AuthoritativeItems = true };
        try
        {
            var ship = world.AgentSpawner.Spawn("alien_fighter", Vector2.Zero, 0, 2);
            var agent = ship.Agent!;
            ship.Free();
            Assert.That(world.Entities, Is.Empty);
            Assert.That(world.ItemStore.IsEmpty, Is.True);
            Assert.That(agent.ControlledShip, Is.Null);
            var replacement = world.AgentSpawner.Spawn("alien_fighter", Vector2.Zero, 0, 2);
            Assert.Throws<ObjectDisposedException>(() => agent.AssignShip(replacement));
        }
        finally { world.Free(); }
    }


}
