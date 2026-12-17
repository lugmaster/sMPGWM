using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.UtilitySystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.ItemSystem.Hotbar;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.StatSystem;
using sMPGWM.Scripts.UiSystem.Items;
using sMPGWM.Scripts.UiSystem.OverlayMenuSystem.InventoryMenu;
using sMPGWM.Tests.Support;

namespace sMPGWM.Tests.UiSystem;

[TestFixture]
[Category("Godot")]
public class ItemInteractionControllerTests
{
    private InventoryController _inventory = null!;
    private EquipmentController _equipment = null!;
    private InventoryEquipmentTransferService _transfers = null!;
    private ItemInteractionController _controller = null!;

    [SetUp]
    public void SetUp()
    {
        _inventory = new InventoryController();
        _equipment = new EquipmentController(_inventory.ItemStore);
        _transfers = new InventoryEquipmentTransferService(_inventory, _equipment);
        _controller = new ItemInteractionController(_transfers);
        _controller.SetSession(_transfers.OpenEditSession());
    }

    [TearDown]
    public void TearDown()
    {
        _transfers.Dispose();
        _equipment.Dispose();
        _inventory.Dispose();
    }

    private void Seed(params (string Definition, int Count)[] entries)
    {
        for (var index = 0; index < entries.Length; index++)
            ItemFixture.Place(_inventory.ItemStore, _inventory.ItemContainer, index, entries[index].Definition, entries[index].Count);
    }

    private ItemCellBinding Bag(int address) => new(ItemCellAddress.Inventory(address),
        _inventory.InventorySnapshot.Slots[address], _inventory.Revision);
    private ItemCellBinding Slot(string key) => new(ItemCellAddress.Equipment(key),
        _equipment.EquipmentSnapshot.Slots[_equipment.FindSlot(key)], _equipment.Revision);
    private void Click(ItemCellBinding target, long mapping = 0) =>
        _controller.Click(target, _inventory.Revision, _equipment.Revision, mapping);

    [TestCase(false)]
    [TestCase(true)]
    public void HoverPreviewsFixtureSwapAndMassModifiersWithoutCommitting(bool fromEquipment)
    {
        var ship = GameplayDefinitions.Current.Ships.GetById("fighter");
        using var runtime = new ShipRuntime(ship);
        _equipment.PrepareShipChange = slots => runtime.PrepareEquipmentChange(ship, _equipment, slots, true);
        Seed(("advanced_tool_fixture", 1), ("mining_laser_mk1", 1), ("repairing_laser_mk1", 1), ("basic_tool_fixture", 1));
        Click(Bag(0));
        Click(Slot("tool_fixture"));
        Click(Bag(1));
        Click(Slot("tool_1"));
        Click(Bag(2));
        Click(Slot("tool_2"));
        runtime.SetStatModifiers(new(StatContributionKind.Player, 1), [new(ShipStat.Mass, StatModifierOperation.Increased, 1.2)]);
        var inventory = _inventory.InventorySnapshot;
        var equipment = _equipment.EquipmentSnapshot;
        var target = fromEquipment ? Bag(3) : Slot("tool_fixture");
        Click(fromEquipment ? Slot("tool_fixture") : Bag(3));
        double? projected = null;
        Assert.That(_controller.Validate(target, slots => projected = runtime.PreviewEquipmentMass(ship, _equipment, slots)),
            Is.EqualTo(TransferResult.Success));
        Assert.That(projected, Is.Not.Null);
        Assert.That(ItemDisplayFormatter.FormatMassChange(runtime.ResolvedShipStats.Mass, projected!.Value),
            Is.EqualTo("Mass 523.6 (Medium) → 512.6 (Medium)"));
        Assert.That(_inventory.InventorySnapshot, Is.SameAs(inventory));
        Assert.That(_equipment.EquipmentSnapshot, Is.SameAs(equipment));
        Click(target);
        Assert.That(runtime.ResolvedShipStats.Mass, Is.EqualTo(projected));
        Assert.That(Slot("tool_2").Entity, Is.Not.Null);
    }

