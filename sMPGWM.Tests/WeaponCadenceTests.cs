using sMPGWM.Scripts.WeaponSystem;

namespace sMPGWM.Tests;

public sealed class WeaponCadenceTests
{
    [Test]
    public void ReleaseAndRepressCannotBypassCooldownOrQueueABurst()
    {
        var cadence = new WeaponCadence();
        Assert.That(cadence.TryAccept(0, 3, true), Is.True);
        Assert.That(cadence.TryAccept(0, 3, true), Is.False);
        Assert.That(cadence.TryAccept(1, 3, false), Is.False);
        Assert.That(cadence.TryAccept(19, 3, true), Is.False);
        Assert.That(cadence.TryAccept(20, 3, true), Is.True);
        Assert.That(cadence.TryAccept(21, 3, false), Is.False);
        Assert.That(cadence.TryAccept(100, 3, true), Is.True);
        Assert.That(cadence.TryAccept(101, 3, true), Is.False);
        Assert.That(cadence.TryAccept(120, 3, true), Is.True);
        Assert.That(cadence.Sequence, Is.EqualTo(4));
    }

    [Test]
    public void ResumeResetsFractionalDebtEvenInFirstDueTick()
    {
        var cadence = new WeaponCadence();
        Assert.That(cadence.TryAccept(0, 11, true), Is.True);
        for (var tick = 1; tick <= 5; tick++) Assert.That(cadence.TryAccept(tick, 11, false), Is.False);
        Assert.That(cadence.TryAccept(6, 11, true), Is.True);
        for (var tick = 7; tick <= 11; tick++) Assert.That(cadence.TryAccept(tick, 11, true), Is.False);
        Assert.That(cadence.TryAccept(12, 11, true), Is.True);
    }

    [Test]
    public void RestoredDeadlineAndSequencePreserveCooldownAndIdentity()
    {
        var source = new WeaponCadence();
        Assert.That(source.TryAccept(40, 3, true), Is.True);
        var restored = new WeaponCadence();
        restored.Restore(source.NextEligibleTick, source.Sequence, source.LastAcceptedTick);
        for (var tick = 41; tick < 60; tick++) Assert.That(restored.TryAccept(tick, 3, true), Is.False);
        Assert.That(restored.TryAccept(60, 3, true), Is.True);
        Assert.That(restored.Sequence, Is.EqualTo(2));
        Assert.That(source.Sequence, Is.EqualTo(1));
    }
}
