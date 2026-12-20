using Godot;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.ItemSystem;
using Session = sMPGWM.Tests.NetworkSystem.TradingTransportScenario.Session;

namespace sMPGWM.Tests.NetworkSystem;

internal static class OrbTransportScenario
{
    internal static async Task Run(Node host, string output, string mode, int port)
    {
        using var session = await Session.Start(host, mode != "server", port);
        var network = session.Network;
        var world = network.GameWorld;
        var sync = network.SynchronizationCoordinator!;
        var ready = Path.Combine(output, "orb.ready");
        var done = Path.Combine(output, "orb.done");
        const string ability = "disruptiveExplosion";
        const string key = "hightech_slot_2";
        var target = world.Players[1].ControlledShip!;
        if (mode == "server")
        {
            target.ShipRuntime.SetFaction(2);
            File.WriteAllText(Path.Combine(output, "server.ready"), "");
            await session.Until(() => File.Exists(ready), "remote player ready");
            var peer = 0;
            foreach (var id in world.Players.Keys) if (id != 1) peer = id;
            var player = world.Players[peer];
            var ship = player.ControlledShip!;
            var cargo = ship.InventoryController;
            var gear = ship.EquipmentController;
            void Install(string item, ItemEntityId? module, int? runtime)
            {
                var index = 0;
                while (index < cargo.Capacity && cargo.InventorySnapshot.Slots[index]?.DefinitionId != item) index++;
                Assert.That(index, Is.LessThan(cargo.Capacity));
                Assert.That(player.Transfer(new(0, ItemCellAddress.Inventory(index), cargo.InventorySnapshot.Slots[index]!.Id,
                    ItemCellAddress.Equipment(key), module, cargo.Revision, gear.Revision, RuntimeSlot: runtime),
                    sync.CompletedTick), Is.EqualTo(TransferResult.Success));
            }
            Install("psionic_amplifier", null, null);
            var amplifier = gear.EquipmentSnapshot.Slots[gear.FindSlot(key)]!;
            Install("psionic_runtime_disruptive_explosion", amplifier.Id, 0);
            await session.Until(() => world.Orbs.Count == 1, "host accepted point cast");
            Assert.That(world.Orbs[0].CasterId, Is.EqualTo(ship.EntityId));
            Assert.That(world.Orbs[0].Active, Is.True);
            await session.Until(() => target.ShipRuntime.IsDisrupted, "host applied remote detonation");
            await session.Until(() => File.Exists(done), "client received disruption and cooldown");
            return;
        }

        var caster = world.LocalParticipant!.ControlledShip!;
        var equipment = caster.EquipmentController;
        var slot = equipment.FindSlot(key);
        File.WriteAllText(ready, "");
        await session.Until(() => equipment.EquipmentSnapshot.Slots[slot]?.RuntimeSlots[0] != null &&
            caster.ShipRuntime.Energy.Current >= 20, "installed runtime replicated");
        var provider = equipment.EquipmentSnapshot.Slots[slot]!.RuntimeSlots[0]!;
        var source = AbilitySource.Equipment(key, checked((long)provider.Id.Value));
        network.RequestAbilitySelection([new(ability, source.Kind, key)], default);
        var point = target.GlobalPosition;
        network.ActivateAbility(ability, caster.EntityId, source, point);
        await session.Until(() => world.Orbs.Count == 1 && world.Orbs[0].Active, "client received deployed orb");
        var orb = world.Orbs[0];
        Assert.That(orb.Destination, Is.EqualTo(point));
        Assert.That(orb.Owner, Is.EqualTo(source.Entity));
        Assert.That(orb.SourceId, Is.EqualTo(EffectSource.Runtime));
        var data = network.AbilityRuntime.GameplayCatalogues;
        Assert.That(caster.ShipRuntime.AbilityDeadline(ability, source), Is.Zero);
        await session.Until(() => sync.HostEstimate >= orb.LaunchTick + 40, "orb reaches point");
        network.ActivateAbility(ability, caster.EntityId, source);
        await session.Until(() => world.Orbs.Count == 1 && !world.Orbs[0].Active &&
            target.ShipRuntime.IsDisrupted && caster.ShipRuntime.AbilityDeadline(ability, source) > 0,
            "replicated detonation and cooldown");
        var burst = world.Orbs[0];
        Assert.That(burst.Id, Is.EqualTo(orb.Id));
        Assert.That(burst.SourceId, Is.EqualTo(EffectSource.Runtime));
        var disruption = target.ShipRuntime.ActiveBehaviours[0];
        Assert.That(disruption.SourceId, Is.EqualTo(EffectSource.Runtime));
        Assert.That(disruption.Ability, Is.SameAs(data.AbilityDefinitions.All[orb.Ability]));
        Assert.That(burst.DetonationTick - orb.LaunchTick, Is.LessThan(300));
        Assert.That(caster.ShipRuntime.AbilityDeadline(ability, source), Is.EqualTo(burst.DetonationTick + 240));
        File.WriteAllText(done, "");
    }
}
