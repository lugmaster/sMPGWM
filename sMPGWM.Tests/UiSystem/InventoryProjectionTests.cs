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
    [TestCase("modules", "basic_tool_fixture,cloaking_device,heavy_weapon_upgrade,aluminum_hull,steel_alloy_hull,steel_hull,electromagnetic_deflector")]
    [TestCase("runtimes", "psionic_runtime_purge,psionic_runtime_infection")]
    [TestCase("consumable", "salvage_drones,health_kit")]
    [TestCase("crafting", "iron_ore,water,silicon_conductor")]
    [TestCase("upgrades", "pale_cyan_shard,red_stardust")]
    public void InventoryTabsUseAuthoredCategoryMapping(string tabId, string expectedIds)
    {
        using var inventory = new InventoryController();
        foreach (var id in new[] { "mining_laser_mk1", "repairing_laser_mk1", "basic_tool_fixture", "cloaking_device",
                     "heavy_weapon_upgrade", "vulcan_mk1", "psionic_runtime_purge", "psionic_runtime_infection",
                     "aluminum_hull", "steel_alloy_hull", "steel_hull", "electromagnetic_deflector",
                     "salvage_drones", "health_kit", "iron_ore", "water", "silicon_conductor" })
            Assert.That(inventory.ItemStore.CreateItems(inventory.ItemContainer, id, 1), Is.EqualTo(InventoryResult.Success));
        inventory.ItemStore.CreateItems(inventory.ItemContainer, "pale_cyan_shard", 1, "ordinary");
        inventory.ItemStore.CreateItems(inventory.ItemContainer, "red_stardust", 1, "pure");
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

    [Test]
    public void SearchingAndSwitchingTabsKeepsOnlyMatchingItemsAndGenuineEmptyAddresses()
    {
        using var inventory = new InventoryController();
        inventory.ItemStore.CreateItems(inventory.ItemContainer, Engine, 3);
        inventory.ItemStore.CreateItems(inventory.ItemContainer, "impuls_thruster", 7);
        var before = inventory.InventorySnapshot;
        var engineName = GameplayDefinitions.Current.Items.GetById(Engine).DisplayName;
        var state = new InventoryViewState { SearchText = " " + engineName.ToUpperInvariant() + " " };
        var cells = InventoryProjection.Create(before, state);
        Assert.That(cells.Count, Is.EqualTo(InitialCapacity - 7));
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
        inventory.ItemStore.CreateItems(inventory.ItemContainer, "steel_hull", 2);
        var before = inventory.InventorySnapshot;
        var state = new InventoryViewState { SelectedSort = (InventorySort)sort };
        var expected = new ItemEntity[before.Occupied.Count];
        for (var index = 0; index < expected.Length; index++) expected[index] = before.Occupied[index].Entity;
        Array.Sort(expected, (left, right) =>
        {
            var names = StringComparer.OrdinalIgnoreCase.Compare(left.ItemDefinition.DisplayName, right.ItemDefinition.DisplayName);
            if (names != 0) return sort == 0 ? names : -names;
            var definitions = StringComparer.Ordinal.Compare(left.DefinitionId, right.DefinitionId);
            return definitions != 0 ? definitions : left.Id.Value.CompareTo(right.Id.Value);
        });
        var position = 0;
        foreach (var cell in InventoryProjection.Create(before, state))
        {
            if (cell.Entity == null) continue;
            Assert.That(cell.Entity.Id, Is.EqualTo(expected[position++].Id));
        }
        Assert.That(position, Is.EqualTo(expected.Length));
        Assert.That(inventory.InventorySnapshot, Is.SameAs(before));
    }

    [TestCase((int)InventorySort.Type, "ion_thruster,steel_hull,titanium_hull,laser_mk1,laser_mk3,hercules_mk5,iron_ore")]
    [TestCase((int)InventorySort.Tier, "hercules_mk5,laser_mk3,titanium_hull,ion_thruster,laser_mk1,steel_hull,iron_ore")]
    [TestCase((int)InventorySort.TypeAndTier, "ion_thruster,titanium_hull,steel_hull,laser_mk3,laser_mk1,hercules_mk5,iron_ore")]
    public void SortingGroupsByCatalogueTypeAndRanksHigherTiersFirst(int sort, string expected)
    {
        using var inventory = new InventoryController();
        foreach (var id in new[] { "iron_ore", "laser_mk1", "steel_hull", "ion_thruster", "hercules_mk5", "titanium_hull", "laser_mk3" })
            Assert.That(inventory.ItemStore.CreateItems(inventory.ItemContainer, id, 1), Is.EqualTo(InventoryResult.Success));
        var snapshot = inventory.InventorySnapshot;
        var state = new InventoryViewState();
        state.Reconcile(snapshot);
        state.SelectedSort = (InventorySort)sort;
        state.SortRequested = true;
        var cells = InventoryProjection.Create(snapshot, state);
        var ids = expected.Split(',');
        for (var i = 0; i < ids.Length; i++)
        {
            Assert.That(cells[i].Entity!.DefinitionId, Is.EqualTo(ids[i]));
            Assert.That(cells[i].Entity, Is.SameAs(snapshot.Slots[cells[i].Address]));
        }
        Assert.That(cells[ids.Length].Entity, Is.Null);
        Assert.That(inventory.InventorySnapshot, Is.SameAs(snapshot));
    }

    [Test]
    public void WeaponArchetypesStayTogetherAcrossTiersInAllAndWeapons()
    {
        using var inventory = new InventoryController();
        foreach (var id in new[] { "vulcan_mk5", "laser_mk1", "hazardous_rocket_launcher_mk2", "plasma_mk1",
                     "prototype_laser_mk3", "hercules_mk5", "vulcan_mk1", "rocket_launcher_mk2", "laser_mk3" })
            Assert.That(inventory.ItemStore.CreateItems(inventory.ItemContainer, id, 1), Is.EqualTo(InventoryResult.Success));

        var state = new InventoryViewState();
        var weapons = GameplayDefinitions.Current.ItemTabs.GetIndexById("weapons") + 1;
        foreach (var tab in new[] { 0, weapons })
        {
            state.SelectedTab = tab;
            var cells = InventoryProjection.Create(inventory.InventorySnapshot, state);
            string[] expected = ["laser_mk3", "prototype_laser_mk3", "laser_mk1", "vulcan_mk5", "vulcan_mk1",
                "plasma_mk1", "hazardous_rocket_launcher_mk2", "rocket_launcher_mk2", "hercules_mk5"];
            for (var index = 0; index < expected.Length; index++)
                Assert.That(cells[index].Entity?.DefinitionId, Is.EqualTo(expected[index]));
        }
    }

    [Test]
    public void TypeAndTierIsTheDefaultForAllAndForCategoryViews()
    {
        var state = new InventoryViewState();
        Assert.That(state.SelectedSort, Is.EqualTo(InventorySort.TypeAndTier));
        state.SelectedSort = InventorySort.NameDescending;
        state.SelectedTab = 1;
        Assert.That(state.SelectedSort, Is.EqualTo(InventorySort.TypeAndTier));
    }

    [TestCase((int)InventorySort.Type, false)]
    [TestCase((int)InventorySort.TypeAndTier, false)]
    [TestCase((int)InventorySort.Type, true)]
    [TestCase((int)InventorySort.TypeAndTier, true)]
    public void NewMaterialCannotJumpAheadOfOresWhenAluminumOreRunsOut(int sort, bool craftingTab)
    {
        var data = GameplayDefinitions.Current;
        var state = new InventoryViewState { SelectedTab = craftingTab ? data.ItemTabs.GetIndexById("crafting") + 1 : 0 };
        state.SelectedSort = (InventorySort)sort;
        ItemEntity Stack(string id) => new(ItemEntityId.Create(), data.Items.GetById(id), 1);
        ItemEntity?[] slots = [Stack("water"), Stack("iron_ore"), Stack("aluminum_ore"), Stack("copper_ore"), Stack("graphite")];
        void Check(int revision, params string[] expected)
        {
            var cells = InventoryProjection.Create(new InventorySnapshot(revision, slots), state);
            for (var i = 0; i < expected.Length; i++)
            {
                Assert.That(cells[i].Entity?.DefinitionId, Is.EqualTo(expected[i]));
                Assert.That(cells[i].Entity, Is.SameAs(slots[cells[i].Address]));
            }
        }

        Check(1, "aluminum_ore", "copper_ore", "iron_ore", "graphite", "water");
        slots[2] = null;
        Check(2, "copper_ore", "iron_ore", "graphite", "water");
        slots[2] = Stack("aluminum");
        Check(3, "copper_ore", "iron_ore", "aluminum", "graphite", "water");
    }

    [Test]
    public void TierSortRanksIngredientsByQualityEvenWithTheSameDefinition()
    {
        using var inventory = new InventoryController();
        var store = inventory.ItemStore;
        var cargo = inventory.ItemContainer;
        store.CreateItems(cargo, "pale_cyan_shard", 1, "fractured");
        store.CreateItems(cargo, "red_stardust", 1, "pure");
        store.CreateItems(cargo, "pale_cyan_shard", 1, "pristine");
        store.CreateItems(cargo, "red_stardust", 1, "faint");
        var state = new InventoryViewState { SelectedSort = InventorySort.Tier };
        var cells = InventoryProjection.Create(inventory.InventorySnapshot, state);
        Assert.That(cells[0].Entity!.Quality!.Id, Is.EqualTo("pristine"));
        Assert.That(cells[1].Entity!.Quality!.Id, Is.EqualTo("pure"));
        Assert.That(cells[2].Entity!.Quality!.Id, Is.EqualTo("faint"));
        Assert.That(cells[3].Entity!.Quality!.Id, Is.EqualTo("fractured"));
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
        Assert.That(state.AllSort, Is.EqualTo(InventorySort.Custom));
        Assert.That(InventoryProjection.Create(snapshot, state)[0].Entity, Is.Null);
        Assert.That(InventoryProjection.Create(snapshot, state)[12].Entity!.Id, Is.EqualTo(id));
        state.SelectedTab = 1;
        state.SelectedSort = InventorySort.NameDescending;
        InventoryProjection.Create(snapshot, state);
        state.SelectedTab = 0;
        state.SearchText = "missing";
        InventoryProjection.Create(snapshot, state);
        state.SearchText = "";
        Assert.That(InventoryProjection.Create(snapshot, state)[12].Entity!.Id, Is.EqualTo(id));
        Assert.That(state.AllSort, Is.EqualTo(InventorySort.Custom));
        Assert.That(inventory.InventorySnapshot, Is.SameAs(snapshot));
        state.AllSort = InventorySort.NameAscending;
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
            state.CategorySort = (InventorySort)sort;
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
    public void Holes_PackOccupiedCellsThenTrueEmptiesWithoutMutatingStorage()
    {
        using var inventory = new InventoryController();
        ItemFixture.Place(inventory.ItemStore, inventory.ItemContainer, 0, Engine);
        ItemFixture.Place(inventory.ItemStore, inventory.ItemContainer, 3, Engine);
        var lastAddress = inventory.Capacity - 1;
        ItemFixture.Place(inventory.ItemStore, inventory.ItemContainer, lastAddress, Engine);
        var snapshot = inventory.InventorySnapshot;
        var cells = InventoryProjection.Create(snapshot, new InventoryViewState());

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

    [Test]
    public void FillingThenGrowingTheInventoryKeepsEarlierProjectionsAndItemIdentity()
    {
        using var inventory = new InventoryController();
        var state = new InventoryViewState();
        var before = InventoryProjection.Create(inventory.InventorySnapshot, state);
        inventory.ItemStore.CreateItems(inventory.ItemContainer, Engine, InitialCapacity);
        var full = inventory.InventorySnapshot;
        Assert.That(InventoryProjection.Create(full, state).Count, Is.EqualTo(InitialCapacity));
        Assert.That(InventoryProjection.Create(full, new InventoryViewState { SearchText = "missing" }), Is.Empty);
        inventory.ItemStore.CreateItems(inventory.ItemContainer, Engine, 1);
        var cells = InventoryProjection.Create(inventory.InventorySnapshot, state);
        Assert.That(cells.Count, Is.EqualTo(InitialCapacity + GrowthChunk));
        Assert.That(inventory.InventorySnapshot.Occupied.Count, Is.EqualTo(InitialCapacity + 1));
        Assert.That(before.Count, Is.EqualTo(InitialCapacity));
        for (var index = 0; index < before.Count; index++)
        {
            Assert.That(before[index].Address, Is.EqualTo(index));
            Assert.That(before[index].Entity, Is.Null);
            Assert.That(before[index].Revision, Is.Zero);
            Assert.That(cells[index].Entity, Is.SameAs(full.Slots[index]));
        }
        Assert.That(cells[InitialCapacity].Entity, Is.SameAs(inventory.InventorySnapshot.Slots[InitialCapacity]));
        Assert.That(cells, Is.Not.InstanceOf<IList<ItemCellBinding>>());
    }
}
