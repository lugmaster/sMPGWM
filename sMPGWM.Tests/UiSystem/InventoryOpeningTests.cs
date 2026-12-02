using System.Diagnostics;
using Godot;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.UiSystem;
using sMPGWM.Scripts.UiSystem.OverlayMenuSystem;
using sMPGWM.Scripts.UiSystem.OverlayMenuSystem.InventoryMenu;
using sMPGWM.Scripts.UtilitySystem.UiComponents;

namespace sMPGWM.Tests.UiSystem;

[Category("Godot")]
public sealed class InventoryOpeningTests
{
    [TestCase(false)]
    [TestCase(true)]
    public void PreparationRetainsPresentationWithoutOpeningOrEnablingInteraction(bool restored)
    {
        using var fixture = new InventoryPreparationFixture(restored);
        var inventory = fixture.Inventory;
        var equipment = fixture.Equipment;
        var transfers = fixture.Transfers;
        var canvas = CreateCanvas();
        try
        {
            canvas.BindInventory(inventory, equipment, transfers);
            var manager = canvas.GetNode<UiWindowManager>("Root/MenuLayer/UiContainer/MenuHost");
            var row = manager.GetNode<Control>("WindowScroll/WindowRow");
            var opened = 0;
            var closed = 0;
            var editing = false;
            var preparationChanges = new List<bool>();
            canvas.InventoryPreparationChanged += preparationChanges.Add;
            manager.WindowOpening += (_, _) => opened++;
            manager.WindowClosed += _ => closed++;
            canvas.InventoryEditAvailabilityChanged += available => editing = available;
            var focus = canvas.GetViewport().GuiGetFocusOwner();
            canvas.PrepareInventoryPresentationAsync(CancellationToken.None).GetAwaiter().GetResult();
            Assert.That(row.GetChildCount(), Is.EqualTo(1));
            var menu = row.GetChild<InventoryMenu>(0);
            var view = menu.GetNode<InventoryContainer>("%PlayerInventory/%InventoryContainer");
            var cells = new ClickableIcon[view.Cells.Count];
            var bindings = new object?[cells.Length];
            for (var index = 0; index < cells.Length; index++)
            {
                cells[index] = view.Cells[index];
                bindings[index] = cells[index].Binding;
                Assert.That(cells[index].DragRequested, Is.Null);
                Assert.That(cells[index].DropRequested, Is.Null);
            }
            Assert.That(cells.Length, Is.InRange(1, 256));
            var grid = view.GetNode<ItemGrid>("%ItemGrid");
            Assert.That(grid.LogicalCount, Is.EqualTo(4032));
            var ids = new HashSet<ItemEntityId>();
            for (var index = 0; index < grid.LogicalCount; index++)
                if (grid.BindingAt(index) is ItemCellBinding { Entity: { } entity })
                {
                    Assert.That(ids.Add(entity.Id), Is.True, "Projection duplicated an item.");
                    Assert.That(entity.Count, Is.EqualTo(inventory.ItemStore.GetItem(entity.Id).Count));
                }
            Assert.That(ids, Has.Count.EqualTo(4000));
            foreach (var entry in inventory.InventorySnapshot.Occupied)
                Assert.That(ids.Contains(entry.Entity.Id), Is.True);
            Assert.That(menu.Visible, Is.False);
            Assert.That(manager.HasBlockingWindow, Is.False);
            Assert.That(canvas.GetViewport().GuiGetFocusOwner(), Is.SameAs(focus));
            Assert.That(editing, Is.False);
            Assert.That(opened, Is.Zero);
            Assert.That(closed, Is.Zero);
            Assert.That(preparationChanges, Is.EqualTo(new[] { true, false }));
            canvas.SetNavigationEnabled(false);
            Assert.That(row.GetChild(0), Is.SameAs(menu), "Repeated loading input gate must preserve preparation.");
            canvas.SetNavigationEnabled(true);
            canvas.OpenMenu(UiWindowId.InventoryMenu);
            Assert.That(row.GetChild(0), Is.SameAs(menu));
            Assert.That(view.Cells.Count, Is.EqualTo(cells.Length));
            for (var index = 0; index < cells.Length; index++)
            {
                Assert.That(view.Cells[index], Is.SameAs(cells[index]));
                Assert.That(cells[index].Binding, Is.SameAs(bindings[index]), "Unchanged first opening must reuse projection bindings.");
            }
            Assert.That(opened, Is.EqualTo(1));
            Assert.That(closed, Is.Zero);
            Assert.That(menu.Visible, Is.True);
        }
        finally { canvas.Free(); }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void EquivalentReplicatedSnapshotsReusePreparedBindings(bool openDuringUpdate)
    {
        using var fixture = new InventoryPreparationFixture();
        var views = new SnapshotViews(fixture.Inventory, fixture.Equipment);
        var canvas = CreateCanvas();
        try
        {
            canvas.BindInventory(views, views);
            canvas.PrepareInventoryPresentationAsync(CancellationToken.None).GetAwaiter().GetResult();
            canvas.SetNavigationEnabled(true);
            if (openDuringUpdate) canvas.OpenMenu(UiWindowId.InventoryMenu);
            var menu = canvas.GetNode<Control>("Root/MenuLayer/UiContainer/MenuHost/WindowScroll/WindowRow").GetChild<InventoryMenu>(0);
            var cargo = menu.GetNode<InventoryContainer>("%PlayerInventory/%InventoryContainer").Cells;
            var equipment = menu.GetNode<EquipmentContainer>("%EquipmentSection/%EquipmentContainer").Cells;
            var cargoBindings = new object?[cargo.Count];
            var equipmentBindings = new object?[equipment.Count];
            for (var index = 0; index < cargo.Count; index++) cargoBindings[index] = cargo[index].Binding;
            for (var index = 0; index < equipment.Count; index++) equipmentBindings[index] = equipment[index].Binding;
            var oldCargo = views.InventorySnapshot;
            var oldEquipment = views.EquipmentSnapshot;
            views.Renew();
            Assert.That(views.InventorySnapshot, Is.Not.SameAs(oldCargo));
            Assert.That(views.EquipmentSnapshot, Is.Not.SameAs(oldEquipment));
            Assert.That(views.InventorySnapshot.Occupied[0].Entity, Is.Not.SameAs(oldCargo.Occupied[0].Entity));
            if (!openDuringUpdate) canvas.OpenMenu(UiWindowId.InventoryMenu);
            for (var index = 0; index < cargo.Count; index++)
                Assert.That(cargo[index].Binding, Is.SameAs(cargoBindings[index]), "Equivalent replica must preserve cargo projection.");
            for (var index = 0; index < equipment.Count; index++)
                Assert.That(equipment[index].Binding, Is.SameAs(equipmentBindings[index]), "Equivalent replica must preserve equipment bindings.");
        }
        finally { canvas.Free(); }
    }

    [Test]
    public void ReopeningRefreshesCompletedWeaponGroupRequestWithoutReplacingRows()
    {
        using var fixture = new InventoryPreparationFixture();
        var world = new sMPGWM.Scripts.WorldSystem.GameWorld();
        var network = new sMPGWM.Scripts.NetworkSystem.NetworkManager { GameWorld = world };
        var canvas = CreateCanvas();
        try
        {
            canvas.BindGameplay(network);
            canvas.BindInventory(fixture.Inventory, fixture.Equipment);
            typeof(sMPGWM.Scripts.NetworkSystem.NetworkManager)
                .GetField("_pendingItemRequest", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .SetValue(network, 1L);
            canvas.PrepareInventoryPresentationAsync(CancellationToken.None).GetAwaiter().GetResult();
            canvas.SetNavigationEnabled(true);
            canvas.OpenMenu(UiWindowId.InventoryMenu);
            var menu = canvas.GetNode<Control>("Root/MenuLayer/UiContainer/MenuHost/WindowScroll/WindowRow").GetChild<InventoryMenu>(0);
            var groups = menu.GetNode<VBoxContainer>("%EquipmentSection/%EquipmentContainer/Weapons/Groups");
            var groupRow = groups.GetChild<Control>(1);
            var first = groupRow.GetNode<CheckButton>("FirstButton");
            Assert.That(first.Disabled, Is.True);
            canvas.CloseMenu(UiWindowId.InventoryMenu);
            network.ResetItemBinding();
            Assert.That(network.WeaponGroupRequestPending, Is.False);
            Assert.That(first.Disabled, Is.True, "Closed inventory must not have a request-completion subscription.");
            canvas.OpenMenu(UiWindowId.InventoryMenu);
            Assert.That(groups.GetChild(1), Is.SameAs(groupRow));
            Assert.That(first.Disabled, Is.False, "Opening must refresh request state even when equipment is unchanged.");
        }
        finally { canvas.Free(); network.Free(); world.Free(); }
    }

    internal sealed class SnapshotViews : IInventoryView, IEquipmentView
    {
        public InventorySnapshot InventorySnapshot { get; private set; }
        public EquipmentSnapshot EquipmentSnapshot { get; private set; }
        public IReadOnlyList<EquipmentSlotDefinition> Definitions { get; }
        private Action<InventorySnapshot>? _cargoChanged;
        private Action<EquipmentSnapshot>? _equipmentChanged;
        event Action<InventorySnapshot>? IInventoryView.Changed { add => _cargoChanged += value; remove => _cargoChanged -= value; }
        event Action<EquipmentSnapshot>? IEquipmentView.Changed { add => _equipmentChanged += value; remove => _equipmentChanged -= value; }

        internal SnapshotViews(IInventoryView inventory, IEquipmentView equipment)
        {
            InventorySnapshot = inventory.InventorySnapshot;
            EquipmentSnapshot = equipment.EquipmentSnapshot;
            Definitions = equipment.Definitions;
        }

        internal void Renew()
        {
            InventorySnapshot = new InventorySnapshot(InventorySnapshot.Revision, Copy(InventorySnapshot.Slots));
            EquipmentSnapshot = new EquipmentSnapshot(EquipmentSnapshot.Revision, Copy(EquipmentSnapshot.Slots),
                new WeaponGroupConfiguration(EquipmentSnapshot.WeaponGroupConfiguration.Bindings));
            _cargoChanged?.Invoke(InventorySnapshot);
            _equipmentChanged?.Invoke(EquipmentSnapshot);
        }

        private static ItemEntity?[] Copy(IReadOnlyList<ItemEntity?> slots)
        {
            var result = new ItemEntity?[slots.Count];
            for (var index = 0; index < result.Length; index++)
                if (slots[index] is { } item) result[index] = new ItemEntity(item.Id, item.ItemDefinition, item.Count);
            return result;
        }
    }

    [Test]
    public void PendingPresentationGatesNavigationWithoutRegisteringWindow()
    {
        using var inventory = new InventoryController();
        using var equipment = new EquipmentController(inventory.ItemStore);
        var canvas = CreateCanvas();
        try
        {
            canvas.BindInventory(inventory, equipment);
            canvas.SetNavigationEnabled(true);
            var policy = new sMPGWM.Scripts.PlayerControllerSystem.PlayerInputPolicy();
            policy.SetSessionActive(true);
            canvas.InventoryPreparationChanged += policy.SetPresentationPreparing;
            var manager = canvas.GetNode<UiWindowManager>("Root/MenuLayer/UiContainer/MenuHost");
            var inspected = false;
            canvas.PrepareInventoryPresentationAsync(CancellationToken.None, () =>
            {
                inspected = true;
                Assert.That(policy.CanControlPlayer, Is.False);
                manager.Activate(UiWindowId.InventoryMenu);
                manager.Activate(UiWindowId.MainMenu);
                Assert.That(manager.HasBlockingWindow, Is.False);
                return Task.CompletedTask;
            }).GetAwaiter().GetResult();
            Assert.That(inspected, Is.True);
            Assert.That(policy.CanControlPlayer, Is.True);
            manager.Activate(UiWindowId.InventoryMenu);
            Assert.That(manager.HasBlockingWindow, Is.True);
        }
        finally { canvas.Free(); }
    }

    [Test]
    public void MissingBindingsPreparationCanRecoverAfterBinding()
    {
        using var inventory = new InventoryController();
        using var equipment = new EquipmentController(inventory.ItemStore);
        var canvas = CreateCanvas();
        try
        {
            Assert.ThrowsAsync<InvalidOperationException>(() => canvas.PrepareInventoryPresentationAsync(CancellationToken.None));
            canvas.BindInventory(inventory, equipment);
            canvas.PrepareInventoryPresentationAsync(CancellationToken.None).GetAwaiter().GetResult();
            canvas.SetNavigationEnabled(true);
            canvas.OpenMenu(UiWindowId.InventoryMenu);
            Assert.That(canvas.GetNode<UiWindowManager>("Root/MenuLayer/UiContainer/MenuHost").HasBlockingWindow, Is.True);
        }
        finally { canvas.Free(); }
    }

    [Test]
    public void CancelledPreparationBeforeConstructionCreatesNoWindow()
    {
        using var inventory = new InventoryController();
        using var equipment = new EquipmentController(inventory.ItemStore);
        var canvas = CreateCanvas();
        try
        {
            canvas.BindInventory(inventory, equipment);
            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();
            Assert.ThrowsAsync<OperationCanceledException>(() => canvas.PrepareInventoryPresentationAsync(cancellation.Token));
            var manager = canvas.GetNode<UiWindowManager>("Root/MenuLayer/UiContainer/MenuHost");
            Assert.That(manager.GetNode<Control>("WindowScroll/WindowRow").GetChildCount(), Is.Zero);
            Assert.That(manager.HasBlockingWindow, Is.False);
        }
        finally { canvas.Free(); }
    }

    [Test]
    public void ReplacingPreparedBindingsDiscardsOldCargoAndUsesNewPresentation()
    {
        using var previousInventory = new InventoryController();
        using var previousEquipment = new EquipmentController(previousInventory.ItemStore);
        using var currentInventory = new InventoryController();
        using var currentEquipment = new EquipmentController(currentInventory.ItemStore);
        Assert.That(previousInventory.ItemStore.CreateItems(previousInventory.ItemContainer, "hydrogen", 25),
            Is.EqualTo(InventoryResult.Success));
        Assert.That(currentInventory.ItemStore.CreateItems(currentInventory.ItemContainer, "hydrogen", 37),
            Is.EqualTo(InventoryResult.Success));
        var canvas = CreateCanvas();
        try
        {
            canvas.BindInventory(previousInventory, previousEquipment);
            canvas.PrepareInventoryPresentationAsync(CancellationToken.None).GetAwaiter().GetResult();
            var row = canvas.GetNode<Control>("Root/MenuLayer/UiContainer/MenuHost/WindowScroll/WindowRow");
            var previous = row.GetChild<InventoryMenu>(0);
            canvas.BindInventory(currentInventory, currentEquipment);
            Assert.That(previous.IsQueuedForDeletion(), Is.True);
            canvas.PrepareInventoryPresentationAsync(CancellationToken.None).GetAwaiter().GetResult();
            var current = row.GetChild<InventoryMenu>(0);
            Assert.That(current, Is.Not.SameAs(previous));
            canvas.SetNavigationEnabled(true);
            canvas.OpenMenu(UiWindowId.InventoryMenu);
            var cells = current.GetNode<InventoryContainer>("%PlayerInventory/%InventoryContainer").Cells;
            var occupied = 0;
            foreach (var cell in cells)
                if (cell.Binding is ItemCellBinding { Entity: { } entity })
                {
                    Assert.That(entity.Count, Is.EqualTo(37));
                    Assert.That(entity.Id, Is.EqualTo(currentInventory.InventorySnapshot.Occupied[0].Entity.Id));
                    occupied++;
                }
            Assert.That(occupied, Is.EqualTo(1));
        }
        finally { canvas.Free(); }
    }

    [Test]
    public void PreparationReconcilesCargoAndEquipmentChangesDuringYieldAndWhileClosed()
    {
        using var inventory = new InventoryController();
        using var equipment = new EquipmentController(inventory.ItemStore);
        Assert.That(inventory.ItemStore.CreateItems(inventory.ItemContainer, "hydrogen", 25), Is.EqualTo(InventoryResult.Success));
        var canvas = CreateCanvas();
        try
        {
            canvas.BindInventory(inventory, equipment);
            var changed = false;
            var row = canvas.GetNode<Control>("Root/MenuLayer/UiContainer/MenuHost/WindowScroll/WindowRow");
            canvas.PrepareInventoryPresentationAsync(CancellationToken.None, () =>
            {
                if (!changed && row.GetChildCount() != 0)
                {
                    var grid = row.GetChild<InventoryMenu>(0).GetNode<ItemGrid>("%PlayerInventory/%InventoryContainer/%ItemGrid");
                    if (grid.Cells.Count != 0 && grid.Cells[0].Binding != null)
                    {
                        changed = true;
                        Assert.That(inventory.ItemStore.CreateItems(inventory.ItemContainer, "hydrogen", 7), Is.EqualTo(InventoryResult.Success));
                        EquipHull(inventory, equipment);
                    }
                }
                return Task.CompletedTask;
            }).GetAwaiter().GetResult();
            Assert.That(changed, Is.True);
            var menu = canvas.GetNode<Control>("Root/MenuLayer/UiContainer/MenuHost/WindowScroll/WindowRow").GetChild<InventoryMenu>(0);
            var cargo = menu.GetNode<InventoryContainer>("%PlayerInventory/%InventoryContainer");
            var ship = menu.GetNode<EquipmentContainer>("%EquipmentSection/%EquipmentContainer");
            Assert.That(((ItemCellBinding)cargo.Cells[0].Binding!).Entity!.Count, Is.EqualTo(32));
            var equipped = 0;
            foreach (var cell in ship.Cells)
                if (cell.Binding is ItemCellBinding { Entity: { } entity })
                {
                    Assert.That(entity.DefinitionId, Is.EqualTo("iron_hull"));
                    equipped++;
                }
            Assert.That(equipped, Is.EqualTo(1));
            var firstCell = cargo.Cells[0];
            var before = firstCell.Binding;
            Assert.That(inventory.ItemStore.CreateItems(inventory.ItemContainer, "hydrogen", 5), Is.EqualTo(InventoryResult.Success));
            Assert.That(firstCell.Binding, Is.SameAs(before), "Prepared closed presentation must not subscribe to cargo changes.");
            canvas.SetNavigationEnabled(true);
            canvas.OpenMenu(UiWindowId.InventoryMenu);
            Assert.That(cargo.Cells[0], Is.SameAs(firstCell));
            Assert.That(((ItemCellBinding)firstCell.Binding!).Entity!.Count, Is.EqualTo(37));
            Assert.That(((ItemCellBinding)firstCell.Binding!).Revision, Is.EqualTo(inventory.Revision));
        }
        finally { canvas.Free(); }
    }

    [TestCase(1)]
    [TestCase(2)]
    [TestCase(4)]
    [TestCase(-1)]
    public void CancellationAtPreparationYieldDiscardsPartialViewAndAllowsFreshAttempt(int cancelAt)
    {
        using var inventory = new InventoryController();
        using var equipment = new EquipmentController(inventory.ItemStore);
        var canvas = CreateCanvas();
        try
        {
            canvas.BindInventory(inventory, equipment);
            using var cancellation = new CancellationTokenSource();
            var yields = 0;
            Assert.ThrowsAsync<OperationCanceledException>(() => canvas.PrepareInventoryPresentationAsync(cancellation.Token, () =>
            {
                if (++yields == cancelAt || cancelAt == -1 && EquipmentIsPrepared(canvas)) cancellation.Cancel();
                return Task.CompletedTask;
            }));
            var manager = canvas.GetNode<UiWindowManager>("Root/MenuLayer/UiContainer/MenuHost");
            Assert.That(manager.GetNode<Control>("WindowScroll/WindowRow").GetChildCount(), Is.Zero);
            Assert.That(manager.HasBlockingWindow, Is.False);
            canvas.PrepareInventoryPresentationAsync(CancellationToken.None).GetAwaiter().GetResult();
            canvas.SetNavigationEnabled(true);
            canvas.OpenMenu(UiWindowId.InventoryMenu);
            Assert.That(manager.HasBlockingWindow, Is.True);
        }
        finally { canvas.Free(); }
    }

    [TestCase(1)]
    [TestCase(2)]
    [TestCase(4)]
    [TestCase(-1)]
    public void PreparationFailureDiscardsPartialViewAndAllowsFreshAttempt(int failAt)
    {
        using var inventory = new InventoryController();
        using var equipment = new EquipmentController(inventory.ItemStore);
        var canvas = CreateCanvas();
        try
        {
            canvas.BindInventory(inventory, equipment);
            var yields = 0;
            Assert.ThrowsAsync<InvalidOperationException>(() => canvas.PrepareInventoryPresentationAsync(CancellationToken.None, () =>
            {
                if (++yields == failAt || failAt == -1 && EquipmentIsPrepared(canvas))
                    throw new InvalidOperationException("Injected preparation failure");
                return Task.CompletedTask;
            }));
            var manager = canvas.GetNode<UiWindowManager>("Root/MenuLayer/UiContainer/MenuHost");
            Assert.That(manager.GetNode<Control>("WindowScroll/WindowRow").GetChildCount(), Is.Zero);
            Assert.That(manager.HasBlockingWindow, Is.False);
            canvas.PrepareInventoryPresentationAsync(CancellationToken.None).GetAwaiter().GetResult();
            canvas.SetNavigationEnabled(true);
            canvas.OpenMenu(UiWindowId.InventoryMenu);
            Assert.That(manager.HasBlockingWindow, Is.True);
        }
        finally { canvas.Free(); }
    }

    [Test]
    public void ReplacingBindingsDuringPreparationCancelsOldWork()
    {
        using var previousInventory = new InventoryController();
        using var previousEquipment = new EquipmentController(previousInventory.ItemStore);
        using var currentInventory = new InventoryController();
        using var currentEquipment = new EquipmentController(currentInventory.ItemStore);
        var canvas = CreateCanvas();
        try
        {
            canvas.BindInventory(previousInventory, previousEquipment);
            var yields = 0;
            Assert.ThrowsAsync<OperationCanceledException>(() => canvas.PrepareInventoryPresentationAsync(CancellationToken.None, () =>
            {
                if (++yields == 2) canvas.BindInventory(currentInventory, currentEquipment);
                return Task.CompletedTask;
            }));
            canvas.PrepareInventoryPresentationAsync(CancellationToken.None).GetAwaiter().GetResult();
            canvas.SetNavigationEnabled(true);
            canvas.OpenMenu(UiWindowId.InventoryMenu);
            var menu = canvas.GetNode<Control>("Root/MenuLayer/UiContainer/MenuHost/WindowScroll/WindowRow").GetChild<InventoryMenu>(0);
            var cells = menu.GetNode<InventoryContainer>("%PlayerInventory/%InventoryContainer").Cells;
            foreach (var cell in cells)
                Assert.That(((ItemCellBinding)cell.Binding!).Entity, Is.Null);
        }
        finally { canvas.Free(); }
    }

    private static bool EquipmentIsPrepared(UiCanvas canvas)
    {
        var row = canvas.GetNode<Control>("Root/MenuLayer/UiContainer/MenuHost/WindowScroll/WindowRow");
        return row.GetChildCount() != 0 && row.GetChild<InventoryMenu>(0)
            .GetNode<EquipmentContainer>("%EquipmentSection/%EquipmentContainer").Cells.Count != 0;
    }

    private static void EquipHull(InventoryController inventory, EquipmentController equipment)
    {
        var temporary = inventory.ItemStore.CreateContainer(1);
        try
        {
            Assert.That(inventory.ItemStore.CreateItems(temporary, "iron_hull", 1), Is.EqualTo(InventoryResult.Success));
            var slot = -1;
            for (var index = 0; index < equipment.Definitions.Count; index++)
                if (equipment.Definitions[index].AcceptedCategory == "hull") slot = index;
            Assert.That(slot, Is.GreaterThanOrEqualTo(0));
            Assert.That(inventory.ItemStore.TransferItem(temporary.Slots[0]!.Value,
                new ItemLocation(temporary.Id, 0), new ItemLocation(equipment.ItemContainer.Id, slot),
                temporary.Revision, equipment.Revision), Is.EqualTo(TransferResult.Success));
        }
        finally { inventory.ItemStore.DestroyContainer(temporary); }
    }

    private static UiCanvas CreateCanvas()
    {
        var canvas = GD.Load<PackedScene>("res://scenes/game/ui_canvas.tscn").Instantiate<UiCanvas>();
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(canvas);
        return canvas;
    }

    [Test]
    public void UnbindingCargoDiscardsClosedInventoryBeforeAnotherOpen()
    {
        using var inventory = new InventoryController();
        using var equipment = new EquipmentController(inventory.ItemStore);
        Assert.That(inventory.ItemStore.CreateItems(inventory.ItemContainer, "hydrogen", 25),
            Is.EqualTo(InventoryResult.Success));
        var canvas = GD.Load<PackedScene>("res://scenes/game/ui_canvas.tscn").Instantiate<UiCanvas>();
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(canvas);
        try
        {
            canvas.BindInventory(inventory, equipment);
            canvas.SetNavigationEnabled(true);
            canvas.OpenMenu(UiWindowId.InventoryMenu);
            var manager = canvas.GetNode<UiWindowManager>("Root/MenuLayer/UiContainer/MenuHost");
            var row = manager.GetNode<Control>("WindowScroll/WindowRow");
            var previous = row.GetChild<InventoryMenu>(0);
            Assert.That(previous.GetNode<InventoryContainer>("%PlayerInventory/%InventoryContainer").Cells.Count,
                Is.InRange(1, inventory.Capacity));
            canvas.CloseMenu(UiWindowId.InventoryMenu);
            canvas.UnbindInventory();
            Assert.That(previous.IsQueuedForDeletion(), Is.True);
            Assert.That(row.GetChildCount(), Is.Zero);
            canvas.OpenMenu(UiWindowId.InventoryMenu);
            var current = row.GetChild<InventoryMenu>(0);
            Assert.That(current, Is.Not.SameAs(previous));
            Assert.That(current.GetNode<ItemGrid>("%PlayerInventory/%InventoryContainer/%ItemGrid").Cells, Is.Empty);
            Assert.That(current.GetNode<EquipmentContainer>("%EquipmentSection/%EquipmentContainer").Cells, Is.Empty);
        }
        finally { canvas.Free(); }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void ClosingAllWindowsDismissesInventoryPopup(bool weapons)
    {
        using var inventory = new InventoryController();
        using var equipment = new EquipmentController(inventory.ItemStore);
        var canvas = GD.Load<PackedScene>("res://scenes/game/ui_canvas.tscn").Instantiate<UiCanvas>();
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(canvas);
        try
        {
            canvas.BindInventory(inventory, equipment);
            canvas.SetNavigationEnabled(true);
            canvas.OpenMenu(UiWindowId.InventoryMenu);
            var manager = canvas.GetNode<UiWindowManager>("Root/MenuLayer/UiContainer/MenuHost");
            var menu = manager.GetNode<Control>("WindowScroll/WindowRow").GetChild<InventoryMenu>(0);
            var view = menu.GetNode<InventoryContainer>("%PlayerInventory/%InventoryContainer");
            if (weapons)
            {
                var tabs = view.GetNode<TabBar>("%CategoryTabs");
                for (var index = 1; index < tabs.TabCount; index++)
                    if (tabs.GetTabMetadata(index).AsString() == "weapons") tabs.CurrentTab = index;
            }
            var popup = weapons
                ? view.GetNode<MenuButton>("FilterToolbar/WeaponFilter").GetPopup()
                : view.GetNode<OptionButton>("FilterToolbar/SortSelector").GetPopup();
            popup.Popup();
            Assert.That(popup.Visible, Is.True);
            manager.CloseAll();
            Assert.That(menu.Visible, Is.False);
            Assert.That(popup.Visible, Is.False, "A retained inventory must not leave a separate popup window open.");
            canvas.OpenMenu(UiWindowId.InventoryMenu);
            Assert.That(popup.Visible, Is.False);
        }
        finally { canvas.Free(); }
    }

    [Test]
    public void ReopeningReusesCellsAndRefreshesCargoWithoutHiddenSubscriptions()
    {
        using var inventory = new InventoryController();
        using var equipment = new EquipmentController(inventory.ItemStore);
        using var transfers = new InventoryEquipmentTransferService(inventory, equipment);
        foreach (var item in GameplayDefinitions.Current.StartingInventories.GetById("development").Items)
            Assert.That(inventory.ItemStore.CreateItems(inventory.ItemContainer, item.ItemId, item.Quantity),
                Is.EqualTo(InventoryResult.Success));
        var canvas = GD.Load<PackedScene>("res://scenes/game/ui_canvas.tscn").Instantiate<UiCanvas>();
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(canvas);
        try
        {
            canvas.BindInventory(inventory, equipment, transfers);
            canvas.SetNavigationEnabled(true);
            var manager = canvas.GetNode<UiWindowManager>("Root/MenuLayer/UiContainer/MenuHost");
            var row = manager.GetNode<Control>("WindowScroll/WindowRow");
            var watch = Stopwatch.StartNew();
            canvas.OpenMenu(UiWindowId.InventoryMenu);
            var firstOpenMs = watch.Elapsed.TotalMilliseconds;
            var menu = row.GetChild<InventoryMenu>(0);
            var view = menu.GetNode<InventoryContainer>("%PlayerInventory/%InventoryContainer");
            Assert.That(view.Cells.Count, Is.InRange(1, inventory.Capacity));
            var firstCell = view.Cells[0];
            var binding = (ItemCellBinding)firstCell.Binding!;
            canvas.SetInventoryEditSession(transfers.OpenEditSession());
            Assert.That(firstCell.DragRequested, Is.Not.Null);

            var reopenedMs = 0d;
            for (var iteration = 0; iteration < 3; iteration++)
            {
                canvas.CloseMenu(UiWindowId.InventoryMenu);
                Assert.That(menu.Visible, Is.False);
                Assert.That(firstCell.DragRequested, Is.Null);
                Assert.That(manager.HasBlockingWindow, Is.False);
                Assert.That(inventory.ItemStore.CreateItems(inventory.ItemContainer, "hydrogen", 1),
                    Is.EqualTo(InventoryResult.Success));
                Assert.That(firstCell.Binding, Is.SameAs(binding), "Closed inventory must not render cargo changes.");
                watch.Restart();
                canvas.OpenMenu(UiWindowId.InventoryMenu);
                reopenedMs += watch.Elapsed.TotalMilliseconds;
                Assert.That(row.GetChild(0), Is.SameAs(menu));
                Assert.That(menu.Visible, Is.True);
                Assert.That(view.Cells[0], Is.SameAs(firstCell));
                binding = (ItemCellBinding)firstCell.Binding!;
                Assert.That(binding.Revision, Is.EqualTo(inventory.Revision));
                Assert.That(view.Cells.Count, Is.InRange(1, inventory.Capacity));
            }
            TestContext.Out.WriteLine($"Inventory opening: first={firstOpenMs:F3}ms; mean reopen={reopenedMs / 3:F3}ms.");
            var closed = 0;
            manager.WindowClosed += _ => closed++;
            menu.GetNode<Button>("%CloseButton").EmitSignal(Button.SignalName.Pressed);
            Assert.That(closed, Is.EqualTo(1), "Reopening must not duplicate close subscriptions.");
            Assert.That(menu.Visible, Is.False);
            canvas.SetNavigationEnabled(false);
            Assert.That(row.GetChildCount(), Is.Zero);
            Assert.That(menu.IsQueuedForDeletion(), Is.True);
        }
        finally { canvas.Free(); }
    }
}
