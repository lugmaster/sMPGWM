using Godot;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.SensorSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WorldSystem;
using sMPGWM.Tests.Support;
using Array = Godot.Collections.Array;

namespace sMPGWM.Tests.NetworkSystem;

[Category("Godot")]
public sealed class ScannerSummaryTests
{
    [Test]
    public void EnemySummaryRoundTripsBuiltInWeaponWithoutAnEquipmentSlot()
    {
        using var context = new TestWorldContext(new DevelopmentLoadout());
        var target = context.GameWorld.AgentSpawner.Spawn("alien_fighter", Vector2.Zero, 0, 2);
        var summary = new ScannerSummaryService().GetSummary(target);
        Assert.That(summary.Weapons.Length, Is.EqualTo(1));
        Assert.That(summary.Weapons[0].Slot, Is.EqualTo(ScannerWeaponSummary.BuiltInSlot));
        Assert.That(summary.Weapons[0].DefinitionId, Is.EqualTo(target.Definition.Name));
        Assert.That(summary.Weapons[0].DamageSource, Is.EqualTo("laser"));
        Assert.That(summary.Weapons[0].SustainedDps, Is.EqualTo(42).Within(1e-6));
        var abilities = target.Definition.Enemy!.Abilities;
        Assert.That(summary.AbilityDefinitionIds.Length, Is.EqualTo(abilities.Count));
        for (var i = 0; i < abilities.Count; i++)
            Assert.That(summary.AbilityDefinitionIds[i], Is.EqualTo(abilities[i].AbilityId));
        using var payload = ScannerSummaryCodec.Encode(summary);
        Assert.That(ScannerSummaryCodec.TryDecode(payload, GameplayDefinitions.Current, out var decoded), Is.True);
        Assert.That(decoded!.Weapons.ToArray(), Is.EqualTo(summary.Weapons.ToArray()));
    }

    [Test]
    public void SummaryDeduplicatesDefinitionsAndCombinesWeaponGroups()
    {
        using var context = new TestWorldContext(new DevelopmentLoadout());
        context.GameWorld.ApproveSpawn(1, PlayerStartupData.Create());
        var target = context.GameWorld.Players[1].ControlledShip!;
        target.EquipmentController.ApplyWeaponGroupDefinition(["weapon_1"], ["weapon_1"]);
        target.AbilitySelection.Replace([
            new("shieldRecharge", AbilitySourceKind.Equipment, "shield_generator"),
            new("shieldCapacityBoost", AbilitySourceKind.Consumable, "shield_stabilizing_drone"),
            new("shieldRecharge", AbilitySourceKind.Equipment, "shield_generator")]);

        var summary = new ScannerSummaryService().GetSummary(target);
        Assert.That(summary.Weapons.Length, Is.EqualTo(1));
        Assert.That(summary.Weapons[0].Groups, Is.EqualTo(3));
        Assert.That(summary.Weapons[0].SustainedDps, Is.GreaterThan(0));
        Assert.That(summary.AbilityDefinitionIds.ToArray(), Is.EqualTo(new[] { "shieldRecharge" }));
    }

    [Test]
    public void RuntimeOnlyChangesReuseConfigurationSummary()
    {
        using var context = new TestWorldContext(new DevelopmentLoadout());
        context.GameWorld.ApproveSpawn(1, PlayerStartupData.Create());
        var target = context.GameWorld.Players[1].ControlledShip!;
        var service = new ScannerSummaryService();
        var summary = service.GetSummary(target);
        target.ShipRuntime.SetHealthCurrent(target.ShipRuntime.Health.Current - 1);
        Assert.That(service.GetSummary(target), Is.SameAs(summary));
    }

    [Test]
    public void ConfigurationChangesInvalidateCacheAndClearReleasesIt()
    {
        using var context = new TestWorldContext(new DevelopmentLoadout());
        context.GameWorld.ApproveSpawn(1, PlayerStartupData.Create());
        var target = context.GameWorld.Players[1].ControlledShip!;
        target.EquipmentController.ApplyWeaponGroupDefinition(["weapon_1"], ["weapon_1"]);
        target.AbilitySelection.Replace([new("shieldRecharge", AbilitySourceKind.Equipment, "shield_generator")]);
        var service = new ScannerSummaryService();
        var original = service.GetSummary(target);

        target.EquipmentController.ApplyWeaponGroupDefinition([], ["weapon_1"]);
        var equipmentChanged = service.GetSummary(target);
        Assert.That(equipmentChanged.Revision, Is.GreaterThan(original.Revision));
        Assert.That(equipmentChanged.Weapons[0].Groups, Is.EqualTo(2));
        target.AbilitySelection.Replace([]);
        var selectionChanged = service.GetSummary(target);
        Assert.That(selectionChanged.Revision, Is.GreaterThan(equipmentChanged.Revision));
        Assert.That(selectionChanged.AbilityDefinitionIds.Length, Is.Zero);
        service.Clear();
        Assert.That(service.GetSummary(target), Is.Not.SameAs(selectionChanged));
    }

    [Test]
    public void CodecRoundTripPreservesSummaryUsingPackedAbilityIds()
    {
        var summary = new ScannerSummary(7,
            [new ScannerWeaponSummary(7, 3, "vulcan_mk1", 10, "physical")], ["shieldRecharge"]);
        using var payload = ScannerSummaryCodec.Encode(summary);
        Assert.That(payload[2].VariantType, Is.EqualTo(Variant.Type.PackedInt32Array));
        Assert.That(ScannerSummaryCodec.TryDecode(payload, GameplayDefinitions.Current, out var decoded), Is.True);
        Assert.That(decoded!.Revision, Is.EqualTo(summary.Revision));
        Assert.That(decoded.Weapons.ToArray(), Is.EqualTo(summary.Weapons.ToArray()));
        Assert.That(decoded.AbilityDefinitionIds.ToArray(), Is.EqualTo(summary.AbilityDefinitionIds.ToArray()));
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
        using var row = new Array { 7, 3, "vulcan_mk1", 10d, "physical" };
        using var rows = new Array { row };
        using var payload = new Array { 1L, rows, new[] { 0 } };
        switch (fault)
        {
            case "nan": row[3] = double.NaN; break;
            case "negative": row[3] = -1d; break;
            case "slot": row[0] = long.MaxValue; break;
            case "groups": row[1] = 4; break;
            case "weapon": row[2] = "missing"; break;
            case "source": row[4] = "missing"; break;
            case "ability": payload[2] = new[] { "missing" }; break;
            case "ability metadata": using (var metadata = new Array { "shieldRecharge", 1 }) payload[2] = metadata; break;
            case "duplicates": payload[2] = new[] { 0, 0 }; break;
            case "oversized": for (var i = 0; i < ScannerSummaryService.MaximumWeapons; i++) rows.Add(row); break;
            case "revision": payload[0] = 0L; break;
        }
        Assert.That(ScannerSummaryCodec.TryDecode(payload, GameplayDefinitions.Current, out var summary), Is.False);
        Assert.That(summary, Is.Null);
    }
}
