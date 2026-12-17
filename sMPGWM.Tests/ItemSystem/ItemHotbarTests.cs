using sMPGWM.Scripts.GameplayDataSystem;
using System.Collections;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.ItemSystem.Hotbar;
using sMPGWM.Scripts.UiSystem.Items;
using sMPGWM.Scripts.UtilitySystem;
using sMPGWM.Tests.Support;

namespace sMPGWM.Tests.ItemSystem;

[TestFixture]
[Category("Godot")]
public class ItemHotbarTests
{
    private InventoryController _inventory = null!;
    private EquipmentController _equipment = null!;
    private InventoryEquipmentTransferService _transfers = null!;
    private ItemHotbarState _state = null!;
    private ItemHotbarController _controller = null!;
    private ulong _session;

    [SetUp]
    public void SetUp()
    {
        _inventory = new InventoryController();
        _equipment = new EquipmentController(_inventory.ItemStore);
        _transfers = new InventoryEquipmentTransferService(_inventory, _equipment);
        ItemFixture.Place(_inventory.ItemStore, _equipment.ItemContainer, _equipment.FindSlot("tool_fixture"), "basic_tool_fixture");
        _equipment.SetConsumable("repair_drone", true, _equipment.Revision);
        _equipment.SetConsumable("battery_drones", true, _equipment.Revision);
        _state = new ItemHotbarState(Enumerable.Range(0, 10).Select(index => new ActionHotbarBinding(index.ToString())));
        _controller = new ItemHotbarController(_state, _inventory, _equipment, _transfers);
        _session = _transfers.OpenEditSession();
        _state.SetEditSession(_session);
        ItemFixture.Place(_inventory.ItemStore, _inventory.ItemContainer, 0, "repair_drone", 7);
        ItemFixture.Place(_inventory.ItemStore, _inventory.ItemContainer, 1, "repair_drone", 8);
        ItemFixture.Place(_inventory.ItemStore, _inventory.ItemContainer, 2, "battery_drones", 9);
        ItemFixture.Place(_inventory.ItemStore, _inventory.ItemContainer, 3, "vulcan_mk1");
        ItemFixture.Place(_inventory.ItemStore, _inventory.ItemContainer, 4, "ion_thruster");
    }

    [TearDown]
    public void TearDown()
    {
        _controller.Dispose();
        _state.Dispose();
        _transfers.Dispose();
        _equipment.Dispose();
        _inventory.Dispose();
    }

    [Test]
    public void DisposalRevokesEditingAndDetachesObservers()
    {
        var notifications = 0;
        _controller.Changed += () => notifications++;
        _controller.Dispose();
        _controller.Dispose();
        _controller.Changed += () => notifications++;
        ItemFixture.Place(_inventory.ItemStore, _inventory.ItemContainer, 5, "repair_drone");
        Assert.That(notifications, Is.Zero);
        Assert.That(_controller.Clear(_session, _controller.Revision, 0), Is.EqualTo(HotbarResult.Disposed));
        Assert.That(_controller.Activate(0, _ => Assert.Fail(), _ => Assert.Fail()), Is.EqualTo(HotbarResult.Disposed));
    }

    private HotbarResult Assign(int source, int position = 0) => _controller.Assign(new HotbarAssignmentRequest(
        _session, _state.Revision, position, ItemCellAddress.Inventory(source), _inventory.InventorySnapshot.Slots[source]!.Id,
        _inventory.Revision, _equipment.Revision));

    private TransferResult Equip(int source) => _transfers.Transfer(new TransferRequest(_session, ItemCellAddress.Inventory(source),
        _inventory.InventorySnapshot.Slots[source]!.Id, ItemCellAddress.Equipment("weapon_1"), _equipment.EquipmentSnapshot.Slots[_equipment.FindSlot("weapon_1")]?.Id,
        _inventory.Revision, _equipment.Revision));

    [Test]
    public void SelectedEquipmentAbilitySurvivesSourceRemovalAndUsesReplacement()
    {
        var slot = _equipment.FindSlot("shield_generator");
        ItemFixture.Place(_inventory.ItemStore, _equipment.ItemContainer, slot, "electromagnetic_deflector");
        var source = _equipment.EquipmentSnapshot.Slots[slot]!;
        Assert.That(_controller.Assign(new(_session, _controller.Revision, 0,
            ItemCellAddress.Equipment("shield_generator"), source.Id, _inventory.Revision,
            _equipment.Revision)), Is.EqualTo(HotbarResult.Success));
        var expected = new AbilitySelectionEntry("shieldRecharge", AbilitySourceKind.Equipment, "shield_generator");
        Assert.That(_controller.CaptureAbilitySelection(), Is.EqualTo(new[] { expected }));
        Assert.That(_controller.Resolve(0).Available, Is.True);
        var revision = _controller.Revision;
        ItemFixture.MoveAway(_inventory.ItemStore, _equipment.ItemContainer, slot);
        Assert.That(_controller.Resolve(0).Available, Is.False);
        Assert.That(_controller.Revision, Is.EqualTo(revision));
        Assert.That(_controller.CaptureAbilitySelection(), Is.EqualTo(new[] { expected }));
        ItemFixture.Place(_inventory.ItemStore, _equipment.ItemContainer, slot, "plasma_field_deflector");
        Assert.That(_controller.Resolve(0).Available, Is.True);
        Assert.That(_controller.CaptureAbilitySelection(), Is.EqualTo(new[] { expected }));
        Assert.That(_controller.Clear(_session, _controller.Revision, 0), Is.EqualTo(HotbarResult.Success));
        Assert.That(_controller.CaptureAbilitySelection(), Is.Empty);
    }