    [Test]
    public void HoverSkipsInvalidTargetsCargoMovesAndUnconfirmedShipMass()
    {
        Seed(("ion_thruster", 1));
        Click(Bag(0));
        Assert.That(_controller.Validate(Slot("hull"), _ => Assert.Fail()), Is.EqualTo(TransferResult.IncompatiblePlacement));
        Assert.That(_controller.Validate(Bag(1), _ => Assert.Fail()), Is.EqualTo(TransferResult.Success));
        var ship = GameplayDefinitions.Current.Ships.GetById("fighter");
        using var replica = new ShipRuntime(ship);
        var previews = 0;
        Assert.That(_controller.Validate(Slot("engine"), slots =>
        {
            previews++;
            Assert.That(replica.PreviewEquipmentMass(ship, _equipment, slots), Is.Null);
        }), Is.EqualTo(TransferResult.Success));
        Assert.That(previews, Is.EqualTo(1));
    }

    [Test]
    public void SplitPickupPreservesSourceUntilPlacedAndCreatesDistinctStack()
    {
        Seed(("repair_drone", 7));
        var source = Bag(0);
        var before = _inventory.InventorySnapshot;
        _controller.Click(source, _inventory.Revision, _equipment.Revision, 0, StackGesture.Half(7));
        Assert.That(_controller.Quantity, Is.EqualTo(3));
        Assert.That(_inventory.InventorySnapshot, Is.SameAs(before));
        Assert.That(_controller.Validate(Bag(1)), Is.EqualTo(TransferResult.Success));
        Assert.That(_inventory.InventorySnapshot, Is.SameAs(before));
        Click(Bag(1));
        Assert.That(_inventory.InventorySnapshot.Slots[0]!.Count, Is.EqualTo(4));
        Assert.That(_inventory.InventorySnapshot.Slots[0]!.Id, Is.EqualTo(source.Entity!.Id));
        Assert.That(_inventory.InventorySnapshot.Slots[1]!.Count, Is.EqualTo(3));
        Assert.That(_inventory.InventorySnapshot.Slots[1]!.Id, Is.Not.EqualTo(source.Entity.Id));
        Assert.That(_controller.IsCarrying, Is.False);
    }

    [Test]
    public void CancellingSplitPickupDoesNotMutateSourceOrAllocateAnotherStack()
    {
        Seed(("repair_drone", 7));
        var before = _inventory.InventorySnapshot;
        _controller.Click(Bag(0), _inventory.Revision, _equipment.Revision, 0, 3);
        _controller.Cancel();
        Assert.That(_inventory.InventorySnapshot, Is.SameAs(before));
        Assert.That(_inventory.InventorySnapshot.Occupied.Count, Is.EqualTo(1));
    }

    [Test]
    public void DragRetainsSelectedSplitQuantityAndRejectsPartialFitOrSwap()
    {
        Seed(("repair_drone", 7), ("repair_drone", 8), ("ion_thruster", 1));
        var source = Bag(0);
        _controller.Click(source, _inventory.Revision, _equipment.Revision, 0, 3);
        var token = _controller.BeginDrag(source, _inventory.Revision, _equipment.Revision, 0);
        Assert.That(_controller.Quantity, Is.EqualTo(3));
        Assert.That(_controller.ValidateDrag(token, Bag(1)), Is.EqualTo(TransferResult.CapacityExceeded));
        Assert.That(_controller.ValidateDrag(token, Bag(2)), Is.EqualTo(TransferResult.IncompatiblePlacement));
        Assert.That(_controller.Drop(token, Bag(3)), Is.EqualTo(TransferResult.Success));
        Assert.That(_inventory.InventorySnapshot.Slots[0]!.Count, Is.EqualTo(4));
        Assert.That(_inventory.InventorySnapshot.Slots[1]!.Count, Is.EqualTo(8));
        Assert.That(_inventory.InventorySnapshot.Slots[3]!.Count, Is.EqualTo(3));
    }

