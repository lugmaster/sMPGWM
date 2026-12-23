using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Tests.Support;

namespace sMPGWM.Tests.EquipmentSystem;

[TestFixture]
[Category("Godot")]
public class EquipmentTransferTests
{
    private InventoryController _inventoryImpl = null!;
    private EquipmentController _equipmentImpl = null!;
    private InventoryEquipmentTransferService _transfers = null!;
    private ulong _session;

    [SetUp]
    public void SetUp()
    {
        _inventoryImpl = new InventoryController();
        _equipmentImpl = new EquipmentController(_inventoryImpl.ItemStore);
        _transfers = new InventoryEquipmentTransferService(_inventoryImpl, _equipmentImpl);
        _session = _transfers.OpenEditSession();
    }

    [TearDown]
    public void TearDown()
    {
        _transfers.Dispose();
        _equipmentImpl.Dispose();
        _inventoryImpl.Dispose();
    }

    private void Seed(params (int Address, string Definition, int Count)[] entries)
    {
        foreach (var entry in entries)
            ItemFixture.Place(_inventoryImpl.ItemStore, _inventoryImpl.ItemContainer, entry.Address, entry.Definition, entry.Count);
    }

    private TransferRequest Request(ItemCellAddress source, ItemCellAddress destination)
    {
        ItemEntity? At(ItemCellAddress location) => location.InventoryAddress is { } address
            ? _inventoryImpl.InventorySnapshot.Slots[address]
            : _equipmentImpl.EquipmentSnapshot.Slots[_equipmentImpl.FindSlot(location.EquipmentSlotKey!)];
        return new TransferRequest(_session, source, At(source)!.Id, destination, At(destination)?.Id,
            _inventoryImpl.Revision, _equipmentImpl.Revision);
    }

    private TransferResult Move(ItemCellAddress source, ItemCellAddress destination) => _transfers.Transfer(Request(source, destination));

    [Test]
    public void AllCategorySlotCombinations_UseItemKind()
    {
        foreach (var category in GameplayDefinitions.Current.ItemCategories.All)
        foreach (var slot in EquipmentSlotDefinition.Defaults)
        {
            using var inventory = new InventoryController();
            using var equipment = new EquipmentController(inventory.ItemStore);
            using var transfers = new InventoryEquipmentTransferService(inventory, equipment);
            ItemDefinition? definition = null;
            foreach (var candidate in GameplayDefinitions.Current.Items.All)
            {
                if (candidate.CategoryId != category.Id) continue;
                definition = candidate;
                break;
            }
            Assert.That(definition, Is.Not.Null, $"Missing fixture for category {category.Id}");
            inventory.ItemStore.CreateItems(inventory.ItemContainer, definition!.Id, 1);
            var before = inventory.InventorySnapshot;
            var equipmentBefore = equipment.EquipmentSnapshot;
            var entity = before.Slots[0]!;
            var request = new TransferRequest(transfers.OpenEditSession(), ItemCellAddress.Inventory(0), entity.Id,
                ItemCellAddress.Equipment(slot.Key), null, inventory.Revision, equipment.Revision);
            var accepted = slot.Key switch
            {
                "hull" => category.ItemKind is "light_hull" or "medium_hull" or "heavy_hull",
                "weapon_1" => category.ItemKind is "light_weapon" or "medium_weapon",
                "weapon_2" => category.ItemKind == "light_weapon",
                "tool_1" or "tool_2" => false,
                _ => category.ItemKind == slot.AcceptedKind
            };
            Assert.That(transfers.Transfer(request), Is.EqualTo(accepted ? TransferResult.Success : TransferResult.IncompatiblePlacement),
                $"{category.Id} -> {slot.Key}");
            if (accepted)
            {
                Assert.That(equipment.EquipmentSnapshot.Slots[equipment.FindSlot(slot.Key)], Is.SameAs(entity));
                Assert.That(inventory.InventorySnapshot.Slots[0], Is.Null);
            }
            else
            {
                Assert.That(inventory.InventorySnapshot, Is.SameAs(before));
                Assert.That(equipment.EquipmentSnapshot, Is.SameAs(equipmentBefore));
            }
        }
    }

