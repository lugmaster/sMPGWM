using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.SpaceStationSystem;

namespace sMPGWM.Tests;

public class SpaceStationRuntimeTests
{
    private static SpaceStationRuntime Create() => new(GameplayTestData.Load().SpaceStations.GetById("trading_station"), 0);

    [Test]
    public void TurretsShareTheStationReserveAndRegenerateAtTheConfiguredNetRate()
    {
        var pirate = GameplayTestData.Load().SpaceStations.GetById("pirate_station_t2");
        var station = new SpaceStationRuntime(pirate, 0);
        Assert.That(station.Energy, Is.EqualTo(pirate.EnergyStorage));
        Assert.That(station.TrySpendEnergy(pirate.EnergyStorage - 2), Is.True);
        Assert.That(station.TrySpendEnergy(2), Is.True);
        Assert.That(station.TrySpendEnergy(2), Is.False);
        Assert.That(station.Energy, Is.Zero);
        station.Refresh(1);
        var expected = pirate.EnergyRegenerationPerSecond;
        Assert.That(station.Energy, Is.EqualTo(expected));
        station.Refresh(1);
        Assert.That(station.Energy, Is.EqualTo(expected));
        station.Refresh(100);
        Assert.That(station.Energy, Is.EqualTo(pirate.EnergyStorage));
        station.Damage(double.MaxValue, 100);
        Assert.That(station.TrySpendEnergy(2), Is.False);
    }

    [Test]
    public void EmptyReserveDisablesProtectionAndDrainsTheShield()
    {
        var pirate = GameplayTestData.Load().SpaceStations.GetById("pirate_station_t2") with { EnergyRegenerationPerSecond = 0 };
        var station = new SpaceStationRuntime(pirate, 0);
        Assert.That(station.TrySpendEnergy(station.Energy), Is.True);
        Assert.That(station.ShieldProtectionAvailable, Is.False);
        Assert.That(station.Damage(1, 0).HealthDamage, Is.EqualTo(1));
        station.Refresh(.5);
        Assert.That(station.Shield, Is.EqualTo(pirate.ShieldCapacity / 2).Within(1e-9));
        station.Refresh(100);
        Assert.That(station.Energy, Is.Zero);
        Assert.That(station.Shield, Is.Zero);
        Assert.That(station.ShieldRecoveryRestored, Is.Null);
        Assert.That(station.TrySpendEnergy(1), Is.False);
        Assert.That(station.TrySpendEnergy(-1), Is.False);
    }

    [Test]
    public void StoredEnergyWithoutRegenerationCannotStartRecovery()
    {
        var pirate = GameplayTestData.Load().SpaceStations.GetById("pirate_station_t2") with { EnergyRegenerationPerSecond = 0 };
        var station = new SpaceStationRuntime(pirate, 0);
        station.Damage(pirate.ShieldCapacity, 0);
        station.Refresh(8);
        Assert.That(station.ShieldRecoveryRestored, Is.Null);
        station.Refresh(3600);
        Assert.That(station.Shield, Is.Zero);
        Assert.That(station.Energy, Is.EqualTo(pirate.EnergyStorage));
    }

    [Test]
    public void StationAndEnemyMatchThroughDowntimeFreeRecoveryAndPaidRegeneration()
    {
        var data = GameplayTestData.Load();
        var definition = data.SpaceStations.GetById("pirate_station_t2") with
            { ShieldRecoveryPerSecond = 18, EnergyRegenerationPerSecond = 2 };
        var station = new SpaceStationRuntime(definition, 0);
        var fighter = data.Ships.GetById("alien_fighter");
        var stats = fighter.Enemy!.Stats with
        {
            EnergyProduction = definition.EnergyRegenerationPerSecond, EnergyStorage = definition.EnergyStorage,
            ShieldCapacity = definition.ShieldCapacity, DownTime = definition.DownTime,
            ShieldRegenerationPerSecond = definition.ShieldRegenerationPerSecond,
            ShieldRecoveryPerSecond = definition.ShieldRecoveryPerSecond, EnergyPerShieldPoint = definition.EnergyPerShieldPoint
        };
        using var enemy = new ShipRuntime(fighter with { Enemy = fighter.Enemy with { Stats = stats } });
        enemy.InitializeResources();
        enemy.SetEnemyCombat(true);
        enemy.ResolveDamage(stats.ShieldCapacity);
        station.Damage(stats.ShieldCapacity, 0);
        for (var tick = 1; tick <= 1206; tick++)
        {
            enemy.AdvanceResources(tick);
            station.Refresh(tick / 60d);
            if (tick == 800)
            {
                enemy.ResolveDamage(50);
                station.Damage(50, tick / 60d);
            }
            if (tick is not (479 or 480 or 800 or 1145 or 1146 or 1206)) continue;
            Assert.That(station.ShieldProtectionAvailable, Is.EqualTo(enemy.ShieldProtectionAvailable));
            Assert.That(station.Shield, Is.EqualTo(enemy.Shield.Current).Within(1e-9));
            Assert.That(station.ShieldRecoveryRestored, Is.EqualTo(enemy.ShieldRecoveryRestored));
            Assert.That(station.Energy, Is.EqualTo(enemy.Energy.Current).Within(1e-9));
            if (tick == 480) Assert.That(station.Shield, Is.EqualTo(.3).Within(1e-9));
            if (tick == 1145) Assert.That(station.Energy, Is.EqualTo(100));
        }
        Assert.That(station.ShieldRecoveryRestored, Is.Null);
        Assert.That(station.Shield, Is.EqualTo(160 + 10d / 180).Within(1e-9));
        Assert.That(station.Energy, Is.EqualTo(92 + 2d / 60 - 10d / 180).Within(1e-9));
    }

