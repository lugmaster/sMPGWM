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
        original.StartAbilityCooldown("heal", 180);
        using var restored = new ShipRuntime(100);
        restored.RestoreState(original.CaptureState(), definitions);
        Assert.That(restored.IsAbilityOnCooldown("heal", 179), Is.True);
        Assert.That(restored.IsAbilityOnCooldown("heal", 180), Is.False);
        Assert.That(restored.IsAbilityOnCooldown("revive", 179), Is.False);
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
            "unknown" => new[] { new AbilityCooldownState("missing", 180) },
            "duplicate" => new[] { new AbilityCooldownState("heal", 180), new AbilityCooldownState("heal", 200) },
            _ => new[] { new AbilityCooldownState("heal", -1) }
        };
        using var restored = new ShipRuntime(100);
        var before = restored.Revision;
        Assert.Throws<ArgumentException>(() => restored.RestoreState(source.CaptureState() with { Cooldowns = cooldowns }, definitions));
        Assert.That(restored.Revision, Is.EqualTo(before));
        Assert.That(restored.AbilityCooldowns, Is.Empty);
    }
}
