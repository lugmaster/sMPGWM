using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Tests;

public sealed class ShieldBoostTests
{
    [Test]
    public void StackedBoostsClampCurrentShieldAsEachExpires()
    {
        using var runtime = new AbilityRuntime(GameplayTestData.Load(variants: true));
        using var ship = ShipRuntimeFixture.WithShield(100, 40);
        runtime.Cast("shieldCapacityBoost", new(ship, ship, 0), 0);
        runtime.Cast("shieldVariant", new(ship, ship, 0), 0);
        Assert.That(ship.Shield.Capacity, Is.EqualTo(175));
        ship.SetShieldCurrent(170);

        ship.Expire(600);
        Assert.That(ship.Shield.Capacity, Is.EqualTo(150));
        Assert.That(ship.Shield.Current, Is.EqualTo(150));
        ship.Expire(1800);
        Assert.That(ship.Shield.Capacity, Is.EqualTo(100));
        Assert.That(ship.Shield.Current, Is.EqualTo(100));
    }

    [Test]
    public void DuplicatesReplayAndEvictedRequestsNeverExecute()
    {
        var history = new ActivationHistory();
        Assert.That(history.Admit(1, 0, out _), Is.True);
        history.Complete(1, AbilityActivationResult.Accepted);
        Assert.That(history.Admit(1, 10, out var result), Is.False);
        Assert.That(result, Is.EqualTo(AbilityActivationResult.Accepted));
        for (var request = 2; request < 100; request++)
        {
            Assert.That(history.Admit(request, request * 6, out _), Is.True);
            history.Complete(request, AbilityActivationResult.Accepted);
        }
        Assert.That(history.Admit(1, 1000, out result), Is.False);
        Assert.That(result, Is.EqualTo(AbilityActivationResult.OldRequest));
    }

    [Test]
    public void RefreshPreservesInstanceAndExpiresOnlyAtNewDeadline()
    {
        using var runtime = new AbilityRuntime(GameplayTestData.Load());
        var state = ShipRuntimeFixture.WithShield(120, 40);
        runtime.Cast("shieldCapacityBoost", new(state, state, 0), 100);
        Assert.That(state.Shield.Capacity, Is.EqualTo(170));
        runtime.Cast("shieldCapacityBoost", new(state, state, 0), 200);
        Assert.That(state.ActiveBehaviours[0].RuntimeId, Is.EqualTo(1));
        Assert.That(state.Expire(1900), Is.False);
        Assert.That(state.Expire(2000), Is.True);
        Assert.That(state.Shield.Capacity, Is.EqualTo(120));
        Assert.That(state.Shield.Current, Is.EqualTo(40));
    }

    [Test]
    public void ConfirmedRevisionsCannotBeReplayedOrRolledBack()
    {
        var state = ShipRuntimeFixture.WithShield(100, 40);
        var revision = state.Revision;
        Assert.That(state.Confirm(revision + 2, 140, new[] { new BehaviourInstance("shieldCapacityBoost", 1, 1800) }, 0, Array.Empty<string>(), state.ResolvedShipStats with { ShieldCapacity = 150 }, 0, false, true, 0, 0, 1, false, 0, state.InstalledShipConfiguration), Is.True);
        Assert.That(state.Confirm(revision + 1, 40, Array.Empty<BehaviourInstance>(), 0, Array.Empty<string>(), state.ResolvedShipStats with { ShieldCapacity = 100 }, 0, false, true, 0, 0, 1, false, 0, state.InstalledShipConfiguration), Is.False);
        Assert.That(state.Confirm(revision + 2, 40, Array.Empty<BehaviourInstance>(), 0, Array.Empty<string>(), state.ResolvedShipStats with { ShieldCapacity = 100 }, 0, false, true, 0, 0, 1, false, 0, state.InstalledShipConfiguration), Is.False);
        Assert.That(state.Shield.Current, Is.EqualTo(140));
        Assert.That(state.Confirm(revision + 3, 100, Array.Empty<BehaviourInstance>(), 0, Array.Empty<string>(), state.ResolvedShipStats with { ShieldCapacity = 100 }, 0, false, true, 0, 0, 1, false, 0, state.InstalledShipConfiguration), Is.True);
    }
}