    [Test]
    public void SlotDefinitionsAndSnapshots_AreOrderedAndReadOnly()
    {
        var keys = new string[_equipmentImpl.Definitions.Count];
        for (var index = 0; index < keys.Length; index++) keys[index] = _equipmentImpl.Definitions[index].Key;
        Assert.That(keys, Is.EqualTo(new[]
        {
            "engine", "hull", "shield_generator", "reactor", "battery", "hightech_slot_1", "hightech_slot_2",
            "weapon_1", "weapon_2", "radar_scanner", "tool_fixture", "tool_1", "tool_2"
        }));
        Assert.That(_equipmentImpl.EquipmentSnapshot.Slots, Has.All.Null);
        Assert.Throws<NotSupportedException>(() => ((IList<EquipmentSlotDefinition>)_equipmentImpl.Definitions).Clear());
        Assert.Throws<NotSupportedException>(() => ((IList<ItemEntity?>)_equipmentImpl.EquipmentSnapshot.Slots)[0] = null);
    }

    [TestCase("radar_scanner", "radar_scanner")]
    [TestCase("light_hull", "heavy_hull")]
    [TestCase("hull", "medium_hull")]
    public void SingleComponentsAllowOnlyOneSlot(string first, string second)
    {
        Assert.Throws<ArgumentException>(() => new EquipmentController(new ItemStore(), new[]
        {
            new EquipmentSlotDefinition("first", "First", first),
            new EquipmentSlotDefinition("second", "Second", second)
        }));
    }

    [Test]
    public void EquipmentUsesItemKindIndependentlyOfCategoryIdsAndDisplayNames()
    {
        var categories = ItemTestData.ParseCategories(
            Newtonsoft.Json.Linq.JObject.Parse("""
                {
                  "Version": "6.0",
                  "SchemaVersion": "6.0",
                  "DefaultDropTexturePath": "res://assets/world/item_drops/crate_drop.png",
                  "Categories": [
                    { "Id": "propulsion", "ItemKind": "engine", "DisplayName": "Component", "Description": "Engine category", "TabCategoryId": "modules", "EquipmentCategoryId": "engine" },
                    { "Id": "plating", "ItemKind": "heavy_hull", "DisplayName": "Component", "Description": "Hull category", "TabCategoryId": "defense", "EquipmentCategoryId": "hull" }
                  ]
                }
                """), _ => null!);
        var items = ItemTestData.ParseItems(
            Newtonsoft.Json.Linq.JObject.Parse("""
                {
                  "Version": "6.0",
                  "SchemaVersion": "6.0",
                  "Items": [
                    {
                      "Id": "custom_engine",
                      "Description": "Custom engine",
                      "DisplayName": "Engine",
                      "CategoryId": "propulsion",
                      "Tier": 1,
                      "Mass": 1,
                      "Speed": 300,
                      "AfterBurnerSpeed": 400,
                      "RotationSpeed": 30,
                      "Acceleration": 1.2,
                      "AfterBurnerAcceleration": 1.7,
                      "EnergyConsumption": 16,
                      "AfterBurnerEnergyConsumption": 4
                    },
                    {
                      "Id": "custom_hull",
                      "Description": "Custom hull",
                      "DisplayName": "Hull",
                      "CategoryId": "plating",
                      "Tier": 1,
                      "Mass": 1,
                      "Armor": 1
                    }
                  ]
                }
                """), categories, _ => null!);
        var slot = _equipmentImpl.FindSlot("engine");
        Assert.That(items["custom_engine"].CategoryName, Is.EqualTo(items["custom_hull"].CategoryName));
        Assert.That(items["custom_engine"].CategoryId, Is.EqualTo("propulsion"));
        Assert.That(_equipmentImpl.ItemContainer.Accepts(slot, items["custom_engine"], 1), Is.True);
        Assert.That(_equipmentImpl.ItemContainer.Accepts(slot, items["custom_hull"], 1), Is.False);
        Assert.That(_equipmentImpl.ItemContainer.Accepts(slot, items["custom_engine"], 2), Is.False);
        Assert.That(_equipmentImpl.Definitions, Is.SameAs(EquipmentSlotDefinition.Defaults));
    }

