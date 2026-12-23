using Godot;
using sMPGWM.Scripts.EconomySystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Scripts.SpaceStationSystem;
using sMPGWM.Scripts.UniverseSystem;
using sMPGWM.Tests.Support;

namespace sMPGWM.Tests.EconomySystem;

public sealed class TraderPopulationTests
{
    [Test]
    public void OneHundredResourcesWithLimitTwentyFiveCreateFourRealStacks()
    {
        var resource = new ResourceItemDefinition("ore", "Ore", "resource", "", true, 25, null!) { BaseValue = 1, Mass = 1 };
        var definitions = new DefinitionSet<ItemDefinition>([resource], "fixture");
        var store = new ItemStore();
        var trader = new TraderState(store, 1, "basic", [0], 100, new CurrencyAccount(1, 1000), 300, 300, definitions);
        try
        {
            var snapshot = trader.Inventory.InventorySnapshot;
            Assert.That(snapshot.Occupied.Count, Is.EqualTo(4));
            var ids = new HashSet<ItemEntityId>();
            foreach (var slot in snapshot.Occupied)
            {
                Assert.That(slot.Entity.Count, Is.EqualTo(25));
                Assert.That(ids.Add(slot.Entity.Id), Is.True);
                Assert.That(store.GetLocation(slot.Entity.Id).ContainerId, Is.EqualTo(trader.Inventory.ItemContainer.Id));
            }
            Assert.That(trader.Stock[0], Is.EqualTo(100));
        }
        finally { trader.Inventory.Dispose(); }
    }

    [Test]
    public void CatalogueIncludesPlanetsAndMoonsOnceButExcludesSunsAndOtherSystems()
    {
        var definitions = GameplayTestData.Load();
        var manifest = Manifest();
        var indices = TraderPopulationService.BuildCatalogue(manifest, 0, definitions.Items);
        var ids = new string[indices.Length];
        for (var i = 0; i < indices.Length; i++) ids[i] = definitions.Items.All[indices[i]].Id;
        Assert.That(ids, Is.EquivalentTo(new[] { "iron_ore", "lithium_ore" }));
        for (var i = 1; i < indices.Length; i++) Assert.That(indices[i], Is.GreaterThan(indices[i - 1]));
        Assert.That(TraderPopulationService.BuildCatalogue(manifest, 42, definitions.Items), Is.Empty);
    }

    [TestCase(UniverseSystemSize.Small, "basic")]
    [TestCase(UniverseSystemSize.Medium, "advanced")]
    [TestCase(UniverseSystemSize.Large, "superior")]
    public void PopulationUsesExplicitSystemSizeAndIndependentStationStock(UniverseSystemSize size, string loadoutId)
    {
        var definitions = GameplayTestData.Load();
        var manifest = Manifest();
        manifest.Systems[0] = manifest.Systems[0] with { Size = size };
        var stationDefinition = definitions.SpaceStations.GetById("trading_station");
        SpaceStationInstance[] stations = [new(1, 0, 1, Vector2.Zero, stationDefinition, 0),
            new(2, 0, 1, Vector2.Zero, stationDefinition, 0)];
        long nextAccount = 0;
        var traders = TraderPopulationService.Populate(new ItemStore(), manifest, stations, definitions,
            balance => new CurrencyAccount(++nextAccount, balance), 123);
        var loadout = definitions.StationLoadouts.GetById(loadoutId);
        Assert.Multiple(() =>
        {
            Assert.That(traders[0].LoadoutId, Is.EqualTo(loadoutId));
            Assert.That(traders[0].Account.Balance, Is.EqualTo(loadout.StartingCurrency));
            Assert.That(traders[0].NextReplenishmentTick, Is.EqualTo(123 + loadout.ReplenishmentIntervalTicks));
            Assert.That(traders[0].Catalogue, Is.EqualTo(traders[1].Catalogue));
            Assert.That(traders[0].Account, Is.Not.SameAs(traders[1].Account));
            Assert.That(traders[0].Stock, Is.Not.SameAs(traders[1].Stock));
            Assert.That(traders[0].Stock, Has.All.EqualTo(loadout.RestockTargetPerItem));
        });
    }

