using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.UiSystem.OverlayMenuSystem.InventoryMenu;
using sMPGWM.Tests.Support;

namespace sMPGWM.Tests.UiSystem;

[TestFixture]
[Category("Godot")]
public class InventoryProjectionTests
{
    private const int InitialCapacity = InventoryController.InitialCapacity;
    private const int GrowthChunk = InventoryController.GrowthChunk;

    [TestCase("tools", "mining_laser_mk1,repairing_laser_mk1")]
    [TestCase("modules", "basic_tool_fixture,cloaking_device,heavy_weapon_upgrade")]
    public void ToolAndModuleTabsUseAuthoredCategoryMapping(string tabId, string expectedIds)
    {
        using var inventory = new InventoryController();
        foreach (var id in new[] { "mining_laser_mk1", "repairing_laser_mk1", "basic_tool_fixture", "cloaking_device", "heavy_weapon_upgrade", "vulcan_mk1" })
            Assert.That(inventory.ItemStore.CreateItems(inventory.ItemContainer, id, 1), Is.EqualTo(InventoryResult.Success));
        var state = new InventoryViewState();
        var tabs = GameplayDefinitions.Current.ItemTabs.All;
        for (var index = 0; index < tabs.Count; index++)
            if (tabs[index].Id == tabId) { state.SelectedTab = index + 1; break; }
        Assert.That(state.SelectedCategoryId, Is.EqualTo(tabId));
        var actual = new List<string>();
        foreach (var cell in InventoryProjection.Create(inventory.InventorySnapshot, state))
            if (cell.Entity is { } item) actual.Add(item.DefinitionId);
        Assert.That(actual, Is.EquivalentTo(expectedIds.Split(',')));
    }

    [Test]
    public void Tabs_FollowLoadedCategoryOrderAndIncludeEmptyCategories()
    {
        var id = "ion_thruster";
        using var inventory = new InventoryController();
        inventory.ItemStore.CreateItems(inventory.ItemContainer, id, 1);
        var state = new InventoryViewState { SelectedTab = 1 };
        Assert.That(InventoryProjection.Create(inventory.InventorySnapshot, state)[0].Entity?.DefinitionId, Is.EqualTo(id));
        state.SelectedTab = 2;
        Assert.That(InventoryProjection.Create(inventory.InventorySnapshot, state).Count, Is.EqualTo(InitialCapacity - 1));
    }

    [TestCase(10, "engine-name", InitialCapacity - 7)]
    [TestCase(InitialCapacity, "missing", 0)]
    [TestCase(0, "missing", InitialCapacity)]
    [TestCase(10, "", InitialCapacity)]
    public void Browsing_PreservesGenuineCapacityAndSourceBindings(int occupied, string search, int expected)
    {
        var resource = "lithium_ore";
        using var inventory = new InventoryController();
        for (var index = 0; index < occupied; index++)
            ItemFixture.Place(inventory.ItemStore, inventory.ItemContainer, index, index < 3 ? Engine : resource);
        var before = inventory.InventorySnapshot;
        var engineName = GameplayDefinitions.Current.Items.GetById(Engine).DisplayName;
        if (search == "engine-name") search = " " + engineName.ToUpperInvariant() + " ";
        var state = new InventoryViewState { SearchText = search };
        var cells = InventoryProjection.Create(before, state);
        Assert.That(cells.Count, Is.EqualTo(expected));
        var emptyAddresses = new List<int>();
        foreach (var cell in cells)
        {
            if (cell.Entity == null) emptyAddresses.Add(cell.Address);
            Assert.That(cell.Entity, Is.SameAs(before.Slots[cell.Address]));
            Assert.That(cell.Revision, Is.EqualTo(before.Revision));
        }
        Assert.That(emptyAddresses, Is.EqualTo(before.EmptyAddresses));
        Assert.That(inventory.InventorySnapshot, Is.SameAs(before));
        var tabs = GameplayDefinitions.Current.ItemTabs.All;
        for (var index = 0; index < tabs.Count; index++)
            if (tabs[index].Id == "crafting") { state.SelectedTab = index + 1; break; }
        Assert.That(state.SelectedCategoryId, Is.EqualTo("crafting"));
        state.SearchText = engineName;
        foreach (var cell in InventoryProjection.Create(before, state)) Assert.That(cell.Entity, Is.Null);
    }