    [Test]
    public void MissingWeaponSourceRetainsConfiguredAbilityBinding()
    {
        using var controller = new ItemHotbarController(_inventory, _equipment, _transfers);
        var entries = new HotbarBinding?[ItemHotbarState.PositionCount];
        entries[0] = new EquipmentAbilityHotbarBinding("weapon_1", "shieldRecharge");
        controller.RestoreState(new ItemHotbarSnapshot(0, entries));
        Assert.That(controller.Entries[0], Is.EqualTo(entries[0]));
        ItemFixture.Place(_inventory.ItemStore, _inventory.ItemContainer, 8, "repair_drone");
        Assert.That(controller.Entries[0], Is.EqualTo(entries[0]));
        Assert.That(controller.CaptureAbilitySelection(), Has.Length.EqualTo(1));
        Assert.That(controller.Resolve(0).Available, Is.False);
    }

    [Test]
    public void ConsumableAssignmentAggregatesOnlyMatchingDefinitionAndChangesNoOwnership()
    {
        var inventory = _inventory.InventorySnapshot;
        var equipment = _equipment.EquipmentSnapshot;
        Assert.That(Assign(0), Is.EqualTo(HotbarResult.Success));
        Assert.That(_controller.Resolve(0).Quantity, Is.EqualTo(15L));
        Assert.That(_inventory.InventorySnapshot, Is.SameAs(inventory));
        Assert.That(_equipment.EquipmentSnapshot, Is.SameAs(equipment));
        Assert.That(Assign(1, 1), Is.EqualTo(HotbarResult.Success));
        Assert.That(_state.Entries[0], Is.EqualTo(_state.Entries[1]));
        var snapshot = _state.Entries;
        var revision = _state.Revision;
        Assert.That(_state.Move(_session, revision, 0, 1), Is.EqualTo(HotbarResult.NoChange));
        Assert.That(_state.Entries, Is.SameAs(snapshot));
        Assert.That(_state.Revision, Is.EqualTo(revision));
    }

    [Test]
    public void AggregateRetainsZeroQuantityDefinitionAndSumsMultipleStacks()
    {
        Assign(0);
        ItemFixture.MoveAway(_inventory.ItemStore, _inventory.ItemContainer, 0, 1);
        Assert.That(_controller.Resolve(0), Is.EqualTo(new HotbarAvailability("repair_drone", 0, GameplayDefinitions.Current.Items.GetById("repair_drone").DisplayName, false)));
        Assert.That(_state.Entries[0], Is.TypeOf<ConsumableHotbarBinding>());
        using var inventory = new InventoryController();
        using var equipment = new EquipmentController(inventory.ItemStore);
        using var transfers = new InventoryEquipmentTransferService(inventory, equipment);
        using var state = new ItemHotbarState();
        var session = transfers.OpenEditSession();
        state.SetEditSession(session);
        ItemFixture.Place(inventory.ItemStore, equipment.ItemContainer, equipment.FindSlot("tool_fixture"), "basic_tool_fixture");
        equipment.SetConsumable("battery_drones", true, equipment.Revision);
        var quantity = (long)GameplayDefinitions.Current.Items.GetById("battery_drones").StackLimit * 2;
        inventory.ItemStore.CreateItems(inventory.ItemContainer, "battery_drones", quantity);
        var controller = new ItemHotbarController(state, inventory, equipment, transfers);
        controller.Assign(new HotbarAssignmentRequest(session, 0, 0, ItemCellAddress.Inventory(0), inventory.InventorySnapshot.Slots[0]!.Id, inventory.Revision, equipment.Revision));
        Assert.That(controller.Resolve(0).Quantity, Is.EqualTo(quantity));
    }

    [TestCase(3)]
    [TestCase(4)]
    public void InventoryWeaponsAndUnsupportedCategoriesAreRejected(int address)
    {
        var entries = _state.Entries;
        Assert.That(Assign(address), Is.EqualTo(HotbarResult.IneligibleSource));
        Assert.That(_state.Entries, Is.SameAs(entries));
    }

