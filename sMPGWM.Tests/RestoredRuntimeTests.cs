using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.StatSystem;

namespace sMPGWM.Tests;

public sealed class RestoredRuntimeTests
{
    [Test]
    public void RestoredRuntimePreservesResourcesEffectsAndTickContinuity()
    {
        var definitions = GameplayTestData.Load();
        using var abilities = new AbilityRuntime(definitions);
        using var source = new ShipRuntime();
        var inputs = new ResolvedShipStats(200, 300, 2, 100, 150, 10, 20, 100, 1000, 2000, 100, 120, 60, 100);
        source.ApplyTestStats(inputs, 23);
        source.InitializeResources();
        source.SetShieldCurrent(30);
        source.AdvanceResources(10);
        Assert.That(abilities.Cast("shieldCapacityBoost", new(source, source, 0), 10), Is.EqualTo(AbilityActivationResult.Accepted));
        var saved = source.CaptureState();
        using var restored = new ShipRuntime();
        restored.ApplyTestStats(inputs, 23);
        restored.RestoreState(saved, definitions);
        Assert.That(restored.Shield, Is.EqualTo(source.Shield));
        Assert.That(restored.Energy, Is.EqualTo(source.Energy));
        Assert.That(restored.Revision, Is.EqualTo(source.Revision));
        Assert.That(restored.ConfigurationRevision, Is.EqualTo(source.ConfigurationRevision));
        Assert.That(restored.ActiveBehaviours, Is.EqualTo(source.ActiveBehaviours));
        Assert.That(restored.AdvanceResources(10), Is.False);
        restored.InitializeResources();
        Assert.That(restored.Shield.Current, Is.EqualTo(source.Shield.Current));
        Assert.That(restored.Energy.Current, Is.EqualTo(source.Energy.Current));
        source.CommitConfiguration(11);
        restored.CommitConfiguration(11);
        Assert.That(restored.ResolvedShipStats, Is.EqualTo(source.ResolvedShipStats));
        source.CommitConfiguration(12);
        restored.CommitConfiguration(12);
        Assert.That(restored.ResolvedShipStats, Is.EqualTo(source.ResolvedShipStats));
        var deadline = source.ActiveBehaviours[0].Deadline;
        source.Expire(deadline);
        restored.Expire(deadline);
        Assert.That(restored.ResolvedShipStats, Is.EqualTo(source.ResolvedShipStats));
        Assert.That(restored.ActiveBehaviours, Is.Empty);
        Assert.That(restored.Shield.Capacity, Is.EqualTo(inputs.ShieldCapacity));
    }

    [Test]
    public void RestoreRejectsCorruptStateAtomicallyThenAcceptsTheIntactSave()
    {
        var definitions = GameplayTestData.Load();
        using var source = ShipRuntimeFixture.WithShield(100, 0);
        source.InitializeResources();
        var saved = source.CaptureState();
        using var target = ShipRuntimeFixture.WithShield(100, 12);
        var before = target.Shield;
        var revision = target.Revision;
        foreach (var invalid in new[]
        {
            saved with { ShieldCurrent = double.NaN },
            saved with { Behaviours = [new BehaviourInstance("missing", 1, 20)] },
            saved with { Cooldowns = [new("shieldCapacityBoost", 20, 0)] },
            saved with { Cooldowns = [new("missing", 180, 1)] },
            saved with { Cooldowns = [new("raiseHealth", 180, 1), new("raiseHealth", 200, 1)] },
            saved with { Cooldowns = [new("raiseHealth", -1, 1)] },
            saved with { Configuration = saved.Configuration with { BatteryIdentity = 1 } }
        })
        {
            Assert.Throws<ArgumentException>(() => target.RestoreState(invalid, definitions), invalid.ToString());
            Assert.That(target.Shield, Is.EqualTo(before));
            Assert.That(target.Revision, Is.EqualTo(revision));
            Assert.That(target.ActiveBehaviours, Is.Empty);
            Assert.That(target.AbilityCooldowns, Is.Empty);
        }
        target.RestoreState(saved, definitions);
        Assert.That(target.Shield, Is.EqualTo(source.Shield));
    }

    [Test]
    public void AbilitySequenceResumesBeyondExpiredInstances()
    {
        var definitions = GameplayTestData.Load();
        using var abilities = new AbilityRuntime(definitions);
        using var source = ShipRuntimeFixture.WithShield(100, 0);
        source.InitializeResources();
        Assert.That(abilities.Cast("shieldCapacityBoost", new(source, source, 0), 0), Is.EqualTo(AbilityActivationResult.Accepted));
        source.Expire(source.ActiveBehaviours[0].Deadline);
        using var resumed = new AbilityRuntime(definitions);
        resumed.RestoreSequence(abilities.CaptureSequence());
        Assert.That(resumed.Cast("shieldCapacityBoost", new(source, source, 0), 2000), Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(source.ActiveBehaviours[0].RuntimeId, Is.EqualTo(2));
        Assert.Throws<ArgumentOutOfRangeException>(() => resumed.RestoreSequence(0));
    }
}