    [TestCase(0)]
    [TestCase(1)]
    public void Sorting_ReversesOnlyNamesAndRetainsDeterministicTies(int sort)
    {
        using var inventory = new InventoryController();
        inventory.ItemStore.CreateItems(inventory.ItemContainer, "ion_thruster", 1);
        inventory.ItemStore.CreateItems(inventory.ItemContainer, "impuls_thruster", 2);
        inventory.ItemStore.CreateItems(inventory.ItemContainer, "iron_hull", 2);
        var before = inventory.InventorySnapshot;
        var state = new InventoryViewState { SelectedSort = sort };
        var expected = new ItemEntity[before.Occupied.Count];
        for (var index = 0; index < expected.Length; index++) expected[index] = before.Occupied[index].Entity;
        Array.Sort(expected, (left, right) =>
        {
            var names = StringComparer.OrdinalIgnoreCase.Compare(left.ItemDefinition.DisplayName, right.ItemDefinition.DisplayName);
            if (names != 0) return sort == 0 ? names : -names;
            var definitions = StringComparer.Ordinal.Compare(left.DefinitionId, right.DefinitionId);
            return definitions != 0 ? definitions : left.Id.Value.CompareTo(right.Id.Value);
        });
        for (var repeat = 0; repeat < 3; repeat++)
        {
            var index = 0;
            foreach (var cell in InventoryProjection.Create(before, state))
            {
                if (cell.Entity == null) continue;
                Assert.That(index, Is.LessThan(expected.Length));
                Assert.That(cell.Entity.Id, Is.EqualTo(expected[index++].Id));
            }
            Assert.That(index, Is.EqualTo(expected.Length));
        }
        Assert.That(inventory.InventorySnapshot, Is.SameAs(before));
    }

    [Test]
    public void ManualLayout_PreservesStorageAndSurvivesFilteringAndExplicitSort()
    {
        using var inventory = new InventoryController();
        ItemFixture.Place(inventory.ItemStore, inventory.ItemContainer, 0, Engine);
        ItemFixture.Place(inventory.ItemStore, inventory.ItemContainer, 3, "impuls_thruster");
        var snapshot = inventory.InventorySnapshot;
        var state = new InventoryViewState();
        var cells = InventoryProjection.Create(snapshot, state);
        var id = cells[0].Entity!.Id;
        state.Place(id, 12);
        Assert.That(state.AllSort, Is.EqualTo(2));
        Assert.That(InventoryProjection.Create(snapshot, state)[0].Entity, Is.Null);
        Assert.That(InventoryProjection.Create(snapshot, state)[12].Entity!.Id, Is.EqualTo(id));
        state.SelectedTab = 1;
        state.SelectedSort = 1;
        InventoryProjection.Create(snapshot, state);
        state.SelectedTab = 0;
        state.SearchText = "missing";
        InventoryProjection.Create(snapshot, state);
        state.SearchText = "";
        Assert.That(InventoryProjection.Create(snapshot, state)[12].Entity!.Id, Is.EqualTo(id));
        Assert.That(state.AllSort, Is.EqualTo(2));
        Assert.That(inventory.InventorySnapshot, Is.SameAs(snapshot));
        state.AllSort = 0;
        state.SortRequested = true;
        cells = InventoryProjection.Create(snapshot, state);
        Assert.That(cells[0].Entity, Is.Not.Null);
        Assert.That(cells[1].Entity, Is.Not.Null);
        Assert.That(cells[12].Entity, Is.Null);
    }

    private static readonly string Engine = "ion_thruster";

    [TestCase(0, "light_weapon,medium_weapon,heavy_weapon")]
    [TestCase(1, "light_weapon")]
    [TestCase(2, "medium_weapon")]
    [TestCase(3, "heavy_weapon")]
    public void Weapons_FilterBySizeInCapacityOrderWithoutChangingStorage(int filter, string expectedCategories)
    {
        using var inventory = new InventoryController();
        inventory.ItemStore.CreateItems(inventory.ItemContainer, "hercules_mk1", 1);
        inventory.ItemStore.CreateItems(inventory.ItemContainer, "plasma_mk1", 1);
        inventory.ItemStore.CreateItems(inventory.ItemContainer, "vulcan_mk1", 1);
        inventory.ItemStore.CreateItems(inventory.ItemContainer, "ion_thruster", 1);
        var before = inventory.InventorySnapshot;
        var state = new InventoryViewState { WeaponFilter = filter, SelectedTab = 1 };
        while (state.SelectedCategoryId != "weapons") state.SelectedTab++;
        var expected = expectedCategories.Split(',');
        for (var sort = 0; sort < 2; sort++)
        {
            state.CategorySort = sort;
            var cells = InventoryProjection.Create(before, state);
            Assert.That(cells.Count, Is.EqualTo(before.EmptyAddresses.Count + expected.Length));
            for (var index = 0; index < expected.Length; index++)
            {
                Assert.That(cells[index].Entity!.ItemDefinition.CategoryId, Is.EqualTo(expected[index]));
                Assert.That(cells[index].Entity, Is.SameAs(before.Slots[cells[index].Address]));
            }
            Assert.That(inventory.InventorySnapshot, Is.SameAs(before));
        }
    }


