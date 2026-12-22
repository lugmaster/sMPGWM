using Godot;
using sMPGWM.Scripts.CombatSystem;
using sMPGWM.Scripts.GameConfigSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WeaponSystem;
using Session = sMPGWM.Tests.NetworkSystem.TradingTransportScenario.Session;

namespace sMPGWM.Tests.NetworkSystem;

internal static class FirstHitTransportScenario
{
    internal static async Task Run(Node host, string output, string mode, int port)
    {
        using var session = await Session.Start(host, mode != "server", port);
        var network = session.Network;
        var world = network.GameWorld;
        var sync = network.SynchronizationCoordinator!;
        var sensors = sync.PlayerController.ShipSensorController!;
        var first = world.Players[1].ControlledShip!;
        var ready = Path.Combine(output, "client.ready");
        var done = Path.Combine(output, "client.done");
        if (mode == "server")
        {
            var second = world.SpawnEntity(new(Guid.NewGuid().ToString("N"), first.Definition.Name,
                first.GlobalPosition + Vector2.Down * 250, first.GlobalRotation, Vector2.Zero));
            first.ShipRuntime.SetFaction(2);
            second.ShipRuntime.SetFaction(2);
            File.WriteAllText(Path.Combine(output, "server.ready"), "");
            await session.Until(() => File.Exists(ready), "client has both contacts");
            var cloakTick = sync.CompletedTick;
            first.ShipRuntime.StartCloak("cloak", cloakTick, 1, 0, 0, null);
            await session.Until(() => sync.CompletedTick >= cloakTick + GameConfig.CloakDamageGraceTicks, "cloak damage grace period");
            var peer = 0;
            foreach (var id in world.Players.Keys) if (id != 1) peer = id;
            var owner = world.Players[peer];
            var shooter = owner.ControlledShip!;
            var plan = WeaponDefinitionCompiler.Prepare(GameplayDefinitions.Current.Items.GetById("hercules_mk1"))!;
            void Launch(ShipController target, long sequence) =>
                world.Projectiles.Launch(new(shooter.EntityId, shooter.ShipRuntime.FactionId, owner.ControlGeneration,
                    123, sequence, 0, plan.Profile, sync.CompletedTick + 1, target.GlobalPosition + Vector2.Right * 100,
                    Vector2.Left * plan.ProjectileSpeed, plan.FlightDurationTicks, DamageRequest.Neutral(1),
                    plan.Definition.Targets, plan.Definition.AffectedTargets)
                {
                    Definition = plan.Definition.Projectile, ShooterInstanceId = shooter.ShipInstanceId,
                    AttackerAccountId = owner.Account!.RuntimeId
                });
            long firstTick = -1, secondTick = -1;
            first.ShipRuntime.Attacked += (_, tick) => firstTick = tick;
            second.ShipRuntime.Attacked += (_, tick) => secondTick = tick;
            Launch(first, 1);
            Launch(second, 2);
            await session.Until(() => world.Projectiles.Count == 0, "projectile impacts");
            Assert.That(firstTick, Is.Positive);
            Assert.That(secondTick, Is.EqualTo(firstTick));
            Assert.That(first.ShipRuntime.IsCloaked, Is.False);
            Assert.That(sensors.SelectedTarget, Is.Null);
            await session.Until(() => File.Exists(done), "remote scanner confirmation");
            return;
        }

        await session.Until(() => sensors.ContactCount == 2, "both ships in scanner range");
        Assert.That(sensors.SelectedTarget, Is.Null);
        File.WriteAllText(ready, "");
        await session.Until(() => first.ShipRuntime.IsCloaked, "first target hidden before impact");
        await session.Until(() => network.ScannerSummary != null, "automatic scan subscription");
        Assert.That(sensors.ScanTarget, Is.SameAs(first));
        File.WriteAllText(done, "");
    }
}
