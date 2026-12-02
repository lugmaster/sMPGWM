using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.StatSystem;

namespace sMPGWM.Tests;

public sealed class SourceBehaviourTests
{
    [Test]
    public void IndependentSourcesAreIdempotentAndRemoveOnlyTheirOwnContribution()
    {
        using var abilities = new AbilityRuntime(GameplayTestData.Load());
        using var ship = Create();
        var first = BehaviourSource.Area(1);
        var second = BehaviourSource.Area(2);
        Assert.That(abilities.ApplySourceBehaviour(ship, "sunExposure", first, 0), Is.EqualTo(AbilityActivationResult.Accepted));
        var revision = ship.Revision;
        abilities.ApplySourceBehaviour(ship, "sunExposure", first, 0);
        Assert.That(ship.Revision, Is.EqualTo(revision));
        abilities.ApplySourceBehaviour(ship, "sunExposure", second, 0);
        Assert.That(ship.ActiveBehaviours.Count, Is.EqualTo(2));
        Assert.That(ship.ActiveBehaviours[0].RuntimeId, Is.Not.EqualTo(ship.ActiveBehaviours[1].RuntimeId));
        Assert.That(ship.Expire(1000), Is.False);
        Assert.That(abilities.RemoveSourceBehaviour(ship, "sunExposure", first), Is.True);
        Assert.That(ship.ActiveBehaviours.Count, Is.EqualTo(1));
        Assert.That(ship.ActiveBehaviours[0].Source, Is.EqualTo(second));
        Assert.That(abilities.RemoveSourceBehaviour(ship, "sunExposure", first), Is.False);
    }

    [Test]
    public void ContinuousDamagePreservesFractionalIntensityAndRejectsDuplicateTicks()
    {
        using var abilities = new AbilityRuntime(GameplayTestData.Load());
        using var ship = Create();
        var source = BehaviourSource.Area(1);
        abilities.ApplySourceBehaviour(ship, "sunExposure", source, 0);
        for (var tick = 1; tick <= 60; tick++)
        {
            ship.CommitConfiguration(tick);
            Assert.That(abilities.AdvanceSourceBehaviour(ship, "sunExposure", source, .5, new(tick)), Is.True);
            Assert.That(abilities.AdvanceSourceBehaviour(ship, "sunExposure", source, .5, new(tick)), Is.False);
        }
        Assert.That(ship.Health.Current, Is.EqualTo(925).Within(1e-10));
        abilities.RemoveSourceBehaviour(ship, "sunExposure", source);
        Assert.That(abilities.AdvanceSourceBehaviour(ship, "sunExposure", source, 1, new(61)), Is.False);
        Assert.Throws<ArgumentOutOfRangeException>(() => abilities.AdvanceSourceBehaviour(ship, "sunExposure", source, double.NaN, new(62)));
    }

    [Test]
    public void DamageUsesShieldAndArmorAndZeroIntensityDoesNotMutateCombatState()
    {
        using var abilities = new AbilityRuntime(GameplayTestData.Load());
        using var ship = Create(1, 100);
        var source = BehaviourSource.Area(1);
        abilities.ApplySourceBehaviour(ship, "sunExposure", source, 0);
        var revision = ship.Revision;
        abilities.AdvanceSourceBehaviour(ship, "sunExposure", source, 0, new(1));
        Assert.That(ship.Revision, Is.EqualTo(revision));
        Assert.That(ship.ShieldDowntimeDeadline, Is.Zero);
        ship.CommitConfiguration(2);
        abilities.AdvanceSourceBehaviour(ship, "sunExposure", source, 1, new(2));
        Assert.That(ship.Shield.Current, Is.Zero);
        Assert.That(ship.Health.Current, Is.EqualTo(999.25).Within(1e-10));
        Assert.That(ship.ShieldDowntimeDeadline, Is.EqualTo(62));
    }