    [Test]
    public void EquipmentSwap_ValidatesReversePlacementAndPreservesIdentity()
    {
        Seed((0, "vulcan_mk1", 1), (1, "vulcan_mk1", 1), (2, "hercules_mk1", 1), (3, "steel_hull", 1));
        Move(ItemCellAddress.Inventory(0), ItemCellAddress.Equipment("weapon_1"));
        Move(ItemCellAddress.Inventory(1), ItemCellAddress.Equipment("weapon_2"));
        Assert.That(Move(ItemCellAddress.Inventory(2), ItemCellAddress.Equipment("weapon_1")), Is.EqualTo(TransferResult.IncompatiblePlacement));
        var first = _equipmentImpl.FindSlot("weapon_1");
        var second = _equipmentImpl.FindSlot("weapon_2");
        var before = _equipmentImpl.EquipmentSnapshot;
        var inventoryBefore = _inventoryImpl.InventorySnapshot;
        Assert.That(Move(ItemCellAddress.Equipment("weapon_1"), ItemCellAddress.Inventory(3)),
            Is.EqualTo(TransferResult.IncompatiblePlacement));
        Assert.That(_equipmentImpl.EquipmentSnapshot, Is.SameAs(before));
        Assert.That(_inventoryImpl.InventorySnapshot, Is.SameAs(inventoryBefore));
        Assert.That(Move(ItemCellAddress.Equipment("weapon_1"), ItemCellAddress.Equipment("weapon_2")),
            Is.EqualTo(TransferResult.Success));
        Assert.That(_equipmentImpl.EquipmentSnapshot.Slots[first], Is.SameAs(before.Slots[second]));
        Assert.That(_equipmentImpl.EquipmentSnapshot.Slots[second], Is.SameAs(before.Slots[first]));
        Assert.That(_equipmentImpl.Revision, Is.EqualTo(before.Revision + 1));
        Assert.That(_inventoryImpl.InventorySnapshot, Is.SameAs(inventoryBefore));
        Assert.That(Move(ItemCellAddress.Equipment("weapon_1"), ItemCellAddress.Inventory(0)), Is.EqualTo(TransferResult.Success));
        Assert.That(_inventoryImpl.InventorySnapshot.Slots[0], Is.SameAs(before.Slots[second]));
        Assert.That(_inventoryImpl.Capacity, Is.EqualTo(InventoryController.InitialCapacity));
    }

    [TestCase(7, 8, 5, 10)]
    [TestCase(2, 8, 0, 10)]
    [TestCase(7, 10, 7, 10)]
    public void Merges_ConserveCountsAndExpectedIdentities(int sourceCount, int destinationCount, int remaining, int total)
    {
        Seed((0, "repair_drone", sourceCount), (1, "repair_drone", destinationCount));
        var before = _inventoryImpl.InventorySnapshot;
        var result = Move(ItemCellAddress.Inventory(0), ItemCellAddress.Inventory(1));
        Assert.That(result, Is.EqualTo(destinationCount == 10 ? TransferResult.NoChange : TransferResult.Success));
        Assert.That(_inventoryImpl.InventorySnapshot.Slots[1]!.Count, Is.EqualTo(total));
        Assert.That(_inventoryImpl.InventorySnapshot.Slots[1]!.Id, Is.EqualTo(before.Slots[1]!.Id));
        Assert.That(_inventoryImpl.InventorySnapshot.Slots[0]?.Count ?? 0, Is.EqualTo(remaining));
        if (remaining > 0) Assert.That(_inventoryImpl.InventorySnapshot.Slots[0]!.Id, Is.EqualTo(before.Slots[0]!.Id));
        var quantity = 0L;
        foreach (var entry in _inventoryImpl.InventorySnapshot.Occupied)
        {
            if (remaining == 0) Assert.That(entry.Entity.Id, Is.Not.EqualTo(before.Slots[0]!.Id));
            quantity += entry.Entity.Count;
        }
        Assert.That(quantity, Is.EqualTo(sourceCount + destinationCount));
        Assert.That(_inventoryImpl.Revision, Is.EqualTo(before.Revision + (destinationCount == 10 ? 0 : 1)));
    }

