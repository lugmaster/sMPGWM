using Godot;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.ItemSystem;
using Session = sMPGWM.Tests.NetworkSystem.TradingTransportScenario.Session;

namespace sMPGWM.Tests.NetworkSystem;

internal static class UpgradeTransportScenario
{
    internal static async Task Run(Node host, string output, string mode, int port)
    {
        using var session = await Session.Start(host, mode != "server", port);
        var network = session.Network;
        var world = network.GameWorld;
        var clientReady = Path.Combine(output, "client.ready");
        var clientDone = Path.Combine(output, "client.done");
        var serverDone = Path.Combine(output, "server.done");
        if (mode == "server")
        {
            File.WriteAllText(Path.Combine(output, "server.ready"), "");
            await session.Until(() => File.Exists(clientReady) && world.Players.Count == 2, "client readiness");
            var peer = int.Parse(File.ReadAllText(clientReady));
            var cargo = world.Players[peer].ControlledShip!.InventoryController;
            if (world.ItemStore.CreateItems(cargo.ItemContainer, "laser_mk2", 1) != InventoryResult.Success ||
                world.ItemStore.CreateItems(cargo.ItemContainer, "pale_cyan_shard", 1, "jagged") != InventoryResult.Success)
                throw new InvalidOperationException("Failed to supply equipment and shard.");
            var before = cargo.InventorySnapshot;
            foreach (var station in world.SpaceStations)
                if (station.Definition.Id == "armory_station")
                {
                    await TradingTransportScenario.DockAll(session, station);
                    break;
                }
            await session.Until(() => File.Exists(clientDone), "client upgrade confirmation");
            Verify(before, cargo.InventorySnapshot);
            File.WriteAllText(serverDone, "");
            return;
        }

        var owner = world.LocalParticipant!;
        var ship = owner.ControlledShip!;
        File.WriteAllText(clientReady, owner.ControllingPeerId.ToString());
        await session.Until(() => ship.Docking.IsDocked, "Armory docking");
        network.OpenCrafting(ship.Docking.StationId);
        await session.Until(() => network.CurrentCrafting != null, "Armory inventory");
        var inventory = ship.InventoryController;
        var initial = inventory.InventorySnapshot;
        var (laser, shard) = Select(initial);
        string? feedback = null;
        network.UpgradeFinished += message => feedback = message;
        var wrong = GameplayDefinitions.Current.Modifiers.GetIndexById("health_flat");
        if (!network.RequestUpgrade(ship.Docking.StationId, laser, [shard], [wrong, wrong]))
            throw new InvalidOperationException("Could not request invalid upgrade.");
        await session.Until(() => !network.UpgradePending, "invalid selection rejection");
        if (string.IsNullOrEmpty(feedback) || inventory.Revision != initial.Revision)
            throw new InvalidOperationException("Host did not reject incompatible modifiers atomically.");

        var retryAt = Time.GetTicksMsec() + 40;
        await session.Until(() => Time.GetTicksMsec() >= retryAt, "item request interval");
        var damage = GameplayDefinitions.Current.Modifiers.GetIndexById("weapon_damage_flat");
        if (!network.RequestUpgrade(ship.Docking.StationId, laser, [shard], [damage, damage]))
            throw new InvalidOperationException("Could not request upgrade.");
        await session.Until(() => !network.UpgradePending, "upgrade acknowledgement");
        if (feedback != "") throw new InvalidOperationException("Upgrade failed: " + feedback);
        Verify(initial, inventory.InventorySnapshot);
        File.WriteAllText(clientDone, "");
        await session.Until(() => File.Exists(serverDone), "server verification");
    }

    private static (ItemEntityId Laser, ItemEntityId Shard) Select(InventorySnapshot inventory)
    {
        ItemEntityId laser = default, shard = default;
        foreach (var item in inventory.Slots)
        {
            if (item?.DefinitionId == "laser_mk2") laser = item.Id;
            if (item?.DefinitionId == "pale_cyan_shard" && item.Quality?.Id == "jagged") shard = item.Id;
        }
        if (laser == default || shard == default) throw new InvalidOperationException("Expected cargo missing.");
        return (laser, shard);
    }

    private static void Verify(InventorySnapshot before, InventorySnapshot after)
    {
        var (laser, shard) = Select(before);
        if (after.Revision != before.Revision + 1) throw new InvalidOperationException("Unexpected inventory revision.");
        var applied = false;
        foreach (var item in after.Slots)
        {
            if (item?.Id == shard) throw new InvalidOperationException("Consumed shard still present.");
            if (item?.Id == laser)
                applied = item.Upgrades.Count == 1 && item.Upgrades[0].Modifiers.Count == 2 &&
                    ((WeaponItemDefinition)item.ItemDefinition).Damage > ((WeaponItemDefinition)item.BaseDefinition).Damage;
        }
        if (!applied) throw new InvalidOperationException("Upgrade did not synchronize.");
    }
}
