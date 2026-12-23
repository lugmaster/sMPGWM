using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Tests;

public sealed class WeaponEnergyTests
{
    [Test]
    public void FighterLaserWaitsForEnergyAndResumesWithoutReloading()
    {
        var ship = GameplayTestData.Load().Ships.GetById("alien_fighter");
        var enemy = ship.Enemy!;
        var weapon = enemy.Weapon;
        using var runtime = new ShipRuntime(ship);
        runtime.InitializeResources();
        runtime.SetEnemyCombat(true);
        var binding = runtime.BindEnemyWeapon(weapon);
        Assert.That(runtime.TrySpendEnergy(runtime.Energy.Current), Is.True);
        var recoveryTicks = SimulationTiming.MillisecondsToTicks(1000 * weapon.EnergyPerShot / enemy.Stats.EnergyProduction);
        for (var tick = 1; tick < recoveryTicks; tick++)
        {
            runtime.AdvanceResources(tick);
            Assert.That(runtime.PrepareShotAdmission(binding, tick, true, out _), Is.False);
            Assert.That(binding.State.Sequence, Is.Zero);
            Assert.That(binding.State.IsReloading, Is.False);
        }
        runtime.AdvanceResources(recoveryTicks);
        var charge = runtime.Energy.Current;
        Assert.That(runtime.PrepareShotAdmission(binding, recoveryTicks, true, out var admission), Is.True);
        Assert.That(runtime.CommitShotAdmission(admission), Is.True);
        Assert.That(binding.State.Sequence, Is.EqualTo(1));
        Assert.That(runtime.Energy.Current, Is.EqualTo(charge - weapon.EnergyPerShot).Within(1e-10));
    }

    [Test]
    public void ExactCostSpendsOnceAndFailurePreservesRevision()
    {
        using var runtime = new ShipRuntime();
        runtime.ApplyTestStats(new(0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 240, 0, 10), 1);
        runtime.InitializeResources();
        Assert.That(runtime.TrySpendEnergy(10), Is.True);
        Assert.That(runtime.TrySpendEnergy(4), Is.False);
        runtime.AdvanceResources(0);
        var revision = runtime.Revision;
        Assert.That(runtime.TrySpendEnergy(4), Is.True);
        Assert.That(runtime.Energy.Current, Is.Zero);
        Assert.That(runtime.Revision, Is.EqualTo(revision + 1));
        Assert.That(runtime.TrySpendEnergy(4), Is.False);
        Assert.That(runtime.Revision, Is.EqualTo(revision + 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => runtime.TrySpendEnergy(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => runtime.TrySpendEnergy(double.NaN));
        Assert.That(runtime.Revision, Is.EqualTo(revision + 1));
        Assert.That(runtime.Energy.Current, Is.Zero);
    }
}