    [Test]
    public void NativeDrag_HoverIsReadOnlyAndTokenCommitsOnlyOnce()
    {
        Seed(("ion_thruster", 1));
        var before = _inventory.InventorySnapshot;
        var token = _controller.BeginDrag(Bag(0), _inventory.Revision, _equipment.Revision, 0);
        Assert.That(token, Is.Not.EqualTo(0UL));
        for (var index = 0; index < 3; index++)
        {
            Assert.That(_controller.ValidateDrag(token, Slot("hull")), Is.EqualTo(TransferResult.IncompatiblePlacement));
            Assert.That(_controller.ValidateDrag(token, Slot("engine")), Is.EqualTo(TransferResult.Success));
        }
        Assert.That(_inventory.InventorySnapshot, Is.SameAs(before));
        Assert.That(_controller.Drop(token, Slot("engine")), Is.EqualTo(TransferResult.Success));
        Assert.That(_controller.Drop(token, Bag(1)), Is.Null);
        Assert.That(_inventory.Revision, Is.EqualTo(before.Revision + 1));
        Assert.That(_controller.IsCarrying, Is.False);
    }

    [TestCase("hull", TransferResult.IncompatiblePlacement)]
    [TestCase("engine", TransferResult.Success)]
    public void NativeDrag_AlwaysEndsCarrying(string slot, TransferResult expected)
    {
        Seed(("ion_thruster", 1));
        var token = _controller.BeginDrag(Bag(0), _inventory.Revision, _equipment.Revision, 0);
        Assert.That(_controller.Drop(token, Slot(slot)), Is.EqualTo(expected));
        Assert.That(_controller.IsCarrying, Is.False);
        Assert.That(_inventory.InventorySnapshot.Slots[0] != null, Is.EqualTo(expected != TransferResult.Success));
    }

    [TestCase("cancel")]
    [TestCase("session")]
    [TestCase("mapping")]
    [TestCase("revision")]
    public void NativeDrag_InvalidatedTokensCannotCommit(string reason)
    {
        Seed(("ion_thruster", 1));
        var token = _controller.BeginDrag(Bag(0), _inventory.Revision, _equipment.Revision, 0);
        switch (reason)
        {
            case "cancel": _controller.Cancel(); break;
            case "session": _controller.SetSession(_transfers.OpenEditSession()); break;
            case "mapping": _controller.Refresh(_inventory.Revision, _equipment.Revision, 1); break;
            case "revision": _inventory.ItemStore.CreateItems(_inventory.ItemContainer, "ion_thruster", 1); break;
        }
        var before = _inventory.InventorySnapshot;
        Assert.That(_controller.Drop(token, Slot("engine")), Is.Not.EqualTo(TransferResult.Success));
        Assert.That(_inventory.InventorySnapshot, Is.SameAs(before));
    }

    [Test]
    public void NativeDrag_RejectsForeignAndRevokedTokensAndRevalidatesTarget()
    {
        Seed(("repair_drone", 7), ("repair_drone", 8));
        var token = _controller.BeginDrag(Bag(0), _inventory.Revision, _equipment.Revision, 0);
        Assert.That(_controller.ValidateDrag(RuntimeIds.Next(), Bag(1)), Is.Null);
        Assert.That(_controller.Drop(RuntimeIds.Next(), Bag(1)), Is.Null);
        Assert.That(_controller.Drop(token, Bag(1)), Is.EqualTo(TransferResult.Success));
        Assert.That(_inventory.InventorySnapshot.Slots[0]!.Count, Is.EqualTo(5));
        Assert.That(_inventory.InventorySnapshot.Slots[1]!.Count, Is.EqualTo(10));
        token = _controller.BeginDrag(Bag(0), _inventory.Revision, _equipment.Revision, 0);
        Assert.That(_controller.Drop(token, Bag(2) with { Revision = -1 }), Is.EqualTo(TransferResult.StaleRevision));
        token = _controller.BeginDrag(Bag(0), _inventory.Revision, _equipment.Revision, 0);
        _transfers.RevokeEditSession();
        Assert.That(_controller.ValidateDrag(token, Bag(2)), Is.EqualTo(TransferResult.InvalidSession));
        Assert.That(_controller.IsCarrying, Is.True);
        Assert.That(_controller.Drop(token, Bag(2)), Is.EqualTo(TransferResult.InvalidSession));
        Assert.That(_controller.IsCarrying, Is.False);
    }

