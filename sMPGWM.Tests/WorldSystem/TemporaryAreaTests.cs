using Godot;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WorldSystem;
using sMPGWM.Tests.Support;

namespace sMPGWM.Tests.WorldSystem;

[Category("Godot")]
public sealed class TemporaryAreaTests
{
    private static void Tick(GameWorld world, AbilityRuntime abilities, long tick)
    {
        foreach (var ship in world.Ships) ship.ShipRuntime.CommitConfiguration(tick);
        AreaEffectSimulation.StepTemporary(world, abilities, tick);
    }

    private static void Boost(ShipController ship, AbilityRuntime abilities, long tick)
    {
        Assert.That(abilities.GameplayCatalogues.AbilityDefinitions.TryGetBehaviour("energyProductionSurge", out var boost), Is.True);
        Assert.That(ship.ShipRuntime.ApplyBehaviour(boost, tick, abilities.NextIdentity(), out _), Is.True);
        Assert.That(ship.ShipRuntime.ResolvedShipStats.EnergyProduction, Is.EqualTo(ship.Definition.Enemy!.Stats.EnergyProduction * 1.25));
    }

    [Test]
    public void OverlapLateEntryAndReentryShareOneStatusAndStripOnlyOnFirstApplication()
    {
        using var context = new TestWorldContext();
        var world = context.GameWorld;
        var data = GameplayDefinitions.Current;
        using var abilities = new AbilityRuntime(data);
        var caster = world.AgentSpawner.Spawn("alien_fighter", Vector2.Zero, 0, 1);
        var target = world.AgentSpawner.Spawn("alien_fighter", new(500, 0), 0, 2);
        var runtime = target.ShipRuntime;
        var baseline = target.Definition.Enemy!.Stats;
        var drained = baseline.EnergyStorage * .5;
        var effect = (CreateAreaEffect)data.Effects.GetById("psionic_drain");
        world.CreateArea(effect, Vector2.Zero, caster, abilities.NextIdentity(), 0, data, TargetCategories.Enemy);
        Tick(world, abilities, 1);
        Assert.That(runtime.ActiveBehaviours, Is.Empty);
        Assert.That(caster.ShipRuntime.ActiveBehaviours, Is.Empty);
        Boost(target, abilities, 2);
        target.GlobalPosition = new(50, 0);
        Tick(world, abilities, 2);
        Assert.That(runtime.ResolvedShipStats.EnergyProduction, Is.EqualTo(baseline.EnergyProduction));
        Assert.That(runtime.Energy.Capacity, Is.EqualTo(drained));
        Assert.That(runtime.Energy.Current, Is.EqualTo(drained));
        var original = runtime.ActiveBehaviours[0].RuntimeId;
        Boost(target, abilities, 3);
        world.CreateArea(effect, new(200, 0), caster, abilities.NextIdentity(), 3, data, TargetCategories.Enemy);
        Tick(world, abilities, 3);
        Assert.That(runtime.ActiveBehaviours, Has.Count.EqualTo(2));
        Assert.That(runtime.Energy.Capacity, Is.EqualTo(drained));
        target.GlobalPosition = new(350, 0);
        Tick(world, abilities, 4);
        Assert.That(runtime.ActiveBehaviours[0].FadeDeadline, Is.Zero);
        target.GlobalPosition = new(500, 0);
        Tick(world, abilities, 5);
        Assert.That(runtime.ActiveBehaviours[0].FadeDeadline, Is.EqualTo(65));
        Tick(world, abilities, 35);
        Assert.That(runtime.Energy.Capacity, Is.EqualTo(baseline.EnergyStorage * .75));
        Assert.That(runtime.Energy.Current, Is.EqualTo(drained));
        target.GlobalPosition = new(350, 0);
        Tick(world, abilities, 36);
        Assert.That(runtime.Energy.Capacity, Is.EqualTo(drained));
        Assert.That(runtime.ActiveBehaviours[0].RuntimeId, Is.EqualTo(original));
        Assert.That(runtime.ActiveBehaviours[0].FadeDeadline, Is.Zero);
        Assert.That(runtime.ResolvedShipStats.EnergyProduction, Is.EqualTo(baseline.EnergyProduction * 1.25));
        Tick(world, abilities, 300);
        Assert.That(world.Areas, Has.Count.EqualTo(1));
        Assert.That(runtime.ActiveBehaviours[0].FadeDeadline, Is.Zero);
        Tick(world, abilities, 303);
        Assert.That(world.Areas, Is.Empty);
        Assert.That(runtime.ActiveBehaviours[0].FadeDeadline, Is.EqualTo(363));
        Tick(world, abilities, 363);
        Assert.That(runtime.Energy.Capacity, Is.EqualTo(baseline.EnergyStorage));
        Assert.That(runtime.Energy.Current, Is.EqualTo(drained));
        Assert.That(runtime.ActiveBehaviours, Is.Empty);
    }

