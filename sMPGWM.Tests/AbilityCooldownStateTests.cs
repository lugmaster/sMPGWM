using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Tests;

public sealed class AbilityCooldownStateTests
{
    [Test]
    public void RestoredCooldownKeepsDeadlineAndPublishesExpiryOnAnIdleShip()
    {
        var definitions = GameplayTestData.Load();
        using var original = new ShipRuntime(100);
        original.InitializeResources();
        original.StartAbilityCooldown("raiseHealth", 180, 1);
        using var restored = new ShipRuntime(100);
        restored.RestoreState(original.CaptureState(), definitions);
        Assert.That(restored.IsAbilityOnCooldown("raiseHealth", new(Scripts.AbilitySystem.AbilitySourceKind.Equipment, "fixture", 1), 179), Is.True);
        Assert.That(restored.IsAbilityOnCooldown("raiseHealth", new(Scripts.AbilitySystem.AbilitySourceKind.Equipment, "fixture", 1), 180), Is.False);
        Assert.That(restored.IsAbilityOnCooldown("salvageDrones", new(Scripts.AbilitySystem.AbilitySourceKind.Equipment, "fixture", 1), 179), Is.False);
        var changed = 0;
        restored.Changed += () => changed++;
        restored.AdvanceResources(179);
        var before = changed;
        restored.AdvanceResources(180);
        Assert.That(changed, Is.GreaterThan(before));
        Assert.That(restored.AbilityCooldowns, Is.Empty);
    }

    [TestCase("unknown")]
    [TestCase("duplicate")]
    [TestCase("negative")]
    public void InvalidRestoredCooldownLeavesRuntimeUnchanged(string invalid)
    {
        var definitions = GameplayTestData.Load();
        using var source = new ShipRuntime(100);
        source.InitializeResources();
        var cooldowns = invalid switch
        {
            "unknown" => new[] { new AbilityCooldownState("missing", 180, 1) },
            "duplicate" => new[] { new AbilityCooldownState("raiseHealth", 180, 1), new AbilityCooldownState("raiseHealth", 200, 1) },
            _ => new[] { new AbilityCooldownState("raiseHealth", -1, 1) }
        };
        using var restored = new ShipRuntime(100);
        var before = restored.Revision;
        Assert.Throws<ArgumentException>(() => restored.RestoreState(source.CaptureState() with { Cooldowns = cooldowns }, definitions));
        Assert.That(restored.Revision, Is.EqualTo(before));
        Assert.That(restored.AbilityCooldowns, Is.Empty);
    }
}