    [Test]
    public void DifferentDefinitions_SwapAndEmptyDestinationsMoveWithoutGrowing()
    {
        Seed((0, "repair_drone", 7), (1, "lithium_ore", 8));
        var before = _inventoryImpl.InventorySnapshot;
        Assert.That(Move(ItemCellAddress.Inventory(0), ItemCellAddress.Inventory(1)), Is.EqualTo(TransferResult.Success));
        Assert.That(_inventoryImpl.InventorySnapshot.Slots[0], Is.SameAs(before.Slots[1]));
        Assert.That(_inventoryImpl.InventorySnapshot.Slots[1], Is.SameAs(before.Slots[0]));
        var lastAddress = before.Capacity - 1;
        Assert.That(Move(ItemCellAddress.Inventory(1), ItemCellAddress.Inventory(lastAddress)), Is.EqualTo(TransferResult.Success));
        Assert.That(_inventoryImpl.InventorySnapshot.Slots[lastAddress], Is.SameAs(before.Slots[0]));
        var request = Request(ItemCellAddress.Inventory(lastAddress), ItemCellAddress.Inventory(1));
        Assert.That(_transfers.Transfer(request with { Destination = ItemCellAddress.Inventory(before.Capacity) }), Is.EqualTo(TransferResult.InvalidLocation));
        Assert.That(_inventoryImpl.Capacity, Is.EqualTo(before.Capacity));
    }

    [Test]
    public void ValidationAndNoOps_DoNotPublishOrChangeSnapshots()
    {
        Seed((0, "ion_thruster", 1));
        var inventoryBefore = _inventoryImpl.InventorySnapshot;
        var equipmentBefore = _equipmentImpl.EquipmentSnapshot;
        var notifications = 0;
        _inventoryImpl.Changed += _ => notifications++;
        _equipmentImpl.Changed += _ => notifications++;
        var request = Request(ItemCellAddress.Inventory(0), ItemCellAddress.Equipment("engine"));
        Assert.That(_transfers.Validate(request), Is.EqualTo(TransferResult.Success));
        Assert.That(_transfers.Validate(request), Is.EqualTo(TransferResult.Success));
        Assert.That(Move(ItemCellAddress.Inventory(0), ItemCellAddress.Inventory(0)), Is.EqualTo(TransferResult.NoChange));
        Assert.That(_inventoryImpl.InventorySnapshot, Is.SameAs(inventoryBefore));
        Assert.That(_equipmentImpl.EquipmentSnapshot, Is.SameAs(equipmentBefore));
        Assert.That(notifications, Is.Zero);
    }

    [Test]
    public void StaleRequestsAndRevokedSessions_AreRejectedWithoutMutation()
    {
        Seed((0, "ion_thruster", 1));
        var request = Request(ItemCellAddress.Inventory(0), ItemCellAddress.Equipment("engine"));
        Assert.That(_transfers.Transfer(request with { SourceEntity = ItemEntityId.Create() }), Is.EqualTo(TransferResult.StaleEntity));
        Assert.That(_transfers.Transfer(request with { DestinationEntity = ItemEntityId.Create() }), Is.EqualTo(TransferResult.StaleEntity));
        Assert.That(_transfers.Transfer(request with { Source = default }), Is.EqualTo(TransferResult.InvalidLocation));
        Assert.That(_transfers.Transfer(request with { Destination = ItemCellAddress.Equipment("missing") }), Is.EqualTo(TransferResult.InvalidLocation));
        Assert.That(_transfers.Transfer(request with { EquipmentRevision = -1 }), Is.EqualTo(TransferResult.StaleRevision));
        _transfers.RevokeEditSession();
        Assert.That(_transfers.Transfer(request), Is.EqualTo(TransferResult.InvalidSession));
        _session = _transfers.OpenEditSession();
        Assert.That(_transfers.Transfer(request), Is.EqualTo(TransferResult.InvalidSession));
        request = Request(ItemCellAddress.Inventory(0), ItemCellAddress.Equipment("engine"));
        Assert.That(_transfers.Transfer(request), Is.EqualTo(TransferResult.Success));
        var inventoryAfter = _inventoryImpl.InventorySnapshot;
        var equipmentAfter = _equipmentImpl.EquipmentSnapshot;
        Assert.That(_transfers.Transfer(request), Is.EqualTo(TransferResult.StaleRevision));
        Assert.That(_inventoryImpl.InventorySnapshot, Is.SameAs(inventoryAfter));
        Assert.That(_equipmentImpl.EquipmentSnapshot, Is.SameAs(equipmentAfter));
    }

