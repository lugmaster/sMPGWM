using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Tests;

public sealed class SimulationTimingTests
{
    [Test]
    public void DeadlinesRoundUpOnlyBetweenPhysicsSteps()
    {
        Assert.That(SimulationTiming.MillisecondsToTicks(0), Is.Zero);
        Assert.That(SimulationTiming.MillisecondsToTicks(1), Is.EqualTo(1));
        Assert.That(SimulationTiming.MillisecondsToTicks(1000), Is.EqualTo(60));
        Assert.That(SimulationTiming.MillisecondsToTicks(1001), Is.EqualTo(61));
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
