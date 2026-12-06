using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.EconomySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.SpaceStationSystem;
using sMPGWM.Scripts.UniverseSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Tests.WorldSystem;

[Category("Godot")]
public sealed class TraderWorldTests
{
    [Test]
    public void UnloadedLivingTradersAdvanceOnceAcrossMissedDeadlinesAndDestroyedTradersStop()
    {
        SpaceStationPreparation.Prepare(GameplayDefinitions.Current.SpaceStations.All);
        var world = new GameWorld { AuthoritativeItems = true };
        try
        {
            world.InstallUniverse(UniverseGenerator.GenerateDefault());
            world.GenerateSpaceStations();
            var tradingStations = 0;
            foreach (var candidate in world.SpaceStations)
            {
                var isTrader = candidate.Definition.Id == "trading_station";
                Assert.That(world.Traders.ContainsKey(candidate.Id), Is.EqualTo(isTrader));
                if (isTrader) tradingStations++;
            }
            Assert.That(world.Traders.Count, Is.EqualTo(tradingStations));
            Assert.That(world.SpaceStations.Count, Is.GreaterThan(tradingStations));
            var station = world.SpaceStations[0];
            var trader = world.Traders[station.Id];
            Assert.That(trader.Catalogue.Count, Is.GreaterThanOrEqualTo(2));
            var surplus = trader.RestockTarget + 17;
            SetStock(world.ItemStore, trader, 0, 0);
            SetStock(world.ItemStore, trader, 1, surplus);
            world.StepSpaceStations(new SimulationStep(0));
            Assert.That(station.Active, Is.False);
            var balance = trader.Account.Balance;
            var initialRevision = trader.Revision;
            var due = trader.NextReplenishmentTick;
            var interval = trader.ReplenishmentIntervalTicks;
            world.StepTraders(due - 1);
            Assert.Multiple(() =>
            {
                Assert.That(trader.Revision, Is.EqualTo(initialRevision));
                Assert.That(trader.Stock[0], Is.Zero);
                Assert.That(trader.Stock[1], Is.EqualTo(surplus));
            });
            world.StepTraders(due + interval * 20);
            Assert.Multiple(() =>
            {
                Assert.That(trader.Revision, Is.EqualTo(initialRevision + 1));
                Assert.That(trader.NextReplenishmentTick, Is.EqualTo(due + interval * 21));
                Assert.That(trader.Account.Balance, Is.EqualTo(balance));
                Assert.That(trader.Stock[0], Is.EqualTo(trader.RestockTarget));
                Assert.That(trader.Stock[1], Is.EqualTo(surplus));
                Assert.That(station.Active, Is.False);
            });
            world.StepTraders(due + interval * 20 + 1);
            Assert.That(trader.Revision, Is.EqualTo(initialRevision + 1));
            station.Runtime.Damage(station.Runtime.Health + station.Runtime.Shield, 0);
            Assert.That(station.Runtime.Destroyed, Is.True);
            SetStock(world.ItemStore, trader, 0, 0);
            var destroyedRevision = trader.Revision;
            world.StepTraders(trader.NextReplenishmentTick);
            Assert.Multiple(() =>
            {
                Assert.That(trader.Revision, Is.EqualTo(destroyedRevision));
                Assert.That(trader.Stock[0], Is.Zero);
                Assert.That(trader.Stock[1], Is.EqualTo(surplus));
            });
            world.Clear();
            Assert.That(world.Traders, Is.Empty);
        }
        finally { world.Clear(); world.Free(); }
    }

    private static void SetStock(ItemStore store, TraderState trader, int index, long quantity)
    {
        var definition = GameplayDefinitions.Current.Items.All[trader.Catalogue[index]];
        var discarded = store.CreateContainer(192, 64);
        foreach (var item in trader.Inventory.InventorySnapshot.Slots)
            if (item?.DefinitionId == definition.Id) Assert.That(store.CollectItem(item.Id, discarded), Is.EqualTo(item.Count));
        store.DestroyContainer(discarded);
        if (quantity > 0) Assert.That(store.CreateItems(trader.Inventory.ItemContainer, definition.Id, quantity), Is.EqualTo(InventoryResult.Success));
    }

    [Test]
    public void IdleTraderStepsDoNotAllocateRecurringMemory()
    {
        SpaceStationPreparation.Prepare(GameplayDefinitions.Current.SpaceStations.All);
        var world = new GameWorld { AuthoritativeItems = true };
        try
        {
            world.InstallUniverse(UniverseGenerator.GenerateDefault());
            world.GenerateSpaceStations();
            for (var tick = 0; tick < 60; tick++) world.StepTraders(tick);
            var allocated = GC.GetAllocatedBytesForCurrentThread();
            for (var tick = 60; tick < 660; tick++) world.StepTraders(tick);
            allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
            Assert.That(allocated, Is.Zero);
        }
        finally { world.Clear(); world.Free(); }
    }
}