    [Test]
    public void PickupValidateAndEquip_PreserveSourceUntilCommit()
    {
        Seed(("ion_thruster", 1));
        var source = Bag(0);
        var before = _inventory.InventorySnapshot;
        Click(source);
        for (var index = 0; index < 3; index++)
            Assert.That(_controller.Validate(Slot("engine")), Is.EqualTo(TransferResult.Success));
        Assert.That(_inventory.InventorySnapshot, Is.SameAs(before));
        Click(Slot("engine"));
        Assert.That(_controller.IsCarrying, Is.False);
        Assert.That(_equipment.EquipmentSnapshot.Slots[0], Is.SameAs(source.Entity));
        Assert.That(_inventory.InventorySnapshot.Slots[0], Is.Null);
        Click(Slot("engine"));
        Click(Bag(10));
        Assert.That(_inventory.InventorySnapshot.Slots[10], Is.SameAs(source.Entity));
    }

    [Test]
    public void EmptyPickupAndSourceClickAndExplicitCancel_DoNotMutate()
    {
        Click(Bag(0));
        Assert.That(_controller.IsCarrying, Is.False);
        Seed(("ion_thruster", 1));
        var before = _inventory.InventorySnapshot;
        Click(Bag(0));
        Click(Bag(0));
        Assert.That(_controller.IsCarrying, Is.False);
        Click(Bag(0));
        _controller.Cancel();
        Assert.That(_controller.IsCarrying, Is.False);
        Assert.That(_inventory.InventorySnapshot, Is.SameAs(before));
    }

    [Test]
    public void InvalidTargetRetainsCarrying_AndNextValidTargetWorks()
    {
        Seed(("ion_thruster", 1));
        var before = _inventory.InventorySnapshot;
        Click(Bag(0));
        Click(Slot("hull"));
        Assert.That(_controller.Feedback, Is.EqualTo(TransferResult.IncompatiblePlacement));
        Assert.That(_controller.IsCarrying, Is.True);
        Assert.That(_inventory.InventorySnapshot, Is.SameAs(before));
        Click(Slot("engine"));
        Assert.That(_controller.IsCarrying, Is.False);
    }