    [Test]
    [Category("Godot")]
    public void RestoredTraderCanSellToRestoredPlayerAndReplenishStock()
    {
        using var source = new TestWorldContext(new StartLoadout());
        TestSessionContext.InstallStations(source.GameWorld);
        source.GameWorld.EnrollPlayer(1, "local-host");
        source.GameWorld.ApproveSpawn(1, new("fighter"));
        using var restored = new TestWorldContext();
        var world = restored.GameWorld;
        _ = world.Trading;
        world.RestoreState(source.GameWorld.CaptureState(0, 0));

        var player = world.Players[1];
        var account = player.Account!;
        var cargo = player.InventoryController!.ItemContainer;
        Assert.That(world.Traders, Is.Not.Empty);
        foreach (var trader in world.Traders.Values)
        {
            Assert.That(trader.Inventory.ItemStore, Is.SameAs(world.ItemStore));
            var item = trader.Inventory.InventorySnapshot.Occupied[0].Entity;
            var resource = GameplayDefinitions.Current.Items.GetIndexById(item.DefinitionId);
            var offer = trader.FindResource(resource);
            Assert.That(world.Trading.Execute(account, cargo, trader, resource, item.Id, 1, true,
                account.Revision, cargo.Revision, trader.Revision), Is.EqualTo(TradeResult.Success));
            Assert.That(trader.Stock[offer], Is.EqualTo(trader.RestockTarget - 1));
            Assert.That(world.Trading.Replenish(trader, trader.NextReplenishmentTick), Is.True);
            Assert.That(trader.Stock[offer], Is.EqualTo(trader.RestockTarget));
        }
    }

    [Test]
    [Category("Godot")]
    public void GasPlanetTraderSellsAndReplenishesMixedGasesFromBundledResources()
    {
        var definitions = GameplayDefinitions.Current;
        var preset = UniversePreset.LoadDefault();
        var gas = Array.FindIndex(preset.Celestials, body => body.GameType == "gas");
        Assert.That(gas, Is.GreaterThanOrEqualTo(0));
        var manifest = new UniverseManifest(preset.Seed, preset.Identity, Vector2.One * 10000, Vector2.Zero, 1,
            [Body(1, 0, UniverseBodyRole.Planet, gas)], [new(0, 0, Vector2.Zero, 1000, UniverseSystemSize.Small)],
            preset.Celestials) { Resources = preset.Resources };
        var station = new SpaceStationInstance(1, definitions.SpaceStations.GetIndexById("trading_station"), 1,
            Vector2.Zero, definitions.SpaceStations.GetById("trading_station"), 0);
        var store = new ItemStore();
        var trader = TraderPopulationService.Populate(store, manifest, [station], definitions,
            balance => new CurrencyAccount(1, balance), 0)[0];
        using var inventory = trader.Inventory;
        var resource = definitions.Items.GetIndexById("mixed_gases");
        var offer = trader.FindResource(resource);
        Assert.That(offer, Is.GreaterThanOrEqualTo(0));
        Assert.That(trader.Stock[offer], Is.EqualTo(trader.RestockTarget));

        var source = default(ItemEntityId);
        foreach (var entry in inventory.InventorySnapshot.Occupied)
            if (entry.Entity.DefinitionId == "mixed_gases") { source = entry.Entity.Id; break; }
        var trading = new TradingService(store, definitions.TradingPolicy);
        var player = new CurrencyAccount(2, 1000);
        var cargo = store.CreateContainer(1);
        Assert.That(trading.Execute(player, cargo, trader, resource, source, 1, true,
            player.Revision, cargo.Revision, trader.Revision), Is.EqualTo(TradeResult.Success));
        Assert.That(cargo.Entities[0]!.DefinitionId, Is.EqualTo("mixed_gases"));
        Assert.That(trader.Stock[offer], Is.EqualTo(trader.RestockTarget - 1));
        Assert.That(trading.Replenish(trader, trader.NextReplenishmentTick), Is.True);
        Assert.That(trader.Stock[offer], Is.EqualTo(trader.RestockTarget));
    }

