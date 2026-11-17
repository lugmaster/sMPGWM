using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Tests;

public sealed class SimulationTimingTests
{
    [TestCase(0, 0)]
    [TestCase(1, 1)]
    [TestCase(1000, 60)]
    [TestCase(1001, 61)]
    public void DeadlinesRoundUpToTheNextPhysicsStep(double milliseconds, long expected)
    {
        Assert.That(SimulationTiming.MillisecondsToTicks(milliseconds), Is.EqualTo(expected));
    }

    [Test]
    public void DuplicateResourceStepDoesNotPublishOrAdvanceState()
    {
        using var runtime = new ShipRuntime(100);
        runtime.InitializeResources();
        var step = new SimulationStep(1);
        runtime.AdvanceResources(step);
        var revision = runtime.Revision;
        var notifications = 0;
        runtime.Changed += () => notifications++;
        Assert.That(runtime.AdvanceResources(step), Is.False);
        Assert.That(runtime.Revision, Is.EqualTo(revision));
        Assert.That(notifications, Is.Zero);
        Assert.That(step.DeltaSeconds * 60, Is.EqualTo(1));
    }
}