    [Test]
    public void RefreshCatchesUpHealthAndShieldAfterDowntimeOnce()
    {
        var station = Create();
        station.Damage(1200, 0);
        station.Refresh(9);
        Assert.That(station.Health, Is.EqualTo(1500));
        Assert.That(station.Shield, Is.EqualTo(400 * 61d / 60).Within(0.001));
        station.Refresh(9);
        Assert.That(station.Shield, Is.EqualTo(400 * 61d / 60).Within(0.001));
    }

    [Test]
    public void DestroyedStationNeverRegenerates()
    {
        var station = Create();
        station.Damage(2500, 0);
        station.Refresh(100);
        Assert.That(station.Destroyed, Is.True);
        Assert.That(station.Health, Is.Zero);
        Assert.That(station.Shield, Is.Zero);
    }

    [Test]
    public void SmallStepsAndOneCatchupProduceSameRecovery()
    {
        var stepped = Create();
        var catchup = Create();
        stepped.Damage(1200, 0);
        catchup.Damage(1200, 0);
        for (var i = 1; i <= 600; i++) stepped.Refresh(i / 60d);
        catchup.Refresh(10);
        Assert.That(stepped.Health, Is.EqualTo(catchup.Health).Within(0.00001));
        Assert.That(stepped.Shield, Is.EqualTo(catchup.Shield).Within(0.00001));
    }

    [TestCase(100d, 250d, 0)]
    [TestCase(100d, 250d, 1)]
    [TestCase(200d / 3, 120d, 2)]
    [TestCase(99.99999999999, 250d, 1)]
    [TestCase(2d, 10d, 0)]
    public void OneHourOfDeficitMatchesEveryTickIncludingPartialCycles(double production, double regeneration, int extra)
    {
        var definition = GameplayTestData.Load().SpaceStations.GetById("pirate_station_t2") with
        {
            EnergyRegenerationPerSecond = production,
            ShieldRegenerationPerSecond = regeneration
        };
        var stepped = new SpaceStationRuntime(definition, 0);
        var catchup = new SpaceStationRuntime(definition, 0);
        foreach (var station in new[] { stepped, catchup })
        {
            station.Damage(definition.ShieldCapacity - 1, 0);
            Assert.That(station.TrySpendEnergy(station.Energy), Is.True);
        }

        var end = 3600 * SimulationTiming.StepsPerSecond + extra;
        var start = System.Diagnostics.Stopwatch.GetTimestamp();
        catchup.Refresh(end * SimulationTiming.DeltaSeconds);
        var elapsed = System.Diagnostics.Stopwatch.GetElapsedTime(start);
        for (var tick = 1; tick <= end; tick++) stepped.Refresh(tick * SimulationTiming.DeltaSeconds);
        TestContext.Out.WriteLine($"{end} steps at {production} energy/s and {regeneration} shield/s took {elapsed.TotalMilliseconds} ms to catch up.");
        Assert.That(catchup.Energy, Is.EqualTo(stepped.Energy));
        Assert.That(catchup.Shield, Is.EqualTo(stepped.Shield));
        Assert.That(catchup.ShieldRecoveryRestored, Is.EqualTo(stepped.ShieldRecoveryRestored));
        Assert.That(catchup.ShieldDowntimeRemaining, Is.EqualTo(stepped.ShieldDowntimeRemaining));
        Assert.That(catchup.ShieldProtectionAvailable, Is.EqualTo(stepped.ShieldProtectionAvailable));
    }

    [Test]
    public void RefreshHooksReceiveOnlyUnprocessedElapsedTime()
    {
        var station = Create();
        var elapsed = 0d;
        station.Refreshed += delta => elapsed += delta;
        station.Refresh(3);
        station.Refresh(3);
        station.Refresh(5);
        Assert.That(elapsed, Is.EqualTo(5));
        Assert.Throws<ArgumentOutOfRangeException>(() => station.Refresh(4));
    }
}