    [Test]
    public void DeathRemovesAllSourcesAndLethalProtectionUsesExistingRules()
    {
        using var abilities = new AbilityRuntime(GameplayTestData.Load());
        using var ship = Create();
        ship.AbilityGrants.SetSource("fixture", new[] { "onDeathFailSafe" });
        Assert.That(abilities.Activate("onDeathFailSafe", new(ship, ship, 0), 0), Is.EqualTo(AbilityActivationResult.Accepted));
        var source = BehaviourSource.Area(1);
        abilities.ApplySourceBehaviour(ship, "sunExposure", source, 0);
        ship.SetHealthCurrent(1);
        abilities.AdvanceSourceBehaviour(ship, "sunExposure", source, 1, new(1));
        Assert.That(ship.Health.Current, Is.EqualTo(100));
        Assert.That(ship.ActiveBehaviours.Count, Is.EqualTo(1));
        ship.SetHealthCurrent(1);
        abilities.AdvanceSourceBehaviour(ship, "sunExposure", source, 1, new(2));
        Assert.That(ship.IsAlive, Is.False);
        Assert.That(ship.ActiveBehaviours, Is.Empty);
        Assert.That(abilities.AdvanceSourceBehaviour(ship, "sunExposure", source, 1, new(3)), Is.False);
    }

    [Test]
    public void RestoreRetainsSourcesAndDoesNotRepeatTheCompletedTick()
    {
        var data = GameplayTestData.Load();
        using var abilities = new AbilityRuntime(data);
        using var ship = Create();
        var source = BehaviourSource.Area(1);
        abilities.ApplySourceBehaviour(ship, "sunExposure", source, 0);
        ship.CommitConfiguration(1);
        abilities.AdvanceSourceBehaviour(ship, "sunExposure", source, 1, new(1));
        var saved = ship.CaptureState();
        using var restored = Create(initialize: false);
        restored.RestoreState(saved, data);
        Assert.That(restored.ActiveBehaviours, Is.EqualTo(ship.ActiveBehaviours));
        Assert.That(abilities.AdvanceSourceBehaviour(restored, "sunExposure", source, 1, new(1)), Is.False);
        restored.CommitConfiguration(2);
        Assert.That(abilities.AdvanceSourceBehaviour(restored, "sunExposure", source, 1, new(2)), Is.True);
        Assert.That(restored.Health.Current, Is.EqualTo(995));
    }

    [Test]
    public void DamageRateComesFromYamlAndInvalidSourcesAreRejected()
    {
        var data = GameplayTestData.Load(edit: (file, document) =>
        {
            if (file == "behaviour_definitions.yml")
                GameplayTestData.Find((JArray)document["BehaviourDefinitions"]!, "sunExposure")["ContinuousDamage"]!["DamagePerSecond"] = 60;
        });
        using var abilities = new AbilityRuntime(data);
        using var ship = Create();
        Assert.That(abilities.ApplySourceBehaviour(ship, "sunExposure", BehaviourSource.Area(0), 0), Is.EqualTo(AbilityActivationResult.InvalidGameplayValues));
        var source = BehaviourSource.Area(1);
        abilities.ApplySourceBehaviour(ship, "sunExposure", source, 0);
        abilities.AdvanceSourceBehaviour(ship, "sunExposure", source, 1, new(1));
        Assert.That(ship.Health.Current, Is.EqualTo(999));
        Assert.Catch<ArgumentException>(() => GameplayTestData.Load(edit: (file, document) =>
        {
            if (file == "behaviour_definitions.yml")
                GameplayTestData.Find((JArray)document["BehaviourDefinitions"]!, "sunExposure")["ContinuousDamage"]!["DamageSourceId"] = "missing";
        }));
    }

    private static ShipRuntime Create(double shield = 0, double armor = 0, bool initialize = true)
    {
        var ship = new ShipRuntime(1000);
        ship.ApplyConfiguration(new ResolvedShipStats(0, 0, 0, 0, 0, 1, armor, shield, 1000, 1000, 120, 0, 100)
            { HealthCapacity = 1000 }, new(false, true, true, true, true, false, 1));
        if (initialize) ship.InitializeResources();
        return ship;
    }
}
