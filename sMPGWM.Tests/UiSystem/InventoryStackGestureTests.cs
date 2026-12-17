using Godot;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.ItemSystem.Hotbar;
using sMPGWM.Scripts.UiSystem;
using sMPGWM.Scripts.UiSystem.HudSystem;
using sMPGWM.Scripts.UiSystem.Items;
using sMPGWM.Scripts.UiSystem.OverlayMenuSystem;
using sMPGWM.Scripts.UiSystem.OverlayMenuSystem.InventoryMenu;
using sMPGWM.Scripts.UtilitySystem.UiComponents;

namespace sMPGWM.Tests.UiSystem;

[Category("Godot")]
public sealed class InventoryStackGestureTests
{
    [Test]
    public void PlacementCursorTracksCargoEquipmentAndHotbarAndClearsOnCancel()
    {
        using var fixture = new Fixture(7);
        var pointer = fixture.Pointer;
        var cargo = fixture.Empty;
        var equipment = fixture.Menu.GetNode<EquipmentContainer>("%EquipmentSection/%EquipmentContainer").Cells[0];
        var hotbar = fixture.HotbarSlots;
        Click(fixture.Source, MouseButton.Left);
        pointer.UpdateTarget(cargo);
        Assert.That(Cursors.Current, Is.EqualTo(CursorKind.Default));
        pointer.UpdateTarget(equipment);
        Assert.That(Cursors.Current, Is.EqualTo(CursorKind.Disabled));
        pointer.UpdateTarget(hotbar[1]);
        Assert.That(Cursors.Current, Is.EqualTo(CursorKind.Disabled));
        pointer.UpdateTarget(cargo);
        Assert.That(Cursors.Current, Is.EqualTo(CursorKind.Default));
        pointer.UpdateTarget(null);
        Assert.That(Cursors.Current, Is.EqualTo(CursorKind.Disabled));
        fixture.Menu.CancelInteraction();
        Assert.That(Cursors.Current, Is.EqualTo(CursorKind.Default));

        Click(hotbar[0], MouseButton.Left);
        pointer.UpdateTarget(cargo);
        Assert.That(Cursors.Current, Is.EqualTo(CursorKind.Disabled));
        pointer.UpdateTarget(hotbar[1]);
        Assert.That(Cursors.Current, Is.EqualTo(CursorKind.Default));
        pointer.UpdateTarget(hotbar[0]);
        Assert.That(Cursors.Current, Is.EqualTo(CursorKind.Disabled));
        fixture.Menu.Suspend();
        Assert.That(Cursors.Current, Is.EqualTo(CursorKind.Default));
        Assert.That(fixture.Queued, Is.Null);
    }

    [Test]
    public void DragCursorMatchesNativeDropValidationAndResetsAtDragEnd()
    {
        using var fixture = new Fixture(7);
        using var press = new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true };
        var source = fixture.Source;
        source._GuiInput(press);
        using var drag = source._GetDragData(Vector2.Zero);
        var target = fixture.Empty;
        fixture.Pointer.UpdateTarget(target);
        Assert.That(target._CanDropData(Vector2.Zero, drag), Is.True);
        Assert.That(Cursors.Current, Is.EqualTo(CursorKind.Default));
        var hotbar = fixture.HotbarSlots[1];
        fixture.Pointer.UpdateTarget(hotbar);
        Assert.That(hotbar._CanDropData(Vector2.Zero, drag), Is.False);
        Assert.That(Cursors.Current, Is.EqualTo(CursorKind.Disabled));
        fixture.Menu._Notification((int)Control.NotificationDragEnd);
        Assert.That(Cursors.Current, Is.EqualTo(CursorKind.Default));
        Assert.That(fixture.Menu.IsCarrying, Is.False);
        Assert.That(fixture.Queued, Is.Null);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void ShiftPickupPreviewsHalfAndCommitsOnlyThroughAuthority(bool dialog)
    {
        using var fixture = new Fixture(7);
        var source = fixture.Source;
        var destination = fixture.AtVisualSlot(10);
        Click(source, dialog ? MouseButton.Left : MouseButton.Right, shift: true);
        if (dialog)
        {
            Assert.That(fixture.Dialog.Visible, Is.True);
            Assert.That(fixture.Dialog.GetNode<SpinBox>("Content/Quantity").Value, Is.EqualTo(3));
            fixture.Dialog.EmitSignal(StackSplitDialog.SignalName.Confirmed);
        }
        Assert.That(fixture.Menu.IsCarrying, Is.True);
        Assert.That(source.GetNode<Label>("QuantityLabel").Text, Is.EqualTo("4"));
        Assert.That(fixture.Items.InventoryController.InventorySnapshot.Slots[0]!.Count, Is.EqualTo(7));
        Click(destination, MouseButton.Left);
        Assert.That(fixture.Queued, Is.Not.Null);
        Assert.That(fixture.Queued!.Quantity, Is.EqualTo(3));
        Assert.That(fixture.Items.InventoryController.InventorySnapshot.Slots[0]!.Count, Is.EqualTo(7));
        Assert.That(fixture.Items.Transfer(fixture.Queued), Is.EqualTo(TransferResult.Success));
        var snapshot = fixture.Items.InventoryController.InventorySnapshot;
        Assert.That(snapshot.Slots[0]!.Count, Is.EqualTo(4));
        Assert.That(snapshot.Slots[fixture.Queued.Destination.InventoryAddress!.Value]!.Count, Is.EqualTo(3));
        Assert.That(snapshot.Occupied.Count, Is.EqualTo(2));
        var placed = snapshot.Slots[fixture.Queued.Destination.InventoryAddress!.Value]!;
        Assert.That(((ItemCellBinding)fixture.AtVisualSlot(10).Binding!).Entity!.Id, Is.EqualTo(placed.Id));
        Assert.That(((ItemCellBinding)fixture.AtVisualSlot(1).Binding!).Entity, Is.Null);
    }