    [Test]
    public void WeaponSlotLinkTracksReplacementEmptyAndRefill()
    {
        Equip(3);
        var first = _equipment.EquipmentSnapshot.Slots[_equipment.FindSlot("weapon_1")]!;
        Assert.That(_controller.Assign(new HotbarAssignmentRequest(_session, 0, 0, ItemCellAddress.Equipment("weapon_1"), first.Id, _inventory.Revision, _equipment.Revision)), Is.EqualTo(HotbarResult.Success));
        Assert.That(_state.Entries[0], Is.EqualTo(new WeaponHotbarBinding("weapon_1")));
        _transfers.Transfer(new TransferRequest(_session, ItemCellAddress.Equipment("weapon_1"), first.Id,
            ItemCellAddress.Inventory(3), null, _inventory.Revision, _equipment.Revision));
        Assert.That(_controller.Resolve(0).Available, Is.False);
        Assert.That(_controller.Entries[0], Is.Null);
        _inventory.ItemStore.CreateItems(_inventory.ItemContainer, "vulcan_mk1", 1);
        Equip(5);
        Assert.That(_controller.Resolve(0).Available, Is.False);
        Assert.That(_controller.Entries[0], Is.Null);
        Assert.That(_equipment.EquipmentSnapshot.Slots[_equipment.FindSlot("weapon_1")]!.Id, Is.Not.EqualTo(first.Id));
    }

    [Test]
    public void MoveSwapsEntriesClearLeavesEmptyAndUnavailableLinksStillMove()
    {
        Assign(0);
        Assert.That(_state.Move(_session, _state.Revision, 0, 1), Is.EqualTo(HotbarResult.Success));
        Assert.That(_state.Entries[0], Is.EqualTo(new ActionHotbarBinding("1")));
        Assert.That(_state.Entries[1], Is.TypeOf<ConsumableHotbarBinding>());
        _state.Clear(_session, _state.Revision, 0);
        _state.Move(_session, _state.Revision, 1, 0);
        Assert.That(_state.Entries[1], Is.Null);
        _state.Clear(_session, _state.Revision, 0);
        Assert.That(_state.Entries[0], Is.Null);
    }

    [Test]
    public void RejectedEditsAndNoOpsDoNotPublish()
    {
        var changes = 0;
        _state.Changed += () => changes++;
        var entries = _state.Entries;
        Assert.That(_state.Clear(RuntimeIds.Next(), 0, 0), Is.EqualTo(HotbarResult.InvalidSession));
        Assert.That(_state.Clear(_session, 1, 0), Is.EqualTo(HotbarResult.StaleRevision));
        Assert.That(_state.Clear(_session, 0, 20), Is.EqualTo(HotbarResult.InvalidPosition));
        Assert.That(_state.Move(_session, 0, 0, 0), Is.EqualTo(HotbarResult.NoChange));
        Assert.That(_state.Entries, Is.SameAs(entries));
        Assert.That(changes, Is.Zero);
        _state.Clear(_session, 0, 0);
        Assert.That(_state.Clear(_session, 1, 0), Is.EqualTo(HotbarResult.NoChange));
        Assert.That(changes, Is.EqualTo(1));
        _state.SetEditSession(0UL);
        Assert.That(_state.Move(_session, 1, 1, 0), Is.EqualTo(HotbarResult.InvalidSession));
    }

    [Test]
    public void AssignmentRejectsStaleSourceTargetAndSession()
    {
        var entity = _inventory.InventorySnapshot.Slots[0]!;
        Assert.That(_controller.Assign(new HotbarAssignmentRequest(_session, 0, 0, ItemCellAddress.Inventory(0), entity.Id, 0, 0)), Is.EqualTo(HotbarResult.StaleRevision));
        Assert.That(_controller.Assign(new HotbarAssignmentRequest(_session, 0, 0, ItemCellAddress.Inventory(0), ItemEntityId.Create(), _inventory.Revision, 0)), Is.EqualTo(HotbarResult.StaleRevision));
        Assign(0);
        Assert.That(_controller.Assign(new HotbarAssignmentRequest(_session, 0, 1, ItemCellAddress.Inventory(0), entity.Id, _inventory.Revision, 0)), Is.EqualTo(HotbarResult.StaleRevision));
        _transfers.RevokeEditSession();
        Assert.That(Assign(0, 2), Is.EqualTo(HotbarResult.InvalidSession));
    }

