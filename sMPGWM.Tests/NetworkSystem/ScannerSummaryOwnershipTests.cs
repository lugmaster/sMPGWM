using sMPGWM.Scripts.SensorSystem;

namespace sMPGWM.Tests.NetworkSystem;

public sealed class ScannerSummaryOwnershipTests
{
    [Test]
    public void MutatingConstructionArraysCannotChangePublishedSummary()
    {
        var weapons = new[] { new ScannerWeaponSummary(6, 1, "weapon", 10, "physical") };
        var abilities = new[] { "shieldRecharge" };
        var summary = new ScannerSummary(1, weapons, abilities);

        weapons[0] = weapons[0] with { SustainedDps = 999 };
        abilities[0] = "changed";

        Assert.That(summary.Weapons[0].SustainedDps, Is.EqualTo(10));
        Assert.That(summary.AbilityDefinitionIds[0], Is.EqualTo("shieldRecharge"));
        Assert.That(summary.Revision, Is.EqualTo(1));
    }
}
