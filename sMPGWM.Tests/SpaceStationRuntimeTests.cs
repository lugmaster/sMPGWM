using sMPGWM.Scripts.SpaceStationSystem;
using sMPGWM.Scripts.UtilitySystem.UiComponents;

namespace sMPGWM.Tests;

public class SpaceStationRuntimeTests
{
    private static SpaceStationRuntime Create() => new(new SpaceStationDefinition("station", "Station", "Station",
        new IconDefinition(), GameplayTestData.LoadStationPresentations().All[0], 1000, 1500, 50, 1000, 5000, 8000,
        Array.Empty<string>()), 0);

    [Test]
    public void TurretsShareStoredEnergyAndPayPassiveDemandDuringElapsedTime()
    {
        var pirate = GameplayTestData.Load().SpaceStations.GetById("pirate_station_t2");
        var station = new SpaceStationRuntime(pirate, 0);
        Assert.That(station.Energy, Is.EqualTo(pirate.EnergyStorage));
        Assert.That(station.TrySpendEnergy(pirate.EnergyStorage - 2), Is.True);
        Assert.That(station.TrySpendEnergy(2), Is.True);
        Assert.That(station.TrySpendEnergy(2), Is.False);
        Assert.That(station.Energy, Is.Zero);
        station.Refresh(1);
        var expected = pirate.EnergyProduction - pirate.EnergyConsumption - pirate.Turrets.Count * pirate.Turrets[0].EnergyConsumption;
        Assert.That(station.Energy, Is.EqualTo(expected));
        station.Refresh(1);
        Assert.That(station.Energy, Is.EqualTo(expected));
        station.Refresh(100);
        Assert.That(station.Energy, Is.EqualTo(pirate.EnergyStorage));
        station.Damage(double.MaxValue, 100);
        Assert.That(station.TrySpendEnergy(2), Is.False);
    }

    [Test]
    public void PassiveDemandCanDepleteStationAndCannotOverdrawBattery()
    {
        var pirate = GameplayTestData.Load().SpaceStations.GetById("pirate_station_t2") with { EnergyProduction = 0 };
        var station = new SpaceStationRuntime(pirate, 0);
        station.Refresh(100);
        Assert.That(station.Energy, Is.Zero);
        Assert.That(station.TrySpendEnergy(1), Is.False);
        Assert.That(station.TrySpendEnergy(-1), Is.False);
    }

    [Test]
    public void RefreshCatchesUpHealthAndShieldAfterDowntimeOnce()
    {
        var station = Create();
        station.Damage(1200, 0);
        station.Refresh(9);
        Assert.That(station.Health, Is.EqualTo(1500));
        Assert.That(station.Shield, Is.EqualTo(200).Within(0.001));
        station.Refresh(9);
        Assert.That(station.Shield, Is.EqualTo(200).Within(0.001));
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
