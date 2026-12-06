using System.Reflection;
using Godot;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.SpaceStationSystem;
using sMPGWM.Scripts.UiSystem;
using sMPGWM.Scripts.UiSystem.OverlayMenuSystem;
using sMPGWM.Scripts.UiSystem.OverlayMenuSystem.InventoryMenu;
using sMPGWM.Tests.Support;

namespace sMPGWM.Tests.UiSystem;

[Category("Godot")]
public sealed class StationBoardingLifecycleTests
{
    [Test]
    public void LoadingPreparesBothPanesWithoutOpeningAndBindingReplacementDiscardsThem()
    {
        using var inventory = new InventoryController();
        using var equipment = new EquipmentController(inventory.ItemStore);
        var canvas = CreateCanvas();
        try
        {
            canvas.BindInventory(inventory, equipment);
            canvas.PrepareInventoryPresentationAsync(CancellationToken.None).GetAwaiter().GetResult();
            var host = canvas.GetNode<Control>("Root/StationBoardingHost");
            var menu = host.GetChild<StationBoardingMenu>(0);
            var vendor = menu.Trading.GetNode<InventoryContainer>("%Inventories/StationInventory/InventoryContainer");
            var cargo = menu.Trading.GetNode<InventoryContainer>("%Inventories/PlayerInventory/InventoryContainer");
            Assert.That(host.Visible, Is.False);
            Assert.That(canvas.HasBlockingWindow, Is.False);
            Assert.That(vendor.Cells.Count, Is.EqualTo(InventoryController.InitialCapacity));
            Assert.That(cargo.Cells.Count, Is.EqualTo(InventoryController.InitialCapacity));
            foreach (var cell in vendor.Cells) Assert.That(cell.DragRequested, Is.Null);
            foreach (var cell in cargo.Cells) Assert.That(cell.DragRequested, Is.Null);
            canvas.SetNavigationEnabled(false);
            Assert.That(canvas.GetNode<Control>("Root/StationBoardingHost"), Is.SameAs(host));
            canvas.UnbindInventory();
            Assert.That(canvas.GetNodeOrNull<Control>("Root/StationBoardingHost"), Is.Null);
            Assert.That(host.IsQueuedForDeletion(), Is.True);
        }
        finally { canvas.Free(); }
    }

    [Test]
    public void CancellationDuringBoardingPreparationDiscardsPartialPresentation()
    {
        using var inventory = new InventoryController();
        using var equipment = new EquipmentController(inventory.ItemStore);
        using var cancellation = new CancellationTokenSource();
        var canvas = CreateCanvas();
        try
        {
            canvas.BindInventory(inventory, equipment);
            Assert.ThrowsAsync<OperationCanceledException>(() => canvas.PrepareInventoryPresentationAsync(cancellation.Token, () =>
            {
                if (canvas.GetNodeOrNull<Control>("Root/StationBoardingHost") != null) cancellation.Cancel();
                return Task.CompletedTask;
            }));
            Assert.That(canvas.GetNodeOrNull<Control>("Root/StationBoardingHost"), Is.Null);
            Assert.That(canvas.HasBlockingWindow, Is.False);
            canvas.PrepareInventoryPresentationAsync(CancellationToken.None).GetAwaiter().GetResult();
            Assert.That(canvas.GetNode<Control>("Root/StationBoardingHost").Visible, Is.False);
        }
        finally { canvas.Free(); }
    }

