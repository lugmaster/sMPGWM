using sMPGWM.Scripts.GameplayDataSystem;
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
            Assert.That(world.Traders.Count, Is.EqualTo(world.SpaceStations.Count));
            var station = world.SpaceStations[0];
            var trader = world.Traders[station.Id];
            world.StepSpaceStations(new SimulationStep(0));
            Assert.That(station.Active, Is.False);
            var balance = trader.Account.Balance;
            var due = trader.NextReplenishmentTick;
            var interval = trader.ReplenishmentIntervalTicks;
            world.StepTraders(due - 1);
            Assert.That(trader.Revision, Is.Zero);
            world.StepTraders(due + interval * 20);
            Assert.Multiple(() =>
            {
                Assert.That(trader.Revision, Is.EqualTo(1));
                Assert.That(trader.NextReplenishmentTick, Is.EqualTo(due + interval * 21));
                Assert.That(trader.Account.Balance, Is.EqualTo(balance));
                Assert.That(trader.Stock, Has.All.EqualTo(trader.StockCapacity));
            });
            station.Runtime.Damage(station.Runtime.Health + station.Runtime.Shield, 0);
            Assert.That(station.Runtime.Destroyed, Is.True);
            world.StepTraders(trader.NextReplenishmentTick);
            Assert.That(trader.Revision, Is.EqualTo(1));
            world.Clear();
            Assert.That(world.Traders, Is.Empty);
        }
        finally { world.Clear(); world.Free(); }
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