    [Test]
    public void EmptyWeaponSlotCannotCreateAnAssignment()
    {
        Assert.That(_controller.Assign(new HotbarAssignmentRequest(_session, 0, 0, ItemCellAddress.Equipment("weapon_1"), ItemEntityId.Create(), _inventory.Revision, _equipment.Revision)), Is.EqualTo(HotbarResult.StaleRevision));
        Assert.That(_state.Revision, Is.Zero);
    }

    [Test]
    public void MergeAndMovesPreserveDefinitionAggregate()
    {
        Assign(0);
        _transfers.Transfer(new TransferRequest(_session, ItemCellAddress.Inventory(0), _inventory.InventorySnapshot.Slots[0]!.Id,
            ItemCellAddress.Inventory(1), _inventory.InventorySnapshot.Slots[1]!.Id, _inventory.Revision, _equipment.Revision));
        Assert.That(_controller.Resolve(0).Quantity, Is.EqualTo(15L));
        _transfers.Transfer(new TransferRequest(_session, ItemCellAddress.Inventory(1), _inventory.InventorySnapshot.Slots[1]!.Id,
            ItemCellAddress.Inventory(7), null, _inventory.Revision, _equipment.Revision));
        Assert.That(_controller.Resolve(0).Quantity, Is.EqualTo(15L));
    }

    [Test]
    public void UnavailableLinksMoveAndClearButCannotActivate()
    {
        Equip(3);
        var weapon = _equipment.EquipmentSnapshot.Slots[_equipment.FindSlot("weapon_1")]!;
        _controller.Assign(new HotbarAssignmentRequest(_session, 0, 0, ItemCellAddress.Equipment("weapon_1"), weapon.Id, _inventory.Revision, _equipment.Revision));
        _transfers.Transfer(new TransferRequest(_session, ItemCellAddress.Equipment("weapon_1"), weapon.Id,
            ItemCellAddress.Inventory(3), null, _inventory.Revision, _equipment.Revision));
        Assert.That(_state.Entries[0], Is.Null);
        Assert.That(_state.Move(_session, _state.Revision, 0, 1), Is.EqualTo(HotbarResult.NoChange));
        var activations = 0;
        Assert.That(_controller.Activate(0, _ => activations++, _ => activations++), Is.EqualTo(HotbarResult.Unavailable));
        Assert.That(activations, Is.Zero);
        Assert.That(_state.Clear(_session, _state.Revision, 0), Is.EqualTo(HotbarResult.NoChange));
    }

    [Test]
    public void ReopeningRevokesOldEditsAndDisposalReleasesState()
    {
        var oldSession = _session;
        _session = _transfers.OpenEditSession();
        _state.SetEditSession(_session);
        Assert.That(_state.Clear(oldSession, 0, 0), Is.EqualTo(HotbarResult.InvalidSession));
        Assert.That(_state.Clear(_session, 0, 0), Is.EqualTo(HotbarResult.Success));
        _state.Dispose();
        Assert.That(_state.Move(_session, 1, 1, 0), Is.EqualTo(HotbarResult.Disposed));
    }

    [Test]
    public void ActivationPreservesOriginalActionIdentityAndEmitsTypedItemRequest()
    {
        _state.Move(_session, 0, 0, 5);
        var activated = "";
        ItemHotbarActivationRequest? request = null;
        _controller.Activate(5, key => activated = key, item => request = item);
        Assert.That(activated, Is.EqualTo("0"));
        Assign(0, 5);
        activated = "";
        _controller.Activate(5, key => activated = key, item => request = item);
        Assert.That(activated, Is.Empty);
        Assert.That(request!.DefinitionId, Is.EqualTo("repair_drone"));
        Assert.That(request.Quantity, Is.EqualTo(15L));
        Assert.That(_inventory.InventorySnapshot.Slots[0]!.Count, Is.EqualTo(7));
    }

    [Test]
    public void PublicationIsolatesFailuresAndRejectsReentrancy()
    {
        var observed = false;
        _state.Changed += () => throw new InvalidOperationException();
        _state.Changed += () =>
        {
            Assert.That(_state.Clear(_session, _state.Revision, 1), Is.EqualTo(HotbarResult.PublicationInProgress));
            observed = true;
        };
        Assert.That(Assign(0), Is.EqualTo(HotbarResult.Success));
        Assert.That(observed, Is.True);
        Assert.That(_state.Entries, Is.AssignableTo<IList>());
        Assert.Throws<NotSupportedException>(() => ((IList<HotbarBinding?>)_state.Entries)[0] = null);
    }

    [Test]
    public void NewCategoriesDefaultToNoHotbarEligibility()
    {
        var drone = GameplayDefinitions.Current.Items.GetById("repair_drone");
        Assert.That(ItemHotbarPolicy.IsConsumable(drone), Is.True);
        Assert.That(ItemHotbarPolicy.IsConsumable(drone with { CategoryId = "extra" }), Is.False);
        var engine = GameplayDefinitions.Current.Items.GetById("ion_thruster");
        Assert.That(ItemHotbarPolicy.IsConsumable(engine with { CategoryId = "drone" }), Is.False);
    }

