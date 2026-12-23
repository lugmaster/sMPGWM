using Godot;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.WeaponSystem;
using Session = sMPGWM.Tests.NetworkSystem.TradingTransportScenario.Session;

namespace sMPGWM.Tests.NetworkSystem;

internal static class PresentationTransportScenario
{
    internal static async Task Run(Node host, string output, string mode, int port)
    {
        using var session = await Session.Start(host, mode != "server", port);
        var network = session.Network;
        var world = network.GameWorld;
        var sync = network.SynchronizationCoordinator!;
        var cutoffs = new List<long>();
        network.ShotPresentationCleared += cutoffs.Add;
        void RecordShots(string stage) => File.AppendAllText(Path.Combine(output, mode + ".shots"),
            $"{mode} {stage} tick={sync.CompletedTick}, WeaponBaselineCutoff={network.WeaponBaselineCutoff}, " +
            $"ShotDedupHighWater={network.ShotDedupHighWater}, PendingShotHighWater={network.PendingShotHighWater}, " +
            $"ShotBytesPublished={network.ShotBytesPublished}, clear cutoffs=[{string.Join(", ", cutoffs)}]\n");

        var shooterFile = Path.Combine(output, "shooter");
        var ready = Path.Combine(output, "client.ready");
        var recovering = Path.Combine(output, "client.recovering");
        var done = Path.Combine(output, "client.done");
        var point = new Vector2(26, -3);
        var lostPoint = new Vector2(-21, 7);
        var drone = GameplayDefinitions.Current.Items.GetIndexById("repair_drone");
        var kit = GameplayDefinitions.Current.Items.GetIndexById("energy_kit");
        if (mode == "server")
        {
            var player = world.LocalParticipant!.ControlledShip!;
            var shooter = world.SpawnHostileShip("alien_fighter", player.Position + Vector2.Right * 1500, 0, 2);
            File.WriteAllText(shooterFile, shooter.EntityId);
            File.WriteAllText(Path.Combine(output, "server.ready"), "");
            await session.Until(() => File.Exists(ready), "client sees the moving fighter");
            var peer = 0;
            foreach (var id in world.Players.Keys) if (id != 1) peer = id;
            var target = world.Players[peer].ControlledShip!;
            ShieldImpact Hit(Vector2 localPoint)
            {
                var previous = target.ShipRuntime.Revision;
                if (target.ShipRuntime.ResolveDamage(2).ShieldDamage <= 0)
                    throw new InvalidOperationException("The remote player's shield was offline.");
                return target.RecordShieldImpact(network.GetNetworkEntityIndex(target.EntityId), localPoint, previous);
            }

            await session.Until(() => target.ShipRuntime.IsBlocking, "host accepted shield hold");
            Assert.That(target.ShipRuntime.Hightech.Block!.Reduction, Is.EqualTo(.7));
            RecordShots("before item 123");
            var profile = GameplayDefinitions.Current.WeaponPresentations.GetById("laser_standard").Index;
            var liveShot = new AcceptedShot(sync.Session, sync.CompletedTick, 123, network.GetNetworkEntityIndex(shooter.EntityId),
                0, 1, profile, 0, shooter.GlobalPosition, target.ToGlobal(point), Vector2.Right, true, true)
                { TargetContact = true, ShieldImpact = Hit(point) };
            network.StageConsumableUse(new(sync.CompletedTick, 17, player.EntityId, target.EntityId, drone,
                player.GlobalTransform * player.ShipRuntime.ToolFixturePoint));
            network.StageConsumableUse(new(sync.CompletedTick, 18, player.EntityId, player.EntityId, kit,
                player.GlobalTransform * player.ShipRuntime.ToolFixturePoint));
            network.StagePurge(target, sync.CompletedTick);
            // Exercise deduplication across unreliable packets without applying the damage again.
            for (var copy = 0; copy < 3; copy++)
            {
                var sent = network.ShotBytesPublished;
                network.StageShot(liveShot);
                if (copy == 0) world.DestroyEntity(shooter.EntityId);
                await session.Until(() => network.ShotBytesPublished > sent, "host published shot");
            }
            RecordShots($"after three copies of item 123 at tick {liveShot.Tick}");
            await session.Until(() => File.Exists(recovering), "client requests movement recovery");

            // Drop this staged shot before publication while leaving reliable gameplay updates intact.
            network.StageShot(new AcceptedShot(sync.Session, sync.CompletedTick, 124, network.GetNetworkEntityIndex(player.EntityId),
                world.LocalParticipant!.ControlGeneration, 1, profile, 0, player.GlobalPosition, target.ToGlobal(lostPoint), Vector2.Left, true, true)
                { TargetContact = true, ShieldImpact = Hit(lostPoint) });
            network.StagePurge(target, sync.CompletedTick);
            network.ClearShotPresentation(sync.Session, sync.CompletedTick);
            await session.Until(() => !target.ShipRuntime.IsBlocking, "host processed release");
            Assert.That(target.ShipRuntime.Energy.Current, Is.Positive, "Release should end the block before exhaustion.");
            await session.Until(() => File.Exists(done), "client presentation and release");
            RecordShots("final");
            return;
        }

        var shooterId = File.ReadAllText(shooterFile);
        var visuals = world.Entities[shooterId].ShipPresentation.Visuals;
        // A recovery baseline during initial movement prediction clears all pending shots.
        await session.Until(() => sync.CompletedTick >= network.WeaponBaselineCutoff + 60,
            "stable movement timeline");
        await session.Until(() =>
            visuals.GetNodeOrNull<ColorRect>("Thruster0/Flame") is { Visible: true } flame &&
            flame.GetInstanceShaderParameter("throttle").AsVector3().X > 0 &&
            visuals.GetNode<AudioStreamPlayer2D>("EngineCruising").Playing, "remote thruster and engine voice");
        var ship = world.LocalParticipant!.ControlledShip!;
        var panel = session.Canvas.GetNode("%PlayerHud/StatsAnchor/PlayerStatsPanel");
        var grid = panel.GetNode<GridContainer>("%ActiveEffects");
        var shield = ship.ShipPresentation.Shield;
        var flash = ship.GetNode<AnimationPlayer>("ShipVisuals/HitFlash");
        var sawRipple = false;
        var sawHud = false;
        var sawTint = false;
        var liveShots = 0;
        var sawLostShot = false;
        var launches = 0;
        var kits = 0;
        var purges = 0;
        network.PurgeReceived += (target, _) =>
        {
            if (target == ship) purges++;
        };
        network.ConsumableUseReceived += launch =>
        {
            if (launch.Session == sync.Session && launch.Sequence == 18 && launch.ItemIndex == kit &&
                network.ResolveNetworkEntity(launch.Caster) == world.Players[1].ControlledShip!.EntityId &&
                launch.Caster == launch.Target) kits++;
            if (launch.Session == sync.Session && launch.Sequence == 17 && launch.ItemIndex == drone &&
                network.ResolveNetworkEntity(launch.Caster) == world.Players[1].ControlledShip!.EntityId &&
                network.ResolveNetworkEntity(launch.Target) == ship.EntityId) launches++;
        };
        network.ShotReceived += (shot, _, _) =>
        {
            if (shot.Item == 123 && shot.TargetContact && shot.ShieldImpact.LocalPoint == point) liveShots++;
            sawLostShot |= shot.Item == 124 && shot.ShieldImpact.LocalPoint == lostPoint;
        };
        ship.AbilitySelection.Replace([new("shieldBlock", AbilitySourceKind.Equipment, "shield_generator")]);
        Assert.That(ship.AbilitySelection.TryGetSource("shieldBlock", out var source), Is.True);
        network.RequestAbilitySelection(ship.AbilitySelection.Entries, default);
        RecordShots("before readiness");
        var deadline = Time.GetTicksMsec() + 8000;
        network.ActivateAbility("shieldBlock", ship.EntityId, source);
        File.WriteAllText(ready, "");
        await session.Until(() =>
        {
            Assert.That(flash.IsPlaying(), Is.False);
            sawRipple |= shield.Visible && shield.GetInstanceShaderParameter("hit_a").AsVector2() == point;
            sawTint |= ship.ShipPresentation.Visuals.Modulate.B > 1;
            sawHud |= grid.IsVisibleInTree() && grid.GetChildCount() != 0 &&
                grid.GetChild<Control>(0).TooltipText.StartsWith("Shield Block", StringComparison.Ordinal);
            if (Time.GetTicksMsec() > deadline)
            {
                RecordShots("presentation timeout");
                throw new TimeoutException($"Client presentation failed. Shots={liveShots}, drones={launches}, kits={kits}, purges={purges}, ripple={sawRipple}, tint={sawTint}, HUD={sawHud}.");
            }
            return launches > 0 && kits > 0 && purges > 0 && liveShots > 0 && sawRipple && sawTint && sawHud && !world.Entities.ContainsKey(shooterId);
        }, "shield ripple without a hull flash, block tint and HUD icon");

        RecordShots("before forced recovery");
        var clearsBeforeRecovery = cutoffs.Count;
        sync.BindingChanged(world.LocalParticipant!.ControllingPeerId);
        File.WriteAllText(recovering, "");
        var recoveredRipple = false;
        await session.Until(() =>
        {
            recoveredRipple |= shield.Visible && shield.GetInstanceShaderParameter("hit_b").AsVector2() == lostPoint;
            Assert.That(flash.IsPlaying(), Is.False);
            return cutoffs.Count - clearsBeforeRecovery >= 2 && recoveredRipple;
        }, "movement baseline and reliable ripple after a dropped shot");
        await session.Until(() => ship.ShipRuntime.Energy.Current < 65, "held block drains battery");
        Assert.That(shield.Visible && ship.ShipRuntime.IsBlocking, Is.True);
        network.ReleaseHeldAbility();
        await session.Until(() => !grid.IsVisibleInTree() && !shield.Visible &&
            ship.ShipPresentation.Visuals.Modulate == Colors.White, "shield block release");
        RecordShots("final");
        Assert.That(liveShots, Is.EqualTo(1));
        if (sawLostShot || shield.GetInstanceShaderParameter("hit_c").AsVector2() != Vector2.Zero)
            throw new InvalidOperationException("The dropped shot arrived or a shield contact was presented twice.");
        if (launches != 1) throw new InvalidOperationException("A drone launch was presented twice.");
        if (kits != 1) throw new InvalidOperationException("A kit was presented twice.");
        if (purges != 1) throw new InvalidOperationException("A Purge was presented twice.");
        File.WriteAllText(done, "");
    }
}
