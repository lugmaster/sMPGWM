using Godot;
using sMPGWM.Scripts.SpaceStationSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Tests.WorldSystem;

public sealed class SpaceStationRestorationTests
{
    private static SpaceStationSnapshot Damaged => new(4, 0, 7, new Vector2(32, -40),
        1200, 0, 0, 6, 2, false, false, 5);

    [Test]
    public void CaptureOwnsDamagedAndDestroyedRowsIndependentlyOfCaller()
    {
        var destroyed = Damaged with { Id = 5, Health = 0, Destroyed = true };
        var rows = new[] { Damaged, destroyed };
        var state = new RestoredSpaceStationState("content", rows);
        rows[0] = default;
        Assert.That(state.Stations[0], Is.EqualTo(Damaged));
        Assert.That(state.Stations[1], Is.EqualTo(destroyed));
    }

    [Test]
    public void DuplicateIdentityAndInconsistentDestructionAreRejected()
    {
        Assert.Throws<ArgumentException>(() => new RestoredSpaceStationState("content", [Damaged, Damaged]));
        Assert.Throws<ArgumentException>(() => new RestoredSpaceStationState("content", [Damaged with { Health = 0 }]));
        Assert.Throws<ArgumentException>(() => new RestoredSpaceStationState("content",
            [Damaged with { Health = 0, Destroyed = true, Active = true }]));
        Assert.Throws<ArgumentException>(() => new RestoredSpaceStationState("content",
            [Damaged with { LastRefreshTime = double.NaN }]));
        Assert.Throws<ArgumentException>(() => new RestoredSpaceStationState("content",
            [Damaged with { Energy = double.PositiveInfinity }]));
    }

    [Test]
    public void StationRefreshTimeMustBelongToCompletedSimulationHistory()
    {
        var stations = new RestoredSpaceStationState("content", [Damaged]);
        Assert.Throws<ArgumentException>(() => new RestoredWorldState(119, 0, 0, [], [], spaceStations: stations));
        var state = new RestoredWorldState(120, 0, 0, [], [], spaceStations: stations);
        Assert.That(state.SpaceStations, Is.SameAs(stations));
    }
}