    [TestCase(8, 5, false)]
    [TestCase(2, 0, false)]
    [TestCase(10, 7, true)]
    public void MergeEndsCarryingExceptFullStack(int destinationCount, int remaining, bool carrying)
    {
        Seed(("repair_drone", 7), ("repair_drone", destinationCount));
        var source = Bag(0).Entity!;
        var destination = Bag(1).Entity!;
        Click(Bag(0));
        Click(Bag(1));
        Assert.That(_controller.IsCarrying, Is.EqualTo(carrying));
        Assert.That(_inventory.InventorySnapshot.Slots[0]?.Count ?? 0, Is.EqualTo(remaining));
        Assert.That(_inventory.InventorySnapshot.Slots[1]!.Id, Is.EqualTo(destination.Id));
        if (remaining > 0) Assert.That(_inventory.InventorySnapshot.Slots[0]!.Id, Is.EqualTo(source.Id));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void ChangedRevisionOrMapping_CancelsWithoutPickingUpTarget(bool revision)
    {
        Seed(("ion_thruster", 1), ("ion_thruster", 1));
        Click(Bag(0));
        if (revision) _inventory.ItemStore.CreateItems(_inventory.ItemContainer, "ion_thruster", 1);
        var before = _inventory.InventorySnapshot;
        Click(Bag(1), revision ? 0 : 1);
        Assert.That(_controller.IsCarrying, Is.False);
        Assert.That(_inventory.InventorySnapshot, Is.SameAs(before));
    }

    [Test]
    public void RevokedSessionAndStaleDisplayedTarget_CancelWithoutMutation()
    {
        Seed(("ion_thruster", 1));
        Click(Bag(0));
        _transfers.RevokeEditSession();
        Click(Bag(2));
        Assert.That(_controller.IsCarrying, Is.False);
        _controller.SetSession(_transfers.OpenEditSession());
        Click(Bag(0));
        var stale = Bag(2) with { Revision = -1 };
        Click(stale);
        Assert.That(_controller.IsCarrying, Is.False);
        Assert.That(_inventory.InventorySnapshot.Slots[0], Is.Not.Null);
    }

    [Test]
    public void ReopenSessionAndEquipmentRefresh_ClearPendingSource()
    {
        Seed(("ion_thruster", 1));
        Click(Bag(0));
        _controller.SetSession(_transfers.OpenEditSession());
        Assert.That(_controller.IsCarrying, Is.False);
        Click(Bag(0));
        _controller.Refresh(_inventory.Revision, _equipment.Revision + 1, 0);
        Assert.That(_controller.IsCarrying, Is.False);
        _controller.SetSession(0UL);
        Click(Bag(0));
        Assert.That(_controller.IsCarrying, Is.False);
    }
    [Test]
    public void DraggingOneRuntimeBindsImmediatelyAndWholeModuleChoiceCannotOverwriteAfterSwap()
    {
        Seed(("psionic_amplifier", 1), ("psionic_runtime_infection", 1), ("psionic_runtime_remove_disrupted", 1),
            ("psionic_runtime_delayed_explosion", 1));
        using var hotbar = new ItemHotbarController(_inventory, _equipment, _transfers);
        var session = _transfers.OpenEditSession();
        hotbar.SetEditSession(session);
        _controller.SetSession(session);
        _controller.BindHotbar(hotbar);
        const string slot = "hightech_slot_1";
        ItemCellBinding Runtime(int position) => ItemCellBinding.Runtime(slot, Slot(slot).Entity!, position, _equipment.Revision);
        Click(Bag(0));
        Click(Slot(slot));
        Click(Bag(1));
        Click(Runtime(0));
        Click(Bag(2));
        Click(Runtime(1));
        var token = _controller.BeginDrag(Runtime(1), _inventory.Revision, _equipment.Revision, 0);
        Assert.That(_controller.Drop(token, ItemCellBinding.Hotbar(0, hotbar.Revision)), Is.EqualTo(TransferResult.Success));
        var previous = new EquipmentAbilityHotbarBinding(slot, "removeDisrupted");
        Assert.That(hotbar.Entries[0], Is.EqualTo(previous));
        HotbarAssignmentRequest? choice = null;
        _controller.ChooseAbility = (source, request) =>
        {
            Assert.That(source.AbilityCount, Is.EqualTo(2));
            choice = request;
        };
        token = _controller.BeginDrag(Slot(slot), _inventory.Revision, _equipment.Revision, 0);
        Assert.That(_controller.Drop(token, ItemCellBinding.Hotbar(0, hotbar.Revision)), Is.EqualTo(TransferResult.Pending));
        Assert.That(choice, Is.Not.Null);
        Assert.That(hotbar.Entries[0], Is.EqualTo(previous));
        Click(Runtime(0));
        Click(Bag(3));
        Assert.That(Bag(3).Entity!.DefinitionId, Is.EqualTo("psionic_runtime_infection"));
        Assert.That(Runtime(0).Entity!.DefinitionId, Is.EqualTo("psionic_runtime_delayed_explosion"));
        Assert.That(hotbar.Assign(choice!.Value with { AbilityId = "infection" }), Is.EqualTo(HotbarResult.StaleRevision));
        Assert.That(hotbar.Entries[0], Is.EqualTo(previous));
    }

    [Test]
    public void EquippingATypeAndDraggingItsShortcutLeavesCargoUntouched()
    {
        Seed(("battery_drones", 3));
        using var hotbar = ConfigureHotbar();
        _controller.EquipConsumable = (id, revision, commit) => commit
            ? _equipment.SetConsumable(id, true, revision) : TransferResult.Success;
        var cargo = _inventory.InventorySnapshot;
        Click(Bag(0));
        Assert.That(_controller.Validate(ItemCellBinding.Hotbar(2, hotbar.Revision)), Is.EqualTo(TransferResult.IncompatiblePlacement));
        Click(ItemCellBinding.Consumable("", _equipment.Revision));
        Assert.That(_equipment.EquipmentSnapshot.FreeToolSlots, Is.EqualTo(3));
        Click(ItemCellBinding.Consumable("battery_drones", _equipment.Revision));
        Click(ItemCellBinding.Hotbar(19, hotbar.Revision));
        Assert.That(hotbar.Entries[19], Is.EqualTo(new ConsumableHotbarBinding("battery_drones")));
        Assert.That(_inventory.InventorySnapshot, Is.SameAs(cargo));
    }

    private ItemHotbarState ConfigureHotbar()
    {
        ItemFixture.Place(_inventory.ItemStore, _equipment.ItemContainer, _equipment.FindSlot("tool_fixture"), "basic_tool_fixture");
        _equipment.SetConsumable("repair_drone", true, _equipment.Revision);
        var state = new ItemHotbarState(new HotbarBinding[] { new ActionHotbarBinding("7") });
        var session = _transfers.OpenEditSession();
        state.SetEditSession(session);
        _controller.SetSession(session);
        _controller.BindHotbar(new ItemHotbarController(state, _inventory, _equipment, _transfers));
        return state;
    }

    [TestCase(false)]
    [TestCase(true)]
    public void UnifiedPlacement_AssignsConsumableWithoutMovingItems(bool drag)
    {
        Seed(("repair_drone", 7));
        using var hotbar = ConfigureHotbar();
        var before = _inventory.InventorySnapshot;
        var target = ItemCellBinding.Hotbar(1, hotbar.Revision);
        if (drag)
        {
            var token = _controller.BeginDrag(Bag(0), _inventory.Revision, _equipment.Revision, 0);
            Assert.That(_controller.ValidateDrag(token, target), Is.EqualTo(TransferResult.Success));
            Assert.That(_controller.Drop(token, target), Is.EqualTo(TransferResult.Success));
            Assert.That(_controller.Drop(token, target), Is.Null);
        }
        else { Click(Bag(0)); Click(target); }
        Assert.That(hotbar.Entries[1], Is.EqualTo(new ConsumableHotbarBinding(new("repair_drone"))));
        Assert.That(_inventory.InventorySnapshot, Is.SameAs(before));
        Assert.That(_controller.Mode, Is.EqualTo(ItemInteractionController.PlacementMode.Idle));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void UnifiedPlacement_MovesAndSwapsHotbarActions(bool drag)
    {
        Seed(("repair_drone", 1));
        using var hotbar = ConfigureHotbar();
        Click(Bag(0));
        Click(ItemCellBinding.Hotbar(1, hotbar.Revision));
        var source = ItemCellBinding.Hotbar(0, hotbar.Revision);
        var target = ItemCellBinding.Hotbar(1, hotbar.Revision);
        if (drag)
        {
            var token = _controller.BeginDrag(source, _inventory.Revision, _equipment.Revision, 0);
            Assert.That(_controller.ValidateDrag(token, Bag(2)), Is.EqualTo(TransferResult.IncompatiblePlacement));
            Assert.That(_controller.Drop(token, target), Is.EqualTo(TransferResult.Success));
        }
        else { Click(source); Click(target); }
        Assert.That(hotbar.Entries[0], Is.TypeOf<ConsumableHotbarBinding>());
        Assert.That(hotbar.Entries[1], Is.EqualTo(new ActionHotbarBinding("7")));
        Click(ItemCellBinding.Hotbar(1, hotbar.Revision));
        Click(ItemCellBinding.Hotbar(2, hotbar.Revision));
        Assert.That(hotbar.Entries[1], Is.Null);
        Assert.That(hotbar.Entries[2], Is.EqualTo(new ActionHotbarBinding("7")));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void UnifiedPlacement_RejectsStaleHotbarTargetAndRevokedSession(bool drag)
    {
        Seed(("repair_drone", 3));
        using var hotbar = ConfigureHotbar();
        var target = ItemCellBinding.Hotbar(1, -1);
        if (drag)
        {
            var token = _controller.BeginDrag(Bag(0), _inventory.Revision, _equipment.Revision, 0);
            Assert.That(_controller.Drop(token, target), Is.EqualTo(TransferResult.StaleRevision));
        }
        else { Click(Bag(0)); Click(target); }
        Assert.That(hotbar.Entries[1], Is.Null);
        Assert.That(_controller.IsCarrying, Is.False);
        _controller.SetSession(0UL);
        Click(ItemCellBinding.Hotbar(0, hotbar.Revision));
        Assert.That(_controller.IsCarrying, Is.False);
        Assert.That(_controller.Clear(ItemCellBinding.Hotbar(0, hotbar.Revision)), Is.EqualTo(HotbarResult.InvalidSession));
    }

    [Test]
    public void NativeDrag_NewerBagTargetCannotAuthorizeAnOlderSource()
    {
        Seed(("repair_drone", 3));
        var token = _controller.BeginDrag(Bag(0), _inventory.Revision, _equipment.Revision, 0);
        _inventory.ItemStore.CreateItems(_inventory.ItemContainer, new("repair_drone"), 1);
        var before = _inventory.InventorySnapshot;
        Assert.That(_controller.Drop(token, Bag(1)), Is.EqualTo(TransferResult.StaleRevision));
        Assert.That(_inventory.InventorySnapshot, Is.SameAs(before));
    }

    [TestCase("disposed", TransferResult.Disposed, false)]
    [TestCase("location", TransferResult.InvalidLocation, false)]
    [TestCase("session", TransferResult.InvalidSession, false)]
    [TestCase("revision", TransferResult.StaleRevision, false)]
    [TestCase("ineligible", TransferResult.IncompatiblePlacement, true)]
    public void HotbarSourceRejectionsApplyPickupPolicy(string reason, TransferResult expected, bool retained)
    {
        Seed(("repair_drone", 3), ("ion_thruster", 1));
        using var hotbar = ConfigureHotbar();
        var source = reason == "ineligible" ? Bag(1) : Bag(0);
        if (reason == "location") source = source with { Location = ItemCellAddress.Inventory(_inventory.Capacity) };
        void Invalidate()
        {
            switch (reason)
            {
                case "disposed": _transfers.Dispose(); break;
                case "session": _transfers.RevokeEditSession(); break;
                case "revision": _inventory.ItemStore.CreateItems(_inventory.ItemContainer, new("repair_drone"), 1); break;
            }
        }
        Click(source);
        Invalidate();
        var inventory = _inventory.InventorySnapshot;
        var equipment = _equipment.EquipmentSnapshot;
        var entries = hotbar.Entries;
        var revision = hotbar.Revision;
        var notifications = 0;
        _inventory.Changed += _ => notifications++;
        _equipment.Changed += _ => notifications++;
        hotbar.Changed += () => notifications++;
        var target = ItemCellBinding.Hotbar(1, revision);
        Assert.That(_controller.Validate(target), Is.EqualTo(expected));
        Assert.That(_controller.IsCarrying, Is.EqualTo(retained));

        // Start a fresh click attempt to exercise commit cancellation independently of hover.
        _controller.Cancel();
        _controller.Click(source, source.Revision, _equipment.Revision, 0);
        Click(target);
        Assert.That(_controller.IsCarrying, Is.EqualTo(retained));
        if (retained) Assert.That(_controller.Feedback, Is.EqualTo(expected));

        _controller.Cancel();
        var token = _controller.BeginDrag(source, source.Revision, _equipment.Revision, 0);
        Assert.That(_controller.Drop(token, target), Is.EqualTo(expected));
        Assert.That(_controller.IsCarrying, Is.False);
        Assert.That(_inventory.InventorySnapshot, Is.SameAs(inventory));
        Assert.That(_equipment.EquipmentSnapshot, Is.SameAs(equipment));
        Assert.That(hotbar.Entries, Is.SameAs(entries));
        Assert.That(hotbar.Revision, Is.EqualTo(revision));
        Assert.That(notifications, Is.Zero);
    }

    [TestCase(false, false)]
    [TestCase(false, true)]
    [TestCase(true, false)]
    [TestCase(true, true)]
    public void HotbarNoOpsRetainClickPickupAndEndNativeDrag(bool weapon, bool move)
    {
        Seed(("repair_drone", 3), ("repair_drone", 4), ("vulcan_mk1", 1));
        using var hotbar = ConfigureHotbar();
        if (weapon)
        {
            Click(Bag(2));
            Click(Slot("weapon_1"));
        }
        var itemSource = weapon ? Slot("weapon_1") : Bag(0);
        Click(itemSource);
        Click(ItemCellBinding.Hotbar(1, hotbar.Revision));
        Click(itemSource);
        Click(ItemCellBinding.Hotbar(2, hotbar.Revision));
        var source = move ? ItemCellBinding.Hotbar(1, hotbar.Revision) : weapon ? itemSource : Bag(1);
        var target = ItemCellBinding.Hotbar(2, hotbar.Revision);
        var inventory = _inventory.InventorySnapshot;
        var equipment = _equipment.EquipmentSnapshot;
        var entries = hotbar.Entries;
        var revision = hotbar.Revision;
        var notifications = 0;
        _inventory.Changed += _ => notifications++;
        _equipment.Changed += _ => notifications++;
        hotbar.Changed += () => notifications++;
        Click(source);
        Assert.That(_controller.Validate(source), Is.EqualTo(TransferResult.NoChange));
        Assert.That(_controller.Validate(target), Is.EqualTo(TransferResult.NoChange));
        Click(target);
        Assert.That(_controller.Feedback, Is.EqualTo(TransferResult.NoChange));
        Assert.That(_controller.IsCarrying, Is.True);
        Click(source);
        Assert.That(_controller.IsCarrying, Is.False);
        var token = _controller.BeginDrag(source, _inventory.Revision, _equipment.Revision, 0);
        Assert.That(_controller.ValidateDrag(token, target), Is.EqualTo(TransferResult.NoChange));
        Assert.That(_controller.Drop(token, target), Is.EqualTo(TransferResult.NoChange));
        Assert.That(_controller.IsCarrying, Is.False);
        Assert.That(_inventory.InventorySnapshot, Is.SameAs(inventory));
        Assert.That(_equipment.EquipmentSnapshot, Is.SameAs(equipment));
        Assert.That(hotbar.Entries, Is.SameAs(entries));
        Assert.That(hotbar.Revision, Is.EqualTo(revision));
        Assert.That(notifications, Is.Zero);
    }

}