    [Test]
    public void LiftoffSuspendsBoardingAndNextVisitReusesCellsWithFreshCargo()
    {
        using var context = new TestSessionContext();
        var world = context.GameWorld;
        var network = context.GameSession.NetworkManager;
        var canvas = context.UiCanvas;
        world.EnrollPlayer(1, "test:boarding-lifecycle");
        world.ApproveSpawn(1, PlayerStartupData.Create());
        var ship = world.LocalParticipant!.ControlledShip!;
        var station = world.SpaceStations[0];
        canvas.BindInventory(ship.InventoryController, ship.EquipmentController);
        canvas.PrepareInventoryPresentationAsync(CancellationToken.None).GetAwaiter().GetResult();
        canvas.SetNavigationEnabled(true);
        Dock();
        Open();
        var host = canvas.GetNode<Control>("Root/StationBoardingHost");
        var menu = host.GetChild<StationBoardingMenu>(0);
        var cargo = menu.Trading.GetNode<InventoryContainer>("%Inventories/PlayerInventory/InventoryContainer");
        var vendor = menu.Trading.GetNode<InventoryContainer>("%Inventories/StationInventory/InventoryContainer");
        var cargoCell = cargo.Cells[0];
        var vendorCell = vendor.Cells[0];
        var binding = cargoCell.Binding;
        Assert.That(canvas.HasBlockingWindow, Is.True);
        menu.GetNode<Button>("%CloseButton").EmitSignal(Button.SignalName.Pressed);
        Assert.That(ship.Docking.IsDocked, Is.False, "Closing boarding must still request liftoff.");
        Assert.That(host.Visible, Is.False);
        Assert.That(canvas.HasBlockingWindow, Is.False);
        Assert.That(network.CurrentTrader, Is.Null);
        Assert.That(cargoCell.DragRequested, Is.Null);
        Assert.That(vendorCell.DragRequested, Is.Null);
        Assert.That(ship.InventoryController.ItemStore.CreateItems(ship.InventoryController.ItemContainer, "hydrogen", 1),
            Is.EqualTo(InventoryResult.Success));
        Assert.That(cargoCell.Binding, Is.SameAs(binding), "Closed boarding must not subscribe to cargo changes.");
        Dock();
        Open();
        Assert.That(host.GetChild<StationBoardingMenu>(0), Is.SameAs(menu));
        Assert.That(cargo.Cells[0], Is.SameAs(cargoCell));
        Assert.That(vendor.Cells[0], Is.SameAs(vendorCell));
        Assert.That(((ItemCellBinding)cargoCell.Binding!).Revision, Is.EqualTo(ship.InventoryController.Revision));
        Assert.That(cargoCell.DragRequested, Is.Not.Null);
        canvas.SetNavigationEnabled(false);
        Assert.That(canvas.GetNodeOrNull<Control>("Root/StationBoardingHost"), Is.Null);

        void Dock()
        {
            ship.GlobalPosition = station.Position;
            Assert.That(network.RequestStationPermission(station.Id), Is.True);
            ship.GlobalPosition = station.Position + station.Definition.HubPoints[ship.Docking.HubIndex];
            Assert.That(network.RequestStationLanding(), Is.True);
            world.StepStationDocking(new(ship.Docking.LandingStartTick + StationDockingRules.LandingDurationTicks));
        }
        void Open() => typeof(UiCanvas).GetMethod("OpenBoarding", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(canvas, new object[] { ship });
    }

    [TestCase(false, false)]
    [TestCase(false, true)]
    [TestCase(true, false)]
    [TestCase(true, true)]
    public void PreparationStopsAfterUnbindingOrDisposingTheMenu(bool craftingOnly, bool dispose)
    {
        using var inventory = new InventoryController();
        var menu = GD.Load<PackedScene>("res://scenes/ui/menu/game_overlay_menu/station_boarding_menu.tscn").Instantiate<StationBoardingMenu>();
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(menu);
        var yielded = false;
        Task Yield()
        {
            yielded = true;
            if (dispose) menu.Free();
            else menu.Unbind();
            return Task.CompletedTask;
        }
        try
        {
            Assert.ThrowsAsync<OperationCanceledException>(() => craftingOnly
                ? menu.Crafting.PrepareAsync(inventory, Yield)
                : menu.PrepareAsync(inventory, Yield));
            Assert.That(yielded, Is.True);
        }
        finally { if (GodotObject.IsInstanceValid(menu)) menu.Free(); }
    }

    private static UiCanvas CreateCanvas()
    {
        var canvas = GD.Load<PackedScene>("res://scenes/game/ui_canvas.tscn").Instantiate<UiCanvas>();
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(canvas);
        return canvas;
    }
}