    [Test]
    public void OverlappingCloudsFromDifferentSourcesHaveIndependentPurgesAndFades()
    {
        using var context = new TestWorldContext();
        var world = context.GameWorld;
        var data = GameplayDefinitions.Current;
        using var abilities = new AbilityRuntime(data);
        var caster = world.AgentSpawner.Spawn("alien_fighter", Vector2.Zero, 0, 1);
        var target = world.AgentSpawner.Spawn("alien_fighter", new(100, 0), 0, 2);
        var ship = target.ShipRuntime;
        var effect = (CreateAreaEffect)data.Effects.GetById("psionic_drain");
        var ability = data.AbilityDefinitions.GetById("psionic_drain");
        var ally = world.AgentSpawner.Spawn("alien_fighter", new(500, 0), 0, 2).ShipRuntime;
        world.CreateArea(effect, Vector2.Zero, caster, abilities.NextIdentity(), 0, data, TargetCategories.Enemy,
            EffectSource.Runtime, ability);
        world.CreateArea(effect, new(200, 0), caster, abilities.NextIdentity(), 0, data, TargetCategories.Enemy,
            EffectSource.Equipment, ability);
        Tick(world, abilities, 1);
        Assert.That(ship.ActiveBehaviours, Has.Count.EqualTo(2));
        var active = ship.ActiveBehaviours[1];
        Assert.That(active.SourceId, Is.EqualTo(EffectSource.Equipment));
        Assert.That(abilities.Cast("purge", new(ally, ship, 0), 1), Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(ship.ActiveBehaviours, Has.Count.EqualTo(1));
        Assert.That(ship.ActiveBehaviours[0], Is.EqualTo(active));
        target.GlobalPosition = new(-50, 0);
        Tick(world, abilities, 2);
        Assert.That(ship.ActiveBehaviours[0].RuntimeId, Is.EqualTo(active.RuntimeId));
        Assert.That(ship.ActiveBehaviours[0].FadeDeadline, Is.EqualTo(62));
        Assert.That(ship.ActiveBehaviours[1].SourceId, Is.EqualTo(EffectSource.Runtime));
        target.GlobalPosition = new(-300, 0);
        Tick(world, abilities, 3);
        Assert.That(abilities.Cast("purge", new(ally, ship, 0), 3), Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(ship.ActiveBehaviours, Has.Count.EqualTo(1));
        Tick(world, abilities, 62);
        Assert.That(ship.ActiveBehaviours, Is.Empty);
    }

    [Test]
    public void IndependentCloudsKeepNewestFieldsPerSourceAndFadeIndividually()
    {
        using var context = new TestWorldContext();
        var world = context.GameWorld;
        var data = GameplayDefinitions.Current;
        using var abilities = new AbilityRuntime(data);
        var caster = world.AgentSpawner.Spawn("alien_fighter", Vector2.Zero, 0, 1);
        var target = world.AgentSpawner.Spawn("alien_fighter", new(100, 0), 0, 2);
        var effect = (CreateAreaEffect)data.Effects.GetById("psionic_drain");
        var ability = data.AbilityDefinitions.GetById("psionic_drain") with
        {
            StackingPolicy = new(MaxStacks: 2)
        };
        for (var i = 0; i < 3; i++)
            world.CreateArea(effect, new(i * 100, 0), caster, abilities.NextIdentity(), 0, data,
                TargetCategories.Enemy, EffectSource.Runtime, ability);
        world.CreateArea(effect, Vector2.Zero, caster, abilities.NextIdentity(), 0, data,
            TargetCategories.Enemy, EffectSource.Weapon, ability);
        Tick(world, abilities, 1);
        var sequence = abilities.CaptureSequence();
        Tick(world, abilities, 2);
        var active = target.ShipRuntime.ActiveBehaviours;
        Assert.That(abilities.CaptureSequence(), Is.EqualTo(sequence));
        Assert.That(active, Has.Count.EqualTo(3));
        Assert.That(active[0].Source.Index, Is.EqualTo(world.Areas[1].Id));
        Assert.That(active[1].Source.Index, Is.EqualTo(world.Areas[2].Id));
        Assert.That(active[2].Source.Index, Is.EqualTo(world.Areas[3].Id));
        target.GlobalPosition = new(350, 0);
        Tick(world, abilities, 3);
        Assert.That(active[0].FadeDeadline, Is.EqualTo(63));
        Assert.That(active[1].FadeDeadline, Is.Zero);
        Assert.That(active[2].FadeDeadline, Is.EqualTo(63));
        Tick(world, abilities, 63);
        Assert.That(active, Has.Count.EqualTo(1));
    }

    [Test]
    public void PointAreaSeparatesCasterFromAlliesAndReevaluatesNeutralCoverage()
    {
        using var context = new TestWorldContext();
        var world = context.GameWorld;
        var data = GameplayDefinitions.Current;
        using var abilities = new AbilityRuntime(data);
        var caster = world.AgentSpawner.Spawn("alien_fighter", Vector2.Zero, 0, 1);
        var ally = world.AgentSpawner.Spawn("alien_fighter", new(50, 0), 0, 1);
        var target = world.AgentSpawner.Spawn("alien_fighter", new(100, 0), 0, 2);
        var effect = (CreateAreaEffect)data.Effects.GetById("psionic_drain");
        world.CreateArea(effect, Vector2.Zero, caster, abilities.NextIdentity(), 0, data, TargetCategories.Self | TargetCategories.Neutral);
        Tick(world, abilities, 1);
        Assert.That(caster.ShipRuntime.ActiveBehaviours, Has.Count.EqualTo(1));
        Assert.That(ally.ShipRuntime.ActiveBehaviours, Is.Empty);
        Assert.That(target.ShipRuntime.ActiveBehaviours, Is.Empty);
        target.ShipRuntime.SetFaction(0);
        Tick(world, abilities, 2);
        Assert.That(target.ShipRuntime.ActiveBehaviours, Has.Count.EqualTo(1));
        target.ShipRuntime.SetFaction(1);
        Tick(world, abilities, 3);
        Assert.That(target.ShipRuntime.ActiveBehaviours[0].FadeDeadline, Is.Positive);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void RestoreCoveredAndFadingShipsWithoutReplayingHooks(bool fading)
    {
        using var context = new TestWorldContext();
        using var restoredContext = new TestWorldContext();
        var world = context.GameWorld;
        var restored = restoredContext.GameWorld;
        var data = GameplayDefinitions.Current;
        using var abilities = new AbilityRuntime(data);
        using var resumed = new AbilityRuntime(data);
        var caster = world.AgentSpawner.Spawn("alien_fighter", Vector2.Zero, 0, 1);
        var target = world.AgentSpawner.Spawn("alien_fighter", new(50, 0), 0, 2);
        var effect = (CreateAreaEffect)data.Effects.GetById("psionic_drain");
        world.CreateArea(effect, Vector2.Zero, caster, abilities.NextIdentity(), 0, data, TargetCategories.Enemy);
        Tick(world, abilities, 1);
        Boost(target, abilities, 2);
        if (fading) target.GlobalPosition = new(500, 0);
        Tick(world, abilities, 2);
        Tick(world, abilities, 32);
        var state = world.CaptureState(32, abilities.CaptureSequence());
        Tick(world, abilities, 300);
        if (!fading)
        {
            using var invalidContext = new TestWorldContext();
            var invalid = new RestoredWorldState(32, state.AbilitySequence, state.NextSpawnIndex, state.Ships,
                state.Players, areas: [state.Areas.Span[0] with { Centre = new(1000, 0) }], areaRevision: state.AreaRevision);
            Assert.Throws<ArgumentException>(() => invalidContext.GameWorld.RestoreState(invalid));
        }
        restored.RestoreState(state);
        resumed.RestoreSequence(state.AbilitySequence);
        var replica = restored.Entities[target.EntityId];
        var baseline = target.Definition.Enemy!.Stats;
        Assert.That(restored.Areas, Has.Count.EqualTo(1));
        Assert.That(restored.Areas[0].Deadline, Is.EqualTo(300));
        Assert.That(restored.Areas[0].CasterId, Is.EqualTo(caster.EntityId));
        Assert.That(restored.AreaRevision, Is.EqualTo(state.AreaRevision));
        Assert.That(replica.ShipRuntime.Energy.Capacity, Is.EqualTo(baseline.EnergyStorage * (fading ? .75 : .5)));
        Assert.That(replica.ShipRuntime.Energy.Current, Is.EqualTo(baseline.EnergyStorage * .5));
        replica.GlobalPosition = new(50, 0);
        Tick(restored, resumed, 33);
        Assert.That(resumed.CaptureSequence(), Is.EqualTo(state.AbilitySequence));
        Assert.That(replica.ShipRuntime.ResolvedShipStats.EnergyProduction, Is.EqualTo(baseline.EnergyProduction * 1.25));
        Assert.That(replica.ShipRuntime.Energy.Capacity, Is.EqualTo(baseline.EnergyStorage * .5));
        Tick(restored, resumed, 300);
        Assert.That(restored.Areas, Is.Empty);
    }

    [Test]
    public void ImmunityBlocksNewCoverageAndClientsCannotAdvanceClouds()
    {
        using var context = new TestWorldContext();
        var world = context.GameWorld;
        var data = GameplayDefinitions.Current;
        using var abilities = new AbilityRuntime(data);
        var caster = world.AgentSpawner.Spawn("alien_fighter", Vector2.Zero, 0, 1);
        var target = world.AgentSpawner.Spawn("alien_fighter", new(50, 0), 0, 2);
        var effect = (CreateAreaEffect)data.Effects.GetById("psionic_drain");
        world.CreateArea(effect, Vector2.Zero, caster, abilities.NextIdentity(), 0, data, TargetCategories.Enemy);
        var immunity = data.Conditions.GetById("malfunctionImmune");
        target.ShipRuntime.SetCondition(immunity, true);
        Tick(world, abilities, 1);
        Assert.That(target.ShipRuntime.ActiveBehaviours, Is.Empty);
        target.ShipRuntime.SetCondition(immunity, false);
        world.AuthoritativeItems = false;
        AreaEffectSimulation.StepTemporary(world, abilities, 2);
        AreaEffectSimulation.StepTemporary(world, abilities, 300);
        Assert.That(world.Areas, Has.Count.EqualTo(1));
        Assert.That(target.ShipRuntime.ActiveBehaviours, Is.Empty);
        world.AuthoritativeItems = true;
        Tick(world, abilities, 3);
        Assert.That(target.ShipRuntime.Energy.Capacity, Is.EqualTo(target.Definition.Enemy!.Stats.EnergyStorage * .5));
    }
}