    [Test]
    public void ResourceMappingToEquipmentFailsRatherThanCreatingAnOffer()
    {
        var definitions = GameplayTestData.Load();
        var manifest = Manifest();
        var resources = CelestialResourceCatalogue.Parse("Version: \"6.0\"\nSchemaVersion: \"6.0\"\nCelestials:\n- GameType: planet\n  Resources: [ion_thruster]",
            manifest.Celestials, new Dictionary<string, string> { ["ion_thruster"] = "Engine" });
        Assert.Throws<ArgumentException>(() => TraderPopulationService.BuildCatalogue(
            manifest with { Resources = resources }, 0, definitions.Items));
    }

    [Test]
    public void CraftingStationsDoNotReceiveTraderStockOrAccounts()
    {
        var definitions = GameplayTestData.Load();
        var stations = new SpaceStationInstance[definitions.SpaceStations.All.Count];
        for (var i = 0; i < stations.Length; i++)
            stations[i] = new SpaceStationInstance(i + 1, i, 1, Vector2.Zero, definitions.SpaceStations.All[i], 0);
        long accounts = 0;
        var traders = TraderPopulationService.Populate(new ItemStore(), Manifest(), stations, definitions,
            balance => new CurrencyAccount(++accounts, balance), 0);
        try
        {
            Assert.That(traders, Has.Length.EqualTo(1));
            Assert.That(accounts, Is.EqualTo(1));
            Assert.That(stations[(int)traders[0].StationId - 1].Definition.Id, Is.EqualTo("trading_station"));
        }
        finally
        {
            foreach (var trader in traders) trader.Inventory.Dispose();
        }
    }

    private static UniverseManifest Manifest()
    {
        UniverseCelestialDefinition[] celestials = [Definition("planet"), Definition("moon"), Definition("sun"), Definition("foreign")];
        var resources = CelestialResourceCatalogue.Parse("""
            Version: "6.0"
            SchemaVersion: "6.0"
            Celestials:
              - GameType: planet
                Resources: [iron_ore]
              - GameType: moon
                Resources: [iron_ore, lithium_ore]
              - GameType: sun
                Resources: [sun_only]
              - GameType: foreign
                Resources: [foreign_only]
            """, celestials, new Dictionary<string, string>
            {
                ["iron_ore"] = "Iron", ["lithium_ore"] = "Lithium", ["sun_only"] = "Sun", ["foreign_only"] = "Foreign"
            });
        UniverseBody[] bodies = [Body(0, 0, UniverseBodyRole.Sun, 2), Body(1, 0, UniverseBodyRole.Planet, 0),
            Body(2, 0, UniverseBodyRole.Moon, 1), Body(3, 1, UniverseBodyRole.Planet, 3)];
        return new(1, "fixture", Vector2.One * 10000, Vector2.Zero, 1, bodies,
            [new(0, 0, Vector2.Zero, 1000, UniverseSystemSize.Small)], celestials) { Resources = resources, Size = "large" };
    }

    private static UniverseBody Body(int id, int system, UniverseBodyRole role, int celestial) =>
        new(id, -1, system, role, Vector2.Zero, 100, celestial, 1, 0, 0, Vector2.One, false);

    private static UniverseCelestialDefinition Definition(string gameType) =>
        new(gameType, "ice", "", false, 4096, new(), [], [], [], [], 1) { Name = gameType, GameType = gameType, SupportsSpaceStation = false };
}
