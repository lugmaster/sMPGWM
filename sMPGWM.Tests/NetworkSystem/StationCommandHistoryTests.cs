using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.SpaceStationSystem;

namespace sMPGWM.Tests.NetworkSystem;

public sealed class StationCommandHistoryTests
{
    [Test]
    public void DuplicateRequestsRepeatOnlyForTheOriginalOwnerBindingAndCommand()
    {
        var history = new StationCommandHistory();
        Assert.That(history.IsNew(1), Is.True);
        history.Complete(1, 5, 2, 0, 8, StationDockingResult.Granted);
        Assert.That(history.IsNew(1), Is.False);
        Assert.That(history.TryRepeat(1, 5, 2, 0, 8, out var result), Is.True);
        Assert.That(result, Is.EqualTo(StationDockingResult.Granted));
        Assert.That(history.TryRepeat(1, 6, 2, 0, 8, out _), Is.False);
        Assert.That(history.TryRepeat(1, 5, 3, 0, 8, out _), Is.False);
        Assert.That(history.TryRepeat(1, 5, 2, 1, 8, out _), Is.False);
        Assert.That(history.TryRepeat(1, 5, 2, 0, 9, out _), Is.False);
        Assert.That(history.IsNew(0), Is.False);
        Assert.That(history.IsNew(long.MaxValue), Is.False);
        Assert.That(history.IsNew(2), Is.True);
    }
}
