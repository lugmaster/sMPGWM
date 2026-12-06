using Godot;
using sMPGWM.Scripts.SpaceStationSystem;
using sMPGWM.Scripts.UtilitySystem.UiComponents;

namespace sMPGWM.Tests;

public class SpaceStationRuntimeTests
{
    private static SpaceStationRuntime Create() => new(new SpaceStationDefinition("station", "Station", "Station",
        new IconDefinition(), "res://station.png", Array.Empty<Vector2>(), 1000, 1500, 50, 1000, 5000, 8000,
        Array.Empty<string>()), 0);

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
