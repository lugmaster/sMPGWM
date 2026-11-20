using System.Reflection;
using Godot;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.PlayerControllerSystem;
using sMPGWM.Scripts.SensorSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.StatSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Tests.NetworkSystem;

[Category("Godot")]
public sealed class ScannerSubscriptionTests
{
    [Test]
    public void TargetRangeAndControlChangesInvalidatePendingSubscriptionIdentity()
    {
        var world = new GameWorld { AuthoritativeItems = true, Loadout = new DevelopmentLoadout() };
        var local = new PlayerController();
        var network = new NetworkManager { World = world };
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(world);
        try
        {
            world.ApproveSpawn(1, PlayerStartupData.Create());
            world.ApproveSpawn(2, PlayerStartupData.Create());
            world.ApproveSpawn(3, PlayerStartupData.Create());
            var owner = world.Players[1];
            var observer = owner.ControlledShip!;
            var first = world.Players[2].ControlledShip!;
            var second = world.Players[3].ControlledShip!;
            observer.GlobalPosition = Vector2.Zero;
            first.GlobalPosition = second.GlobalPosition = new Vector2(100, 0);
            Equip(observer, "radar", "basic_radar");
            Equip(observer, "scanner", "basic_scanner");
            observer.Runtime.SetStatModifiers(new(StatContributionKind.Player, 1),
                [new(ShipStat.EnergyProduction, StatModifierOperation.Flat, 500)]);
            Assert.That(observer.Runtime.PoweredSystemsAvailable, Is.True);
            typeof(PlayerController).GetField("<Participant>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(local, owner);
            world.LocalPlayer = local;

            network.UpdateScanTarget(first);
            var firstIdentity = Field<long>(network, "_scanIdentity");
            Assert.That(firstIdentity, Is.GreaterThan(0));
            Assert.That(Field<ShipController>(network, "_scanTarget"), Is.SameAs(first));
            Assert.That(Field<bool>(network, "_scanRequestPending"), Is.True);
            network.UpdateScanTarget(first);
            Assert.That(Field<long>(network, "_scanIdentity"), Is.EqualTo(firstIdentity));

            SetSummary(network);
            network.UpdateScanTarget(second);
            Assert.That(network.ScanSummary, Is.Null);
            var secondIdentity = Field<long>(network, "_scanIdentity");
            Assert.That(secondIdentity, Is.GreaterThan(firstIdentity));

            SetSummary(network);
            second.GlobalPosition = new Vector2(1001, 0);
            network.UpdateScanTarget(second);
            Assert.That(network.ScanSummary, Is.Null);
            Assert.That(Field<ShipController?>(network, "_scanTarget"), Is.Null);
            var outOfRangeIdentity = Field<long>(network, "_scanIdentity");
            Assert.That(outOfRangeIdentity, Is.GreaterThan(secondIdentity));

            second.GlobalPosition = new Vector2(100, 0);
            network.UpdateScanTarget(second);
            var reentryIdentity = Field<long>(network, "_scanIdentity");
            Assert.That(reentryIdentity, Is.GreaterThan(outOfRangeIdentity));
            SetSummary(network);
            owner.CompleteRespawn();
            network.UpdateScanTarget(second);
            Assert.That(network.ScanSummary, Is.Null);
            Assert.That(Field<long>(network, "_scanIdentity"), Is.GreaterThan(reentryIdentity));

            SetSummary(network);
            observer.Runtime.SetCondition(GameplayDefinitions.Current.Conditions.GetById("disrupted"), true);
            network.UpdateScanTarget(second);
            Assert.That(network.ScanSummary, Is.Null);
            Assert.That(Field<ShipController?>(network, "_scanTarget"), Is.Null);

            typeof(NetworkManager).GetMethod("ClearScanner", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(network, null);
            Assert.That(Field<ShipController?>(network, "_scanObserver"), Is.Null);
            Assert.That(Field<bool>(network, "_scanRequestPending"), Is.False);
        }
        finally
        {
            world.LocalPlayer = null;
            network.Free(); local.Input.Free(); local.Free();
            world.Clear(); world.Free();
        }
    }

    private static void SetSummary(NetworkManager network) =>
        typeof(NetworkManager).GetProperty(nameof(NetworkManager.ScanSummary))!
            .SetValue(network, new ScannerSummary(1, [], []));

    private static T Field<T>(NetworkManager network, string name) =>
        (T)typeof(NetworkManager).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(network)!;

    private static void Equip(ShipController ship, string slot, string definition)
    {
        var items = ship.Equipment.Items;
        var staging = items.CreateContainer(1);
        try
        {
            Assert.That(items.CreateItems(staging, definition, 1), Is.EqualTo(InventoryResult.Success));
            var id = staging.Slots[0]!.Value;
            Assert.That(items.TransferItem(id, items.GetLocation(id),
                new ItemLocation(ship.Equipment.Container.Id, ship.Equipment.FindSlot(slot)), staging.Revision,
                ship.Equipment.Revision), Is.EqualTo(TransferResult.Success));
        }
        finally { items.DestroyContainer(staging); }
    }
}