    [Test]
    public void CancelSplitAndCancelHalfPickupKeepOriginalStackAndRestoreDisplay()
    {
        using var fixture = new Fixture(7);
        var source = fixture.Source;
        Click(source, MouseButton.Left, shift: true);
        fixture.Dialog.EmitSignal(StackSplitDialog.SignalName.Canceled);
        Assert.That(fixture.Dialog.Visible, Is.False);
        Assert.That(fixture.Menu.IsCarrying, Is.False);
        Assert.That(fixture.Queued, Is.Null);
        Click(source, MouseButton.Right, shift: true);
        Assert.That(source.GetNode<Label>("QuantityLabel").Text, Is.EqualTo("4"));
        Click(source, MouseButton.Right);
        Assert.That(fixture.Menu.IsCarrying, Is.False);
        Assert.That(source.GetNode<Label>("QuantityLabel").Text, Is.EqualTo("7"));
        Assert.That(fixture.Items.InventoryController.InventorySnapshot.Occupied.Count, Is.EqualTo(1));
        Assert.That(fixture.Queued, Is.Null);
    }

    [Test]
    public void SingleItemShiftClicksBehaveAsNormalLeftPickupAndRightCancel()
    {
        using var fixture = new Fixture(1);
        Click(fixture.Source, MouseButton.Left, shift: true);
        Assert.That(fixture.Menu.IsCarrying, Is.True);
        Assert.That(fixture.Dialog.Visible, Is.False);
        Click(fixture.Source, MouseButton.Right, shift: true);
        Assert.That(fixture.Menu.IsCarrying, Is.False);
        Assert.That(fixture.Dialog.Visible, Is.False);
        Assert.That(fixture.Queued, Is.Null);
        Assert.That(fixture.Items.InventoryController.InventorySnapshot.Slots[0]!.Count, Is.EqualTo(1));
    }

    private static void Click(ClickableIcon cell, MouseButton button, bool shift = false)
    {
        using var down = new InputEventMouseButton { ButtonIndex = button, Pressed = true, ShiftPressed = shift };
        using var up = new InputEventMouseButton { ButtonIndex = button, Pressed = false, ShiftPressed = shift };
        cell._GuiInput(down);
        cell._GuiInput(up);
    }

    private sealed class Fixture : IDisposable
    {
        internal readonly ShipItemTestContext Items = new();
        private readonly InventoryEquipmentTransferService _transfers;
        private readonly ItemHotbarController _hotbar;
        private readonly UiCanvas _canvas;
        internal ItemPointerOverlay Pointer => _canvas.GetNode<ItemPointerOverlay>("%ItemPointerOverlay");
        internal ClickableIcon[] HotbarSlots => _canvas.GetNode<PlayerHud>("%PlayerHud").HotbarControl.Icons;
        internal readonly InventoryMenu Menu;
        internal readonly InventoryContainer View;
        internal TransferRequest? Queued;
        internal StackSplitDialog Dialog => Menu.GetNode<StackSplitDialog>("StackSplitDialog");
        internal ClickableIcon Source => Find(false);
        internal ClickableIcon Empty => Find(true);

        internal ClickableIcon AtVisualSlot(int visualSlot)
        {
            foreach (var cell in View.Cells)
                if (cell.Binding is ItemCellBinding { VisualSlot: { } slot } && slot == visualSlot) return cell;
            throw new AssertionException("Missing visual inventory slot.");
        }

        internal Fixture(int count)
        {
            Assert.That(Items.ItemStore.CreateItems(Items.InventoryController.ItemContainer, "iron_ore", count),
                Is.EqualTo(InventoryResult.Success));
            _transfers = new InventoryEquipmentTransferService(Items.InventoryController, Items.EquipmentController);
            _transfers.SetAuthority(request => { Queued = request; return TransferResult.Pending; });
            _canvas = GD.Load<PackedScene>("res://scenes/game/ui_canvas.tscn").Instantiate<UiCanvas>();
            ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(_canvas);
            _canvas.BindInventory(Items.InventoryController, Items.EquipmentController, _transfers);
            _hotbar = new ItemHotbarController(Items.InventoryController, Items.EquipmentController, _transfers);
            _hotbar.BindAction(0, "0");
            _canvas.BindHotbar(_hotbar, new[] { IconsOne.Weather.SunnyWarmHotSummerSeason });
            _canvas.SetNavigationEnabled(true);
            _canvas.OpenMenu(UiWindowId.InventoryMenu);
            _canvas.SetInventoryEditSession(_transfers.OpenEditSession());
            Menu = _canvas.GetNode<Control>("Root/MenuLayer/UiContainer/MenuHost/WindowScroll/WindowRow").GetChild<InventoryMenu>(0);
            View = Menu.GetNode<InventoryContainer>("%PlayerInventory/%InventoryContainer");
        }

        private ClickableIcon Find(bool empty)
        {
            foreach (var cell in View.Cells)
                if (cell.Binding is ItemCellBinding binding && (binding.Entity == null) == empty) return cell;
            throw new AssertionException("Missing inventory cell.");
        }

        public void Dispose() { _canvas.Free(); _hotbar.Dispose(); _transfers.Dispose(); Items.Dispose(); }
    }
}
