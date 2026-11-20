using Godot;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.SensorSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WorldSystem;
using Array = Godot.Collections.Array;

namespace sMPGWM.Tests.NetworkSystem;

[Category("Godot")]
public sealed class ScannerSummaryTests
{
    [Test]
    public void SummaryCachesConfigurationAndDeduplicatesSelectedDefinitionIds()
    {
        var world = new GameWorld { AuthoritativeItems = true, Loadout = new DevelopmentLoadout() };
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(world);
        try
        {
            world.ApproveSpawn(1, PlayerStartupData.Create());
            var target = world.Players[1].ControlledShip!;
            target.Equipment.ApplyWeaponGroupDefinition(["weapon_1"], ["weapon_1"]);
            target.AbilitySelection.Replace([
                new("shieldCapacityBoost", AbilitySourceKind.Equipment, "shield_generator"),
                new("shieldCapacityBoost", AbilitySourceKind.Grant, "pilot"),
                new("revive", AbilitySourceKind.AllShips, "")]);
            var service = new ScannerSummaryService();
            var summary = service.GetSummary(target);
            Assert.That(summary.Weapons, Has.Length.EqualTo(1));
            Assert.That(summary.Weapons[0].Groups, Is.EqualTo(3));
            Assert.That(summary.Weapons[0].SustainedDps, Is.GreaterThan(0));
            Assert.That(summary.AbilityDefinitionIds, Is.EqualTo(new[] { "shieldCapacityBoost", "revive" }));
            target.Runtime.AdvanceResources(0);
            Assert.That(service.GetSummary(target), Is.SameAs(summary));
            using var payload = ScannerSummaryCodec.Encode(summary);
            Assert.That(payload[2].VariantType, Is.EqualTo(Variant.Type.PackedStringArray));
            Assert.That(ScannerSummaryCodec.TryDecode(payload, GameplayDefinitions.Current, out var decoded), Is.True);
            Assert.That(decoded!.Weapons, Is.EqualTo(summary.Weapons));
            Assert.That(decoded.AbilityDefinitionIds, Is.EqualTo(summary.AbilityDefinitionIds));
            target.Equipment.ApplyWeaponGroupDefinition([], ["weapon_1"]);
            var changed = service.GetSummary(target);
            Assert.That(changed.Revision, Is.GreaterThan(summary.Revision));
            Assert.That(changed.Weapons[0].Groups, Is.EqualTo(2));
            target.AbilitySelection.Replace([]);
            Assert.That(service.GetSummary(target).AbilityDefinitionIds, Is.Empty);
            service.Clear();
            Assert.That(service.GetSummary(target), Is.Not.SameAs(changed));
        }
        finally { world.Clear(); world.Free(); }
    }

    [TestCase("nan")]
    [TestCase("negative")]
    [TestCase("slot")]
    [TestCase("groups")]
    [TestCase("weapon")]
    [TestCase("source")]
    [TestCase("ability")]
    [TestCase("ability metadata")]
    [TestCase("duplicates")]
    [TestCase("oversized")]
    [TestCase("revision")]
    public void MalformedSummariesAreRejected(string fault)
    {
        using var row = new Array { 6, 3, "vulcan_mk1", 10d, "physical" };
        using var rows = new Array { row };
        using var payload = new Array { 1L, rows, new[] { "revive" } };
        switch (fault)
        {
            case "nan": row[3] = double.NaN; break;
            case "negative": row[3] = -1d; break;
            case "slot": row[0] = long.MaxValue; break;
            case "groups": row[1] = 4; break;
            case "weapon": row[2] = "missing"; break;
            case "source": row[4] = "missing"; break;
            case "ability": payload[2] = new[] { "missing" }; break;
            case "ability metadata": using (var metadata = new Array { "revive", 1 }) payload[2] = metadata; break;
            case "duplicates": payload[2] = new[] { "revive", "revive" }; break;
            case "oversized": for (var i = 0; i < 9; i++) rows.Add(row); break;
            case "revision": payload[0] = 0L; break;
        }
        Assert.That(ScannerSummaryCodec.TryDecode(payload, GameplayDefinitions.Current, out var summary), Is.False);
        Assert.That(summary, Is.Null);
    }
}
