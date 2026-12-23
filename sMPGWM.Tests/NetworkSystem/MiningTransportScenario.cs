using Godot;
using sMPGWM.Scripts.AsteroidSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.ToolSystem;
using sMPGWM.Scripts.VfxSystem;
using sMPGWM.Scripts.WorldSystem;
using sMPGWM.Tests.Support;
using Session = sMPGWM.Tests.NetworkSystem.TradingTransportScenario.Session;

namespace sMPGWM.Tests.NetworkSystem;

internal static class MiningTransportScenario
{
    internal static async Task Run(Node host, string output, string mode, int port)
    {
        using var session = await Session.Start(host, mode != "server", port);
        var network = session.Network;
        var world = network.GameWorld;
        var ready = Path.Combine(output, "miner.ready");
        var cutting = Path.Combine(output, "miner.cutting");
        var done = Path.Combine(output, "miner.done");
        const string key = "tool_1";
        if (mode == "server")
        {
            PrepareField(world);
            await session.Until(() => world.IsAsteroidFieldReady(1), "host asteroid preparation");
            File.WriteAllText(Path.Combine(output, "server.ready"), "");
            await session.Until(() => File.Exists(ready), "remote player ready");
            var peer = 0;
            foreach (var id in world.Players.Keys) if (id != 1) peer = id;
            var ship = world.Players[peer].ControlledShip!;
            var gear = ship.EquipmentController;
            ItemFixture.Place(world.ItemStore, gear.ItemContainer, gear.FindSlot(key), "mining_laser_mk1");
            await session.Until(() => File.Exists(cutting), "client received mining strokes");
            Assert.That(ship.ShipRuntime.MiningTarget.Id, Is.EqualTo(1));
            var hostPickups = 0;
            network.ItemsPickedUp += count => hostPickups += count;
            var laser = (MiningLaserItemDefinition)GameplayDefinitions.Current.Items.GetById("mining_laser_mk1");
            var duration = world.GetAsteroidMiningState(1).Snapshot.InitialHardness * .35 / laser.Impact;
            Assert.That(world.MineAsteroid(1, laser, duration, world.Asteroids!.Instances[0].Position,
                ship.ShipRuntime.AuthoritativeTick), Is.True);
            Assert.That(world.Loot.Drops, Has.Count.EqualTo(1));
            world.PickupRadius = 500;
            world.StepLoot(0, id => id == peer);
            Assert.That(world.Loot.Drops, Is.Empty);
            Assert.That(hostPickups, Is.Zero);
            ship.Velocity = Vector2.Right * 100;
            await session.Until(() => !ship.ShipRuntime.MiningActive, "host stopped mining");
            Assert.That(ship.ShipRuntime.ToolEnergyConsumption, Is.Zero);
            await session.Until(() => File.Exists(done), "client stopped mining");
            return;
        }

        var miner = world.LocalParticipant!.ControlledShip!;
        var equipment = miner.EquipmentController;
        var slot = equipment.FindSlot(key);
        File.WriteAllText(ready, "");
        await session.Until(() => equipment.EquipmentSnapshot.Slots[slot] != null && world.IsAsteroidFieldReady(1),
            "mining laser and field replicated");
        var state = world.GetAsteroidMiningState(1);
        var initial = state.Snapshot.CurrentHardness;
        var pulses = new List<AcceptedToolPulse>();
        var releases = new List<Vector2>();
        var pickups = 0;
        var releasesBeforePickup = 0;
        network.OreReleased += releases.Add;
        network.ItemsPickedUp += count =>
        {
            releasesBeforePickup = releases.Count;
            pickups += count;
        };
        network.ToolPulseReceived += pulses.Add;
        network.RequestAbilitySelection([], ToolSelection.Mining);
        network.ToggleTool(key, 1, state.Snapshot.Generation);
        var effects = world.GetParent().GetNode<ToolPresentationController>("ToolEffects");
        var voice = effects.GetNode<AudioStreamPlayer2D>("MiningVoice0");
        await session.Until(() => pulses.Count >= 2 && state.Snapshot.CurrentHardness <= initial - 6 &&
            effects.ActiveCount > 0 && voice.Playing, "replicated mining strokes, progress and hum");
        Assert.That(miner.ShipRuntime.MiningActive, Is.True);
        Assert.That(pulses[0].Endpoint, Is.Not.EqualTo(pulses[1].Endpoint));
        Assert.That(world.PickAsteroid(pulses[0].Endpoint)?.InstanceId, Is.EqualTo(1));
        Assert.That(world.PickAsteroid(pulses[0].StrokeEnd)?.InstanceId, Is.EqualTo(1));
        File.WriteAllText(cutting, "");
        await session.Until(() => !miner.ShipRuntime.MiningActive && effects.ActiveCount == 0 && !voice.Playing &&
            releases.Count > 0 && pickups > 0, "replicated cancellation, ore release and pickup");
        Assert.That(releases, Has.Count.EqualTo(1));
        Assert.That(releasesBeforePickup, Is.EqualTo(1));
        Assert.That(releases[0].DistanceTo(miner.GlobalPosition), Is.LessThan(500));
        Assert.That(pickups, Is.EqualTo(1));
        File.WriteAllText(done, "");
    }

    private static void PrepareField(GameWorld world)
    {
        var assets = AsteroidPreparation.Current!;
        var field = assets.Definitions.Fields[0];
        var appearance = assets.Definitions.Families[field.Families[0].FamilyIndex].AppearanceIndices[0];
        var center = world.Population!.Definition.Players[0].Position(1);
        var rocks = new AsteroidInstanceRecord[field.AsteroidCount.Min * assets.Definitions.Generation.Layers];
        rocks[0] = new(1, 1, AsteroidRuntimeTestData.IronAppearance(assets), center + Vector2.Up * 220, .4f);
        for (var i = 1; i < rocks.Length; i++)
            rocks[i] = new(i + 1, 1, appearance, center + new Vector2(i % 20 - 10, i / 20 + 3) * 160, 0);
        world.ClearAsteroids();
        world.InstallAsteroids(assets, new AsteroidFieldLayout(1, rocks.Length + 1,
            [new AsteroidFieldRecord(1, 0, center, rocks.Length) { Radius = 4000 }], rocks));
    }
}
