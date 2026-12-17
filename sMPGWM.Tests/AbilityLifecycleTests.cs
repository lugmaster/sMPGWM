using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.StatSystem;

namespace sMPGWM.Tests;

public sealed class AbilityLifecycleTests
{
    private static ShipRuntime Ship(int faction, double production = 20)
    {
        var ship = new ShipRuntime(200);
        ship.ApplyConfiguration(new ResolvedShipStats(100, 150, 1, 1, 1, 1, 0, 50, 5000, 2000, production, 5, 100)
            { HealthCapacity = 200 }, new(true, false, true, true, true, 1));
        ship.SetFaction(faction);
        ship.InitializeResources();
        return ship;
    }

    [Test]
    public void ThreeInfectionsClampEverySecondAndExpiryDoesNotHeal()
    {
        using var runtime = new AbilityRuntime(GameplayTestData.Load());
        using var caster = Ship(1);
        using var target = Ship(2);
        for (var i = 0; i < 3; i++)
            Assert.That(runtime.Cast("infection", new(caster, target, 360000), 0), Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(target.ResolvedShipStats.Speed, Is.EqualTo(85));
        Assert.That(target.ResolvedShipStats.AfterBurnerSpeed, Is.EqualTo(127.5));
        Assert.That(target.ResolvedShipStats.EnergyProduction, Is.EqualTo(17).Within(1e-8));
        double[] maximum = [200, 188, 176, 164, 160, 200];
        for (var tick = 1; tick <= 300; tick++)
        {
            target.CommitConfiguration(tick);
            target.AdvanceResources(tick);
            Assert.That(target.Health.Capacity, Is.EqualTo(maximum[tick / 60]).Within(1e-8));
        }
        Assert.That(target.Health.Current, Is.EqualTo(160).Within(1e-8));
        Assert.That(target.Conditions, Does.Not.Contain("infected"));
        Assert.That(target.ActiveBehaviours, Is.Empty);
    }

    [Test]
    public void StaggeredStacksReplaceOldestAndRestoreProgressBeforePartialCleanse()
    {
        var data = GameplayTestData.Load();
        using var runtime = new AbilityRuntime(data);
        using var caster = Ship(1);
        using var other = Ship(3);
        using var target = Ship(2);
        for (var i = 0; i < 6; i++)
        {
            target.Expire(i * 30);
            Assert.That(runtime.Cast("infection", new(i % 2 == 0 ? caster : other, target, 0), i * 30),
                Is.EqualTo(AbilityActivationResult.Accepted));
        }
        Assert.That(target.ActiveBehaviours, Has.Count.EqualTo(5));
        Assert.That(target.ActiveBehaviours[0].RuntimeId, Is.EqualTo(2));
        target.Expire(240);
        Assert.That(target.Health.Capacity, Is.EqualTo(160).Within(1e-8));
        using var restored = new ShipRuntime(200);
        restored.ApplyConfiguration(target.BaseStats, target.InstalledShipConfiguration);
        restored.RestoreState(target.CaptureState(), data);
        Assert.That(restored.ActiveBehaviours, Is.EqualTo(target.ActiveBehaviours));
        Assert.That(restored.Health, Is.EqualTo(target.Health));
        Assert.That(runtime.Cast("removeInfection", new(restored, restored, 0), 240), Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(restored.ActiveBehaviours, Has.Count.EqualTo(2));
        Assert.That(restored.ActiveBehaviours[0].RuntimeId, Is.EqualTo(5));
        Assert.That(restored.Health.Capacity, Is.EqualTo(188).Within(1e-8));
        Assert.That(restored.Health.Current, Is.EqualTo(160).Within(1e-8));
        Assert.That(restored.Conditions, Does.Contain("infected"));
    }

    [Test]
    public void ImmunitySuppressesContributionsAndInvulnerabilitySkipsOnlyItsTick()
    {
        var data = GameplayTestData.Load();
        using var runtime = new AbilityRuntime(data);
        using var caster = Ship(1);
        using var target = Ship(2);
        var context = new AbilityActivationContext(caster, target, 0);
        runtime.Cast("infection", context, 0);
        target.Expire(60);
        var immunity = data.Conditions.GetById("infectionImmune");
        target.SetCondition(immunity, true);
        Assert.That(target.Health.Capacity, Is.EqualTo(200));
        Assert.That(target.ResolvedShipStats.Speed, Is.EqualTo(100));
        Assert.That(target.Conditions, Does.Contain("infected"));
        Assert.That(runtime.Cast("infection", context, 75), Is.EqualTo(AbilityActivationResult.BlockedByCondition));
        target.Expire(120);
        target.SetCondition(immunity, false);
        var invulnerable = data.Conditions.GetById("invulnerable");
        target.SetCondition(invulnerable, true);
        target.Expire(180);
        target.SetCondition(invulnerable, false);
        Assert.That(target.Health.Capacity, Is.EqualTo(196));
        target.Expire(240);
        Assert.That(target.Health.Capacity, Is.EqualTo(192));
        target.Expire(300);
        Assert.That(target.Health.Capacity, Is.EqualTo(200));
    }

    [Test]
    public void DisruptionCleanseRestoresEnergyWithoutAStackAndShieldRespectsDowntime()
    {
        using var runtime = new AbilityRuntime(GameplayTestData.Load());
        using var ship = Ship(1);
        using var enemy = Ship(2);
        using var ally = Ship(1);
        var self = new AbilityActivationContext(ship, ship, 0);
        Assert.That(runtime.Cast("removeDisrupted", self, 0), Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(ship.Energy.Current, Is.EqualTo(10));
        runtime.Cast("disrupted", new(enemy, ship, 0), 1);
        Assert.That(runtime.Cast("removeDisrupted", self, 2), Is.EqualTo(AbilityActivationResult.BlockedByCondition));
        Assert.That(runtime.Cast("removeDisrupted", new(ally, ship, 0), 2), Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(ship.Energy.Current, Is.EqualTo(20));
        Assert.That(ship.Conditions, Does.Not.Contain("disrupted"));
        Assert.That(runtime.Cast("shieldRecharge", self, 3), Is.EqualTo(AbilityActivationResult.ShieldUnavailable));
        ship.SetShieldCurrent(0);
        var deadline = ship.ShieldDowntimeDeadline;
        Assert.That(runtime.Cast("shieldRecharge", self, deadline - 1), Is.EqualTo(AbilityActivationResult.ShieldUnavailable));
        ship.Expire(deadline);
        Assert.That(runtime.Cast("shieldRecharge", self, deadline), Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(ship.Shield.Current, Is.EqualTo(25));
    }

    [Test]
    public void PaidSelfRestoreReservesEnergyAndRejectedCleanseRollsBack()
    {
        var data = GameplayTestData.Load();
        using var runtime = new AbilityRuntime(data);
        using var ship = Ship(1);
        for (var tick = 1; tick <= 420; tick++) ship.AdvanceResources(tick);
        var self = new AbilityActivationContext(ship, ship, 0);
        var cleanse = data.Items.GetById("psionic_runtime_remove_infection").Abilities[0];
        var restore = data.Items.GetById("psionic_runtime_remove_disrupted").Abilities[0];
        var before = ship.Revision;
        Assert.That(ship.Energy.Current, Is.EqualTo(100));
        Assert.That(runtime.ActivateEntry(cleanse, self, 420, 10, null, 0), Is.EqualTo(AbilityActivationResult.BlockedByCondition));
        Assert.That(ship.Energy.Current, Is.EqualTo(100));
        Assert.That(ship.Revision, Is.EqualTo(before));
        Assert.That(ship.Deadline(cleanse.AbilityId, 10), Is.Zero);
        Assert.That(runtime.ActivateEntry(restore, self, 420, 11, null, 0), Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(ship.Energy.Current, Is.EqualTo(100));
        Assert.That(ship.Deadline(restore.AbilityId, 11), Is.EqualTo(600));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void OverheatingRunsOnePenaltyOnExpiryOrDepletion(bool deplete)
    {
        using var runtime = new AbilityRuntime(GameplayTestData.Load());
        using var ship = Ship(1);
        var self = new AbilityActivationContext(ship, ship, 0);
        Assert.That(runtime.Cast("overheating", self, 0), Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(runtime.Cast("overheating", self, 1), Is.Not.EqualTo(AbilityActivationResult.Accepted));
        if (deplete) ship.SetStatModifiers(new(StatContributionKind.Equipment, 42),
            [new(ShipStat.EnergyProduction, StatModifierOperation.Increased, -1)]);
        else ship.Expire(300);
        Assert.That(ship.ActiveBehaviours, Has.Count.EqualTo(1));
        Assert.That(ship.ActiveBehaviours[0].DefinitionId, Is.EqualTo("overheatingCooldown"));
        Assert.That(ship.Conditions, Does.Contain("overheated"));
        ship.Expire(ship.ActiveBehaviours[0].Deadline);
        Assert.That(ship.ActiveBehaviours, Is.Empty);
    }

    [Test]
    public void MiningBonusIsCappedAfterUpgradesAndDeathCancelsHooks()
    {
        using var runtime = new AbilityRuntime(GameplayTestData.Load());
        using var ship = Ship(1);
        var self = new AbilityActivationContext(ship, ship, 0);
        runtime.Cast("miningEfficiencyBoost", self, 0);
        Assert.That(ship.MiningEfficiency(65), Is.EqualTo(85).Within(1e-9));
        Assert.That(ship.MiningEfficiency(95), Is.EqualTo(100));
        ship.Expire(600);
        Assert.That(ship.MiningEfficiency(65), Is.EqualTo(65));
        runtime.Cast("overheating", self, 600);
        ship.SetHealthCurrent(0);
        Assert.That(ship.ActiveBehaviours, Is.Empty);
        Assert.That(ship.Conditions, Does.Not.Contain("overheated"));
    }
}