    [Test]
    public void EmptyInventory_ProjectsConfiguredGenuineAddresses()
    {
        using var inventory = new InventoryController();
        var cells = InventoryProjection.Create(inventory.InventorySnapshot);
        Assert.That(cells.Count, Is.EqualTo(InitialCapacity));
        for (var index = 0; index < cells.Count; index++)
        {
            Assert.That(cells[index].Address, Is.EqualTo(index));
            Assert.That(cells[index].Entity, Is.Null);
            Assert.That(cells[index].Revision, Is.Zero);
        }
    }

    [Test]
    public void Holes_PackOccupiedCellsThenTrueEmptiesWithoutMutatingStorage()
    {
        using var inventory = new InventoryController();
        ItemFixture.Place(inventory.ItemStore, inventory.ItemContainer, 0, Engine);
        ItemFixture.Place(inventory.ItemStore, inventory.ItemContainer, 3, Engine);
        var lastAddress = inventory.Capacity - 1;
        ItemFixture.Place(inventory.ItemStore, inventory.ItemContainer, lastAddress, Engine);
        var snapshot = inventory.InventorySnapshot;
        var cells = InventoryProjection.Create(snapshot);

        Assert.That(cells[0].Address, Is.Zero);
        Assert.That(cells[1].Address, Is.EqualTo(3));
        Assert.That(cells[2].Address, Is.EqualTo(lastAddress));
        Assert.That(cells.Count, Is.EqualTo(snapshot.Capacity));
        for (var index = 0; index < snapshot.EmptyAddresses.Count; index++)
            Assert.That(cells[index + 3].Address, Is.EqualTo(snapshot.EmptyAddresses[index]));
        var addresses = new HashSet<int>();
        foreach (var cell in cells)
        {
            Assert.That(addresses.Add(cell.Address), Is.True);
            Assert.That(cell.Entity, Is.SameAs(snapshot.Slots[cell.Address]));
            Assert.That(cell.Revision, Is.EqualTo(snapshot.Revision));
        }
        Assert.That(inventory.InventorySnapshot, Is.SameAs(snapshot));
        Assert.That(snapshot.Slots[2], Is.Null);
    }

    [TestCase(InitialCapacity, InitialCapacity)]
    [TestCase(InitialCapacity + 1, InitialCapacity + GrowthChunk)]
    [TestCase(InitialCapacity + GrowthChunk, InitialCapacity + GrowthChunk)]
    [TestCase(InitialCapacity + GrowthChunk + 1, InitialCapacity + 2 * GrowthChunk)]
    public void GrowthAndFullInventories_KeepExactCapacityAndIdentity(int count, int capacity)
    {
        using var inventory = new InventoryController();
        var before = InventoryProjection.Create(inventory.InventorySnapshot);
        inventory.ItemStore.CreateItems(inventory.ItemContainer, Engine, count);
        var cells = InventoryProjection.Create(inventory.InventorySnapshot);

        Assert.That(cells.Count, Is.EqualTo(capacity));
        var occupied = 0;
        foreach (var cell in cells)
            if (cell.Entity != null) occupied++;
        Assert.That(occupied, Is.EqualTo(count));
        Assert.That(cells.Count - occupied, Is.EqualTo(capacity - count));
        Assert.That(before.Count, Is.EqualTo(InitialCapacity));
        foreach (var cell in before)
        {
            Assert.That(cell.Entity, Is.Null);
            Assert.That(cell.Revision, Is.Zero);
        }
        for (var index = 0; index < count; index++)
            Assert.That(cells[index].Entity, Is.SameAs(inventory.InventorySnapshot.Slots[index]));
        Assert.Throws<NotSupportedException>(() => ((IList<ItemCellBinding>)cells).Clear());
    }
}
