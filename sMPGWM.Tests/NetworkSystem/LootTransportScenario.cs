using Godot;
using sMPGWM.Scripts.ShipSystem;
using Session = sMPGWM.Tests.NetworkSystem.TradingTransportScenario.Session;

namespace sMPGWM.Tests.NetworkSystem;

internal static class LootTransportScenario
{
    internal static async Task Run(Node host, string output, string mode, int port)
    {
        using var session = await Session.Start(host, mode != "server", port);
        var world = session.Network.GameWorld;
        var local = world.LocalParticipant!.ControlledShip!;
        var initial = IronCount(local);
        var pickups = 0;
        var releases = 0;
        session.Network.ItemsPickedUp += count => pickups += count;
        session.Network.OreReleased += _ => releases++;
        var visible = Path.Combine(output, "client.visible");
        var done = Path.Combine(output, "client.done");
        var confirmed = Path.Combine(output, "server.done");
        if (mode == "server")
        {
            File.WriteAllText(Path.Combine(output, "server.ready"), "");
            await session.Until(() => world.Players.Count == 2, "client spawn");
            ShipController? remote = null;
            foreach (var player in world.Players.Values)
                if (player != world.LocalParticipant) remote = player.ControlledShip;
            if (remote == null) throw new InvalidOperationException("The client has no ship.");
            var clientInitial = IronCount(remote);
            var first = local.Position + Vector2.Up * 400;
            var second = local.Position + Vector2.Down * 400;
            if (!world.Loot.Spawn("iron_ore", 3, first, Vector2.Zero) ||
                !world.Loot.Spawn("iron_ore", 7, second, Vector2.Zero))
                throw new InvalidOperationException("Failed to spawn test ore.");
            await session.Until(() => File.Exists(visible), "replication of both drops");
            local.Position = first - local.Transform.X * 80;
            remote.Position = second - remote.Transform.X * 80;
            await session.Until(() => world.Loot.Drops.Count == 0 && File.Exists(done), "both pickups");
            if (IronCount(local) != initial + 3 || IronCount(remote) != clientInitial + 7)
                throw new InvalidOperationException("Ore was credited to the wrong cargo.");
            Assert.That(pickups, Is.EqualTo(1));
            Assert.That(releases, Is.Zero);
            File.WriteAllText(confirmed, "");
            return;
        }

        await session.Until(() => world.Loot.Drops.Count == 2, "both visible drops");
        Assert.That(pickups, Is.Zero);
        File.WriteAllText(visible, "");
        await session.Until(() => world.Loot.Drops.Count == 0 && IronCount(local) == initial + 7 && pickups > 0,
            "replicated removal, client cargo and pickup");
        Assert.That(pickups, Is.EqualTo(1));
        Assert.That(releases, Is.Zero);
        File.WriteAllText(done, "");
        await session.Until(() => File.Exists(confirmed), "host cargo verification");
    }

    private static int IronCount(ShipController ship)
    {
        var count = 0;
        foreach (var item in ship.InventoryController.InventorySnapshot.Slots)
            if (item?.DefinitionId == "iron_ore") count += item.Count;
        return count;
    }
}