    [Test]
    public void Notifications_ObserveAtomicStateAndBlockAllReentrantMutations()
    {
        Seed((0, "ion_thruster", 1));
        var request = Request(ItemCellAddress.Inventory(0), ItemCellAddress.Equipment("engine"));
        var notifications = 0;
        var inventoryRevision = _inventoryImpl.Revision;
        void Observe()
        {
            notifications++;
            Assert.That(_inventoryImpl.InventorySnapshot.Slots[0], Is.Null);
            Assert.That(_equipmentImpl.EquipmentSnapshot.Slots[0]!.Id, Is.EqualTo(request.SourceEntity));
            Assert.That(_inventoryImpl.Revision, Is.EqualTo(inventoryRevision + 1));
            Assert.That(_equipmentImpl.Revision, Is.EqualTo(1));
            Assert.That(_inventoryImpl.ItemStore.CreateItems(_inventoryImpl.ItemContainer, "ion_thruster", 1), Is.EqualTo(InventoryResult.PublicationInProgress));
            Assert.That(_transfers.Transfer(request), Is.EqualTo(TransferResult.PublicationInProgress));
            using var otherTransferService = new InventoryEquipmentTransferService(_inventoryImpl, _equipmentImpl);
            Assert.That(otherTransferService.Transfer(request), Is.EqualTo(TransferResult.PublicationInProgress));
        }
        Action<InventorySnapshot> inventoryObserver = _ => Observe();
        _inventoryImpl.Changed += inventoryObserver;
        _equipmentImpl.Changed += _ => Observe();
        Assert.That(_transfers.Transfer(request), Is.EqualTo(TransferResult.Success));
        Assert.That(notifications, Is.EqualTo(2));
        _inventoryImpl.Changed -= inventoryObserver;
        Assert.That(_inventoryImpl.ItemStore.CreateItems(_inventoryImpl.ItemContainer, "ion_thruster", 1), Is.EqualTo(InventoryResult.Success));
    }