    [TestCase("disposed", HotbarResult.Disposed)]
    [TestCase("inventoryDisposed", HotbarResult.Disposed)]
    [TestCase("equipmentDisposed", HotbarResult.Disposed)]
    [TestCase("location", HotbarResult.InvalidLocation)]
    [TestCase("equipmentLocation", HotbarResult.InvalidLocation)]
    [TestCase("session", HotbarResult.InvalidSession)]
    [TestCase("revision", HotbarResult.StaleRevision)]
    [TestCase("entity", HotbarResult.StaleRevision)]
    [TestCase("ineligible", HotbarResult.IneligibleSource)]
    public void SourceValidationErrorsArePreservedWithoutMutation(string reason, HotbarResult expected)
    {
        var source = ItemCellAddress.Inventory(0);
        var entity = _inventory.InventorySnapshot.Slots[0]!.Id;
        var revision = _inventory.Revision;
        switch (reason)
        {
            case "disposed": _transfers.Dispose(); break;
            case "inventoryDisposed": _inventory.Dispose(); break;
            case "equipmentDisposed": _equipment.Dispose(); break;
            case "location": source = ItemCellAddress.Inventory(_inventory.Capacity); break;
            case "equipmentLocation": source = ItemCellAddress.Equipment("missing"); break;
            case "session": _transfers.RevokeEditSession(); break;
            case "revision": revision--; break;
            case "entity": entity = ItemEntityId.Create(); break;
            case "ineligible": source = ItemCellAddress.Inventory(4); entity = _inventory.InventorySnapshot.Slots[4]!.Id; break;
        }
        var inventory = _inventory.InventorySnapshot;
        var equipment = _equipment.EquipmentSnapshot;
        var entries = _state.Entries;
        var hotbarRevision = _state.Revision;
        var notifications = 0;
        _inventory.Changed += _ => notifications++;
        _equipment.Changed += _ => notifications++;
        _state.Changed += () => notifications++;
        var request = new HotbarAssignmentRequest(_session, hotbarRevision, 0, source, entity,
            revision, _equipment.Revision);
        Assert.That(_controller.ValidateAssignment(request), Is.EqualTo(expected));
        Assert.That(_controller.Assign(request), Is.EqualTo(expected));
        Assert.That(_inventory.InventorySnapshot, Is.SameAs(inventory));
        Assert.That(_equipment.EquipmentSnapshot, Is.SameAs(equipment));
        Assert.That(_state.Entries, Is.SameAs(entries));
        Assert.That(_state.Revision, Is.EqualTo(hotbarRevision));
        Assert.That(notifications, Is.Zero);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void AssignmentAndMoveValidationAgreeWithNoOpCommits(bool weapon)
    {
        if (weapon) Assert.That(Equip(3), Is.EqualTo(TransferResult.Success));
        var source = weapon ? ItemCellAddress.Equipment("weapon_1") : ItemCellAddress.Inventory(0);
        var entity = weapon ? _equipment.EquipmentSnapshot.Slots[_equipment.FindSlot("weapon_1")]!.Id : _inventory.InventorySnapshot.Slots[0]!.Id;
        HotbarResult AssignLink(int position, bool commit)
        {
            var request = new HotbarAssignmentRequest(_session, _state.Revision, position, source, entity,
                _inventory.Revision, _equipment.Revision);
            return commit ? _controller.Assign(request) : _controller.ValidateAssignment(request);
        }
        var inventory = _inventory.InventorySnapshot;
        var equipment = _equipment.EquipmentSnapshot;
        var notifications = 0;
        _state.Changed += () => notifications++;
        _inventory.Changed += _ => notifications++;
        _equipment.Changed += _ => notifications++;
        var initialEntries = _state.Entries;
        Assert.That(AssignLink(0, false), Is.EqualTo(HotbarResult.Success));
        Assert.That(_state.Entries, Is.SameAs(initialEntries));
        Assert.That(_state.Revision, Is.Zero);
        Assert.That(notifications, Is.Zero);
        Assert.That(AssignLink(0, true), Is.EqualTo(HotbarResult.Success));
        var firstEntries = _state.Entries;
        Assert.That(_state.ValidateMove(_session, _state.Revision, 0, 1), Is.EqualTo(HotbarResult.Success));
        Assert.That(_state.Entries, Is.SameAs(firstEntries));
        Assert.That(_state.Revision, Is.EqualTo(1));
        Assert.That(notifications, Is.EqualTo(1));
        Assert.That(AssignLink(1, true), Is.EqualTo(HotbarResult.Success));
        // A different consumable entity still produces the same definition link.
        if (!weapon) entity = _inventory.InventorySnapshot.Slots[1]!.Id;
        if (!weapon) source = ItemCellAddress.Inventory(1);
        var entries = _state.Entries;
        var revision = _state.Revision;
        notifications = 0;
        Assert.That(AssignLink(0, false), Is.EqualTo(HotbarResult.NoChange));
        Assert.That(AssignLink(0, true), Is.EqualTo(HotbarResult.NoChange));
        Assert.That(_state.ValidateMove(_session, revision, 0, 1), Is.EqualTo(HotbarResult.NoChange));
        Assert.That(_state.Move(_session, revision, 0, 1), Is.EqualTo(HotbarResult.NoChange));
        Assert.That(_state.Entries, Is.SameAs(entries));
        Assert.That(_state.Revision, Is.EqualTo(revision));
        Assert.That(_inventory.InventorySnapshot, Is.SameAs(inventory));
        Assert.That(_equipment.EquipmentSnapshot, Is.SameAs(equipment));
        Assert.That(notifications, Is.Zero);
    }

    [Test]
    public void AssignmentDuringTransferPublicationRejectsWithoutCommitting()
    {
        HotbarResult? validation = null;
        HotbarResult? commit = null;
        var entries = _state.Entries;
        var notifications = 0;
        _state.Changed += () => notifications++;
        _inventory.Changed += _ =>
        {
            var entity = _inventory.InventorySnapshot.Slots[0]!;
            validation = _controller.ValidateAssignment(new HotbarAssignmentRequest(_session, 0, 0, ItemCellAddress.Inventory(0), entity.Id, _inventory.Revision, _equipment.Revision));
            commit = Assign(0);
        };
        Assert.That(Equip(3), Is.EqualTo(TransferResult.Success));
        Assert.That(validation, Is.EqualTo(HotbarResult.PublicationInProgress));
        Assert.That(commit, Is.EqualTo(validation));
        Assert.That(_state.Entries, Is.SameAs(entries));
        Assert.That(_state.Revision, Is.Zero);
        Assert.That(notifications, Is.Zero);
    }
    [Test]
    public void AvailabilityCacheTracksRevisionsWithoutSubscribersAndSharesDuplicateBindings()
    {
        Assign(0);
        Assign(1, 1);
        var first = _controller.Resolve(0);
        Assert.That(_controller.Resolve(0), Is.SameAs(first));
        Assert.That(_controller.Resolve(1), Is.SameAs(first));

        ItemFixture.Place(_inventory.ItemStore, _inventory.ItemContainer, 8, "repair_drone", 2);
        var updated = _controller.Resolve(0);
        Assert.That(updated.Quantity, Is.EqualTo(17));
        Assert.That(updated, Is.Not.SameAs(first));
        Assert.That(_controller.Resolve(1), Is.SameAs(updated));

        _controller.Clear(_session, _controller.Revision, 0);
        Assert.That(_controller.Resolve(0).Available, Is.False);
        Assert.That(_controller.Resolve(1).Quantity, Is.EqualTo(17));
    }

    [Test]
    public void AvailabilityCacheTracksEquipmentOnlyChanges()
    {
        Equip(3);
        var entity = _equipment.EquipmentSnapshot.Slots[_equipment.FindSlot("weapon_1")]!;
        _controller.Assign(new HotbarAssignmentRequest(_session, _controller.Revision, 0,
            ItemCellAddress.Equipment("weapon_1"), entity.Id, _inventory.Revision, _equipment.Revision));
        Assert.That(_controller.Resolve(0).Available, Is.True);
        var inventoryRevision = _inventory.Revision;
        ItemFixture.MoveAway(_inventory.ItemStore, _equipment.ItemContainer, _equipment.FindSlot("weapon_1"));
        Assert.That(_inventory.Revision, Is.EqualTo(inventoryRevision));
        Assert.That(_controller.Resolve(0).Available, Is.False);
        ItemFixture.Place(_inventory.ItemStore, _equipment.ItemContainer, _equipment.FindSlot("weapon_1"), "vulcan_mk1");
        Assert.That(_controller.Resolve(0).Available, Is.False);
        Assert.That(_controller.Entries[0], Is.Null);
    }

    [Test]
    public void ControllerObserverSnapshotSurvivesSubscriptionChangesAndReporterFailures()
    {
        var reported = new List<Exception>();
        var controller = new ItemHotbarController(_state, _inventory, _equipment, _transfers, exception =>
        {
            reported.Add(exception);
            throw new InvalidOperationException("Reporter failed");
        });
        var calls = new List<string>();
        void Later() => calls.Add("later");
        void Existing() => calls.Add("existing");
        void ChangeSubscriptions()
        {
            calls.Add("change");
            controller.Changed -= ChangeSubscriptions;
            controller.Changed -= Existing;
            controller.Changed += Later;
            throw new InvalidOperationException("Observer failed");
        }
        controller.Changed += ChangeSubscriptions;
        controller.Changed += Existing;
        try
        {
            controller.Clear(_session, controller.Revision, 0);
            Assert.That(calls, Is.EqualTo(new[] { "change", "existing" }));
            Assert.That(reported, Has.Count.EqualTo(1));
            Assert.That(reported[0].Message, Is.EqualTo("Observer failed"));
            calls.Clear();
            controller.Clear(_session, controller.Revision, 1);
            Assert.That(calls, Is.EqualTo(new[] { "later" }));
        }
        finally
        {
            controller.Changed -= ChangeSubscriptions;
            controller.Changed -= Existing;
            controller.Changed -= Later;
        }
    }

    [Test]
    public void ControllerChangesFollowAllSourcesAndDetachOnUnbind()
    {
        var changes = 0;
        void Observe() => changes++;
        _controller.Changed += Observe;
        _controller.Clear(_session, _controller.Revision, 0);
        Assert.That(changes, Is.EqualTo(1));
        ItemFixture.Place(_inventory.ItemStore, _inventory.ItemContainer, 8, "repair_drone", 1);
        Assert.That(changes, Is.EqualTo(2));
        ItemFixture.Place(_inventory.ItemStore, _equipment.ItemContainer, _equipment.FindSlot("weapon_1"), "vulcan_mk1");
        Assert.That(changes, Is.EqualTo(3));

        _controller.Changed -= Observe;
        _controller.Clear(_session, _controller.Revision, 1);
        ItemFixture.MoveAway(_inventory.ItemStore, _inventory.ItemContainer, 8);
        ItemFixture.MoveAway(_inventory.ItemStore, _equipment.ItemContainer, _equipment.FindSlot("weapon_1"));
        Assert.That(changes, Is.EqualTo(3));

        _controller.Changed += Observe;
        _controller.Clear(_session, _controller.Revision, 2);
        Assert.That(changes, Is.EqualTo(4));
        _controller.Changed -= Observe;
    }
    [Test]
    public void UnboundControllerRejectsEditsAndActivationUntilRealContainersAreBound()
    {
        using var controller = new ItemHotbarController(_transfers);
        controller.SetEditSession(_session);
        var request = new HotbarAssignmentRequest(_session, controller.Revision, 0,
            ItemCellAddress.Inventory(0), _inventory.InventorySnapshot.Slots[0]!.Id, _inventory.Revision, _equipment.Revision);
        Assert.That(controller.IsBound, Is.False);
        Assert.That(controller.Resolve(0).Available, Is.False);
        Assert.That(controller.ValidateEdit(_session, 0, 0), Is.EqualTo(HotbarResult.InvalidSession));
        Assert.That(controller.ValidateMove(_session, 0, 0, 1), Is.EqualTo(HotbarResult.InvalidSession));
        Assert.That(controller.Move(_session, 0, 0, 1), Is.EqualTo(HotbarResult.InvalidSession));
        Assert.That(controller.Clear(_session, 0, 0), Is.EqualTo(HotbarResult.InvalidSession));
        Assert.That(controller.ValidateAssignment(request), Is.EqualTo(HotbarResult.InvalidSession));
        Assert.That(controller.Assign(request), Is.EqualTo(HotbarResult.InvalidSession));
        Assert.That(controller.Activate(0, _ => Assert.Fail(), _ => Assert.Fail()), Is.EqualTo(HotbarResult.Unavailable));
        Assert.Throws<InvalidOperationException>(controller.InitializeEquipmentAbilities);
        controller.Rebind(_inventory, _equipment);
        Assert.That(controller.IsBound, Is.True);
        Assert.That(controller.Assign(request), Is.EqualTo(HotbarResult.InvalidSession));
        controller.SetEditSession(_session);
        Assert.That(controller.Assign(request), Is.EqualTo(HotbarResult.Success));
        Assert.That(controller.Resolve(0).Quantity, Is.EqualTo(15));
        controller.Dispose();
        controller.Unbind();
        Assert.That(controller.IsBound, Is.False);
        Assert.That(controller.Clear(_session, controller.Revision, 0), Is.EqualTo(HotbarResult.Disposed));
        Assert.Throws<ObjectDisposedException>(() => controller.Rebind(_inventory, _equipment));
    }

    [Test]
    public void UnbindingRetainsAssignmentsRevokesEditsAndDetachesOldContainerEvents()
    {
        Assert.That(Assign(0), Is.EqualTo(HotbarResult.Success));
        var entries = _controller.Entries;
        var revision = _controller.Revision;
        Assert.That(_controller.Resolve(0).Quantity, Is.EqualTo(15));
        var notifications = 0;
        _controller.Changed += () => notifications++;
        _controller.Unbind();
        _controller.Unbind();
        Assert.That(notifications, Is.EqualTo(1));
        Assert.That(_controller.IsBound, Is.False);
        Assert.That(_controller.Entries, Is.SameAs(entries));
        Assert.That(_controller.Revision, Is.EqualTo(revision));
        Assert.That(_controller.Resolve(0).Available, Is.False);
        Assert.That(_controller.Activate(1, _ => Assert.Fail(), _ => Assert.Fail()), Is.EqualTo(HotbarResult.Unavailable));
        _controller.SetEditSession(_session);
        Assert.That(_controller.Clear(_session, revision, 0), Is.EqualTo(HotbarResult.InvalidSession));
        ItemFixture.Place(_inventory.ItemStore, _inventory.ItemContainer, 8, "repair_drone", 1);
        ItemFixture.Place(_inventory.ItemStore, _equipment.ItemContainer, _equipment.FindSlot("weapon_1"), "vulcan_mk1");
        Assert.That(notifications, Is.EqualTo(1));
        using var inventory = new InventoryController();
        using var equipment = new EquipmentController(inventory.ItemStore);
        ItemFixture.Place(inventory.ItemStore, inventory.ItemContainer, 0, "repair_drone", 2);
        _transfers.Rebind(inventory, equipment);
        _controller.Rebind(inventory, equipment);
        Assert.That(_controller.Entries, Is.SameAs(entries));
        Assert.That(_controller.Resolve(0).Quantity, Is.EqualTo(2));
        Assert.That(_controller.Resolve(0).Available, Is.False);
        ItemFixture.Place(inventory.ItemStore, equipment.ItemContainer, equipment.FindSlot("tool_fixture"), "basic_tool_fixture");
        equipment.SetConsumable("repair_drone", true, equipment.Revision);
        Assert.That(_controller.Resolve(0).Available, Is.True);
        var afterRebind = notifications;
        ItemFixture.MoveAway(_inventory.ItemStore, _inventory.ItemContainer, 8);
        ItemFixture.MoveAway(_inventory.ItemStore, _equipment.ItemContainer, _equipment.FindSlot("weapon_1"));
        Assert.That(notifications, Is.EqualTo(afterRebind));
        Assert.That(_controller.Resolve(0).Quantity, Is.EqualTo(2));
        Assert.That(_controller.Clear(_session, revision, 0), Is.EqualTo(HotbarResult.InvalidSession));
    }

    [Test]
    public void WeaponAssignmentSurvivesRebindingToARealShipWithoutThatWeapon()
    {
        Assert.That(Equip(3), Is.EqualTo(TransferResult.Success));
        var weapon = _equipment.EquipmentSnapshot.Slots[_equipment.FindSlot("weapon_1")]!;
        Assert.That(_controller.Assign(new(_session, _controller.Revision, 0, ItemCellAddress.Equipment("weapon_1"),
            weapon.Id, _inventory.Revision, _equipment.Revision)), Is.EqualTo(HotbarResult.Success));
        var binding = _controller.Entries[0];
        using var inventory = new InventoryController();
        using var equipment = new EquipmentController(inventory.ItemStore);
        _controller.Unbind();
        _inventory.ItemStore.EvictReplica(_equipment.ItemContainer);
        Assert.That(_controller.Entries[0], Is.EqualTo(binding));
        _controller.Rebind(inventory, equipment);
        Assert.That(_controller.Entries[0], Is.EqualTo(binding));
        Assert.That(_controller.Resolve(0).Available, Is.False);
        ItemFixture.Place(inventory.ItemStore, equipment.ItemContainer, equipment.FindSlot("weapon_1"), "vulcan_mk1");
        Assert.That(_controller.Entries[0], Is.EqualTo(binding));
        Assert.That(_controller.Resolve(0).Available, Is.True);
    }

    [Test]
    public void RestorationWaitsForRealEquipmentAndPreservesSavedAssignmentsAcrossUnbinding()
    {
        Assert.That(Assign(0), Is.EqualTo(HotbarResult.Success));
        var saved = _controller.CaptureState();
        using var controller = new ItemHotbarController(_transfers);
        Assert.Throws<InvalidOperationException>(() => controller.RestoreState(saved));
        controller.Rebind(_inventory, _equipment);
        controller.RestoreState(saved);
        controller.Unbind();
        controller.Rebind(_inventory, _equipment);
        controller.InitializeEquipmentAbilities();
        Assert.That(controller.Entries, Is.EqualTo(saved.Entries));
        Assert.That(controller.Revision, Is.EqualTo(saved.Revision));
        Assert.That(controller.Resolve(0).Quantity, Is.EqualTo(15));
    }
}

