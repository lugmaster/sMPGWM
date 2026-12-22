using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.PlayerControllerSystem;

namespace sMPGWM.Tests.GamePlaySystem;

public sealed class VerticalCameraLookAheadTests
{
    private const int SettleSteps = SimulationTiming.StepsPerSecond * 4;

    [Test]
    public void HorizontalAimAndBriefReversalsKeepTheLastView()
    {
        var view = new VerticalCameraLookAhead();
        for (var i = 0; i < SimulationTiming.StepsPerSecond; i++)
        {
            view.Step(i % 2 == 0 ? 1 : -1);
            Assert.That(view.Blend, Is.Zero);
        }

        for (var i = 0; i < SettleSteps; i++) view.Step(-1);
        for (var i = 0; i < SimulationTiming.StepsPerSecond; i++)
        {
            view.Step(i % 6 == 0 ? -.1f : 1);
            Assert.That(view.Blend, Is.EqualTo(-1));
        }
        for (var i = 0; i < SimulationTiming.StepsPerSecond; i++) view.Step(.1f);
        Assert.That(view.Blend, Is.EqualTo(-1));
    }

    [Test]
    public void ReversingMidPanSlowsTheCameraBeforeChangingDirection()
    {
        var view = new VerticalCameraLookAhead();
        for (var i = 0; i < SettleSteps; i++) view.Step(1);
        for (var i = 0; i < SimulationTiming.StepsPerSecond / 2; i++) view.Step(-1);
        var previous = view.Blend;
        view.Step(-1);
        var speed = view.Blend - previous;
        Assert.That(speed, Is.LessThan(-.025f));
        for (var i = 0; i < SettleSteps; i++)
        {
            previous = view.Blend;
            view.Step(1);
            var nextSpeed = view.Blend - previous;
            Assert.That(Math.Abs(nextSpeed - speed), Is.LessThan(.01f));
            Assert.That(view.Blend, Is.InRange(-1f, 1f));
            speed = nextSpeed;
        }
        Assert.That(view.Blend, Is.EqualTo(1));
    }

    [Test]
    public void SustainedReversalInterpolatesBetweenBothLimitsWithoutJumping()
    {
        var view = new VerticalCameraLookAhead();
        for (var i = 0; i < SettleSteps; i++) view.Step(-1);
        Assert.That(view.Blend, Is.EqualTo(-1));
        for (var i = 0; i < SettleSteps; i++)
        {
            var before = view.Blend;
            view.Step(1);
            Assert.That(view.Blend - before, Is.InRange(0f, .033f));
            Assert.That(view.Blend, Is.InRange(-1f, 1f));
            if (i + 1 == SimulationTiming.StepsPerSecond)
                Assert.That(view.Blend, Is.InRange(.28f, .31f));
            if (i + 1 == 2 * SimulationTiming.StepsPerSecond)
                Assert.That(view.Blend, Is.GreaterThan(.9f));
        }
        Assert.That(view.Blend, Is.EqualTo(1));
    }
}