    [Test]
    public void Replacement_SwapsBothOwnersAndStaleEmptyTargetCannotBeOverwritten()
    {
        Seed((0, "ion_thruster", 1), (1, "ion_thruster", 1));
        Move(ItemCellAddress.Inventory(0), ItemCellAddress.Equipment("engine"));
        var before = _equipmentImpl.EquipmentSnapshot.Slots[0];
        var replacement = _inventoryImpl.InventorySnapshot.Slots[1];
        var stale = Request(ItemCellAddress.Inventory(1), ItemCellAddress.Inventory(0));
        Assert.That(Move(ItemCellAddress.Inventory(1), ItemCellAddress.Equipment("engine")), Is.EqualTo(TransferResult.Success));
        Assert.That(_equipmentImpl.EquipmentSnapshot.Slots[0], Is.SameAs(replacement));
        Assert.That(_inventoryImpl.InventorySnapshot.Slots[1], Is.SameAs(before));
        _inventoryImpl.ItemStore.CreateItems(_inventoryImpl.ItemContainer, "steel_hull", 1);
        var inventoryBefore = _inventoryImpl.InventorySnapshot;
        Assert.That(_transfers.Transfer(stale), Is.EqualTo(TransferResult.StaleRevision));
        Assert.That(_transfers.Transfer(stale with { InventoryRevision = _inventoryImpl.Revision, SourceEntity = before!.Id }),
            Is.EqualTo(TransferResult.StaleEntity));
        Assert.That(_inventoryImpl.InventorySnapshot, Is.SameAs(inventoryBefore));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void SubscriberFailure_PropagatesAfterAtomicCommit(bool equipmentFails)
    {
        Seed((0, "ion_thruster", 1));
        var request = Request(ItemCellAddress.Inventory(0), ItemCellAddress.Equipment("engine"));
        var failure = new InvalidOperationException();
        if (equipmentFails) _equipmentImpl.Changed += _ => throw failure;
        else _inventoryImpl.Changed += _ => throw failure;
        var laterCalled = false;
        _equipmentImpl.Changed += _ => laterCalled = true;

        var thrown = Assert.Throws<InvalidOperationException>(() => _transfers.Transfer(request));
        Assert.That(thrown, Is.SameAs(failure));
        Assert.That(laterCalled, Is.False);
        Assert.That(_inventoryImpl.InventorySnapshot.Slots[0], Is.Null);
        Assert.That(_equipmentImpl.EquipmentSnapshot.Slots[0]!.Id, Is.EqualTo(request.SourceEntity));
        Assert.That(_inventoryImpl.ItemStore.GetLocation(request.SourceEntity),
            Is.EqualTo(new ItemLocation(_equipmentImpl.ItemContainer.Id, 0)));
        Assert.That(_inventoryImpl.ItemStore.Publishing, Is.False);
    }

    [Test]
    public void FullInventory_RejectsIllegalSwapWithoutGrowingOrAutoRouting()
    {
        _inventoryImpl.ItemStore.CreateItems(_inventoryImpl.ItemContainer, "ion_thruster", _inventoryImpl.Capacity);
        Move(ItemCellAddress.Inventory(0), ItemCellAddress.Equipment("engine"));
        _inventoryImpl.ItemStore.CreateItems(_inventoryImpl.ItemContainer, "steel_hull", 1);
        var inventoryBefore = _inventoryImpl.InventorySnapshot;
        var equipmentBefore = _equipmentImpl.EquipmentSnapshot;
        Assert.That(inventoryBefore.EmptyAddresses, Is.Empty);
        Assert.That(Move(ItemCellAddress.Equipment("engine"), ItemCellAddress.Inventory(0)), Is.EqualTo(TransferResult.IncompatiblePlacement));
        Assert.That(_inventoryImpl.InventorySnapshot, Is.SameAs(inventoryBefore));
        Assert.That(_equipmentImpl.EquipmentSnapshot, Is.SameAs(equipmentBefore));
    }

    [TestCase("inventoryImpl")]
    [TestCase("equipmentImpl")]
    [TestCase("coordinator")]
    public void DisposedOwners_RejectTransfersAndNextGameIsIndependent(string owner)
    {
        Seed((0, "ion_thruster", 1));
        var request = Request(ItemCellAddress.Inventory(0), ItemCellAddress.Equipment("engine"));
        if (owner == "inventoryImpl") _inventoryImpl.Dispose();
        if (owner == "equipmentImpl") _equipmentImpl.Dispose();
        if (owner == "coordinator") _transfers.Dispose();
        Assert.That(_transfers.Transfer(request), Is.EqualTo(TransferResult.Disposed));
        using var nextInventory = new InventoryController();
        using var nextEquipment = new EquipmentController(nextInventory.ItemStore);
        using var nextTransfers = new InventoryEquipmentTransferService(nextInventory, nextEquipment);
        nextTransfers.OpenEditSession();
        Assert.That(nextTransfers.Transfer(request), Is.EqualTo(TransferResult.InvalidSession));
        Assert.That(nextInventory.InventorySnapshot.Occupied, Is.Empty);
        Assert.That(nextEquipment.EquipmentSnapshot.Slots, Has.All.Null);
    }
    [Test]
    public void HoverValidation_DoesNotAllocateOrPublishEvenForPartialMerges()
    {
        Seed((0, "repair_drone", 7), (1, "repair_drone", 8));
        var request = Request(ItemCellAddress.Inventory(0), ItemCellAddress.Inventory(1));
        var before = _inventoryImpl.InventorySnapshot;
        var notifications = 0;
        _inventoryImpl.Changed += _ => notifications++;
        for (var index = 0; index < 32; index++) _transfers.Validate(request);
        var allocated = GC.GetAllocatedBytesForCurrentThread();
        var result = TransferResult.NoChange;
        for (var index = 0; index < 256; index++) result = _transfers.Validate(request);
        allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
        Assert.That(result, Is.EqualTo(TransferResult.Success));
        Assert.That(allocated, Is.Zero);
        Assert.That(_inventoryImpl.InventorySnapshot, Is.SameAs(before));
        Assert.That(notifications, Is.Zero);
        Assert.That(_transfers.Transfer(request), Is.EqualTo(TransferResult.Success));
        Assert.That(notifications, Is.EqualTo(1));
    }

}
