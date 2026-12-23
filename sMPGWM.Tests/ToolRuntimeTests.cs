using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.StatSystem;
using sMPGWM.Scripts.ToolSystem;

namespace sMPGWM.Tests;

public sealed class ToolRuntimeTests
{
    [Test]
    public void PulseCooldownSurvivesReleaseAndStateRestoration()
    {
        var state = new ToolRuntimeState();
        Assert.That(state.TryPulse(10, .5), Is.True);
        Assert.That(state.TryPulse(11, .5), Is.False);
        var restored = new ToolRuntimeState();
        restored.Restore(state.NextPulseTick, state.Sequence);
        Assert.That(restored.TryPulse(39, .5), Is.False);
        Assert.That(restored.TryPulse(40, .5), Is.True);
        Assert.That(restored.Sequence, Is.EqualTo(2));
        Assert.That(restored.NextPulseTick, Is.EqualTo(70));
    }

    [Test]
    public void RepairRequiresAbsentProtectionAndNeverRevivesOrOverfills()
    {
        using var target = ShipRuntimeFixture.WithCombatSystems();
        target.SetHealthCurrent(90);
        Assert.That(target.Repair(3), Is.Zero);
        target.SetShieldCurrent(0);
        Assert.That(target.Repair(3), Is.EqualTo(3));
        Assert.That(target.Health.Current, Is.EqualTo(93));
        Assert.That(target.Repair(30), Is.EqualTo(7));
        Assert.That(target.Health.Current, Is.EqualTo(100));
        target.SetHealthCurrent(0);
        Assert.That(target.Repair(30), Is.Zero);
        Assert.That(target.IsAlive, Is.False);
    }

    [Test]
    public void HeldToolDemandDrainsContinuouslyAndDoesNotOscillateWhileDepleted()
    {
        using var runtime = new ShipRuntime();
        runtime.ApplyTestStats(new ResolvedShipStats(0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 60, 0, 10), 1);
        runtime.InitializeResources();
        for (var tick = 0; tick < 10; tick++) runtime.AdvanceResources(tick);
        runtime.ApplyTestStats(runtime.BaseStats with { EnergyProduction = 1 }, 1);
        runtime.SetTools(true, false, 3);
        for (var tick = 10; tick < 40; tick++) runtime.AdvanceResources(tick);
        Assert.That(runtime.Energy.Current, Is.EqualTo(9).Within(.000001));
        for (var tick = 40; tick < 400; tick++) runtime.AdvanceResources(tick);
        Assert.That(runtime.EnergyDepleted, Is.True);
        Assert.That(runtime.Energy.Current, Is.Zero);
        var saved = runtime.CaptureState();
        Assert.That(saved.ToolEnergyConsumption, Is.Zero);
        Assert.That(saved.Hightech.MiningActive, Is.False);
        Assert.That(saved.Conditions, Does.Not.Contain("energyDepleted"));
        Assert.That(runtime.Conditions, Does.Contain("energyDepleted"));
        runtime.ShutDownTools();
        Assert.That(runtime.EnergyDepleted, Is.False);
        runtime.AdvanceResources(400);
        Assert.That(runtime.Energy.Current, Is.GreaterThan(0));
    }

    [Test]
    public void ResourceSyncIncludesHeldToolDemandWhenValidatingPower()
    {
        using var runtime = new ShipRuntime();
        runtime.ApplyTestStats(new ResolvedShipStats(0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1, 0, 10), 1);
        runtime.InitializeResources();
        Assert.That(runtime.TrySpendEnergy(runtime.Energy.Capacity), Is.True);
        runtime.SetTools(true, false, 2);
        var update = new ShipResourceUpdate(runtime.Revision + 1, 0, 0, runtime.ConfigurationRevision,
            1, 0, true, false, false, 0) { ToolEnergyConsumption = 2 };
        Assert.That(runtime.ValidResources(update), Is.True);
        Assert.That(runtime.ValidResources(update with { ToolEnergyConsumption = 0 }), Is.False);
    }
}
