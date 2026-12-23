using Godot;
using sMPGWM.Scripts.CombatSystem;
using sMPGWM.Scripts.EconomySystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.SpaceStationSystem;
using sMPGWM.Scripts.WorldSystem;
using Session = sMPGWM.Tests.NetworkSystem.TradingTransportScenario.Session;

namespace sMPGWM.Tests.NetworkSystem;

internal static class LanAccountRestorationScenario
{
    private const int Spent = 123;

    internal static async Task Run(Node host, string output, string mode, int port)
    {
        var joined = Path.Combine(output, "client.joined");
        var leave = Path.Combine(output, "client.leave");
        var restored = Path.Combine(output, "server.restored");
        var freshReady = Path.Combine(output, "fresh.ready");
        var freshLeft = Path.Combine(output, "fresh.left");
        var ready = Path.Combine(output, "station.ready");
        var done = Path.Combine(output, "client.done");
        var accepted = Path.Combine(output, "server.done");
        if (mode == "server")
        {
            RestoredWorldState saved;
            using (var original = await Session.Start(host, false, port))
            {
                var world = original.Network.GameWorld;
                File.WriteAllText(Path.Combine(output, "server.ready"), "");
                await original.Until(() => File.Exists(joined), "initial player enrollment");
                var player = Remote(world);
                var station = world.SpaceStations[0];
                player.ControlledShip!.Position = station.Position + Vector2.Right * 400;
                await original.Until(() => station.Active, "station activation");
                var wallet = player.Account!;
                Assert.That(new CurrencyTransferService(world.ItemStore).Transfer(wallet, world.CreateTraderAccount(0), Spent), Is.True);
                var tick = original.Network.SynchronizationCoordinator!.CompletedTick;
                for (var hit = 0; hit <= station.Definition.ToleratedHits; hit++)
                    world.DamageSpaceStation(station.Id, DamageRequest.Neutral(1), tick * SimulationTiming.DeltaSeconds, wallet.RuntimeId);
                Assert.That(player.ControlledShip.ShipRuntime.TryToggleWeaponSystems(tick), Is.True);
                Assert.That(world.RequestLandingPermission(player.ControlledShip, station.Id, tick), Is.EqualTo(StationDockingResult.FineDue));
                File.WriteAllText(leave, "");
                await original.Until(() => world.Players.Count == 1, "disconnect before host capture");
                saved = original.CaptureState();
            }

            using var restart = await Session.Start(host, false, port, restored: saved);
            File.WriteAllText(restored, "");
            var resumed = restart.Network.GameWorld;
            var target = resumed.SpaceStations[0];
            await restart.Until(() => resumed.Players.Count == 2, "new player enrollment");
            Remote(resumed).ControlledShip!.Position = target.Position + Vector2.Right * 400;
            File.WriteAllText(freshReady, "");
            await restart.Until(() => resumed.Players.Count == 1, "new player disconnect");
            File.WriteAllText(freshLeft, "");
            await restart.Until(() => resumed.Players.Count == 2, "player reconnect");
            Remote(resumed).ControlledShip!.Position = target.Position + Vector2.Right * 400;
            File.WriteAllText(ready, "");
            await restart.Until(() => File.Exists(done), "restored fine payment");
            Assert.That(Remote(resumed).Account!.Revision, Is.EqualTo(2));
            File.WriteAllText(accepted, "");
            // Keep the host alive until the returning client has observed the payment confirmation.
            await restart.Until(() => resumed.Players.Count == 1, "returning player disconnect");
            return;
        }

        if (mode == "client")
        {
            using var original = await Session.Start(host, true, port);
            var wallet = original.Network.GameWorld.LocalParticipant!.Account!;
            Assert.That(wallet.Revision, Is.Zero);
            File.WriteAllLines(joined, [wallet.RuntimeId.ToString(), wallet.Balance.ToString()]);
            await original.Until(() => File.Exists(leave), "account debit and station attack");
            return;
        }
        var enrollment = File.ReadAllLines(joined);
        var id = long.Parse(enrollment[0]);
        var balance = long.Parse(enrollment[1]);
        var fresh = mode == "fresh";
        await TradingTransportScenario.Wait(host, () => File.Exists(fresh ? restored : freshLeft), "restored host ready");
        using var reconnect = await Session.Start(host, true, port);
        var network = reconnect.Network;
        var account = network.GameWorld.LocalParticipant!.Account!;
        Assert.That(account.RuntimeId, fresh ? Is.Not.EqualTo(id) : Is.EqualTo(id));
        Assert.That(account.Balance, Is.EqualTo(fresh ? balance : balance - Spent));
        Assert.That(account.Revision, Is.EqualTo(fresh ? 0 : 1));
        await reconnect.Until(() => File.Exists(fresh ? freshReady : ready), "station contact");
        var destination = network.GameWorld.SpaceStations[0];
        StationDockingResult? answer = null;
        network.StationRequestFinished += result => answer = result;
        network.ToggleWeaponSystems();
        await reconnect.Until(() => !network.GameWorld.LocalParticipant!.ControlledShip!.ShipRuntime.WeaponSystemsEnabled, "weapon shutdown");
        Assert.That(network.RequestStationPermission(destination.Id), Is.True);
        await reconnect.Until(() => answer.HasValue, "station landing response");
        if (fresh)
        {
            Assert.That(answer, Is.EqualTo(StationDockingResult.Granted));
            return;
        }
        Assert.That(answer, Is.EqualTo(StationDockingResult.FineDue));
        Assert.That(network.PayStationFine(destination.Id), Is.True);
        await reconnect.Until(() => answer == StationDockingResult.FinePaid &&
            account.Balance == balance - Spent - destination.Definition.LandingFine, "fine payment on recovered account");
        Assert.That(account.Revision, Is.EqualTo(2));
        File.WriteAllText(done, "");
        await reconnect.Until(() => File.Exists(accepted), "host confirmation");
    }

    private static PlayerSession Remote(GameWorld world)
    {
        foreach (var player in world.Participants)
            if (player.ControllingPeerId != 1) return player;
        throw new InvalidOperationException("Missing remote player.");
    }
}
