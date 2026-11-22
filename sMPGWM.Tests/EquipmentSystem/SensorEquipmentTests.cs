using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.ItemSystem;

namespace sMPGWM.Tests.EquipmentSystem;

public sealed class SensorEquipmentTests
{
    [Test]
    public void LegacyDefaultRestorationAppendsEmptySensorsAndPreservesItemsAndMetadata()
    {
        var slots = new ItemEntity?[15];
        var engine = new EngineItemDefinition("engine", "Engine", "engine", "", false, 1, null!)
        { CategoryId = "engine", Mass = 1, Speed = 10, AfterBurnerSpeed = 0, RotationSpeed = 0,
            Acceleration = 0, AfterBurnerAcceleration = 0, EnergyConsumption = 1 };
        slots[0] = new(ItemEntityId.FromNetwork(42), engine, 1);
        var old = new ItemContainerState(new ItemContainerId(41), 7, 0, slots);
        var migrated = EquipmentRestoration.MigrateLegacyDefaultLayout(old, EquipmentSlotDefinition.Defaults);
        Assert.That(migrated.Id, Is.EqualTo(old.Id));
        Assert.That(migrated.Revision, Is.EqualTo(old.Revision));
        Assert.That(migrated.GrowthChunk, Is.Zero);
        Assert.That(migrated.Slots.Count, Is.EqualTo(EquipmentSlotDefinition.Defaults.Count));
        Assert.That(migrated.Slots[0]!.Id, Is.EqualTo(slots[0]!.Id));
        Assert.That(migrated.Slots[0]!.ItemDefinition, Is.SameAs(engine));
        for (var i = 1; i < migrated.Slots.Count; i++) Assert.That(migrated.Slots[i], Is.Null);
        Assert.That(old.Slots.Count, Is.EqualTo(15));
    }

    [TestCase(14)]
    [TestCase(16)]
    [TestCase(18)]
    public void OtherLayoutsAreNotSilentlyResized(int count)
    {
        var state = new ItemContainerState(new ItemContainerId(1), 0, 0, new ItemEntity?[count]);
        Assert.That(EquipmentRestoration.MigrateLegacyDefaultLayout(state, EquipmentSlotDefinition.Defaults), Is.SameAs(state));
    }

    [Test]
    public void LegacyLengthWithDifferentSlotContentsCannotMasqueradeAsDefaultLayout()
    {
        var slots = new ItemEntity?[15];
        var radar = new RadarItemDefinition("radar", "Radar", "radar", "", false, 1, null!)
            { CategoryId = "radar", Mass = 1, Radius = 100, EnergyConsumption = 25 };
        slots[0] = new(ItemEntityId.FromNetwork(2), radar, 1);
        var state = new ItemContainerState(new ItemContainerId(1), 0, 0, slots);
        Assert.Throws<ArgumentException>(() => EquipmentRestoration.MigrateLegacyDefaultLayout(state, EquipmentSlotDefinition.Defaults));
    }

    [Test]
    public void MigrationDoesNotApplyToCustomDestinationLayout()
    {
        var definitions = new EquipmentSlotDefinition[17];
        for (var i = 0; i < definitions.Length; i++) definitions[i] = EquipmentSlotDefinition.Defaults[i];
        definitions[0] = new("other_engine", "Engine", "engine");
        var state = new ItemContainerState(new ItemContainerId(1), 0, 0, new ItemEntity?[15]);
        Assert.That(EquipmentRestoration.MigrateLegacyDefaultLayout(state, definitions), Is.SameAs(state));
    }

    [TestCase(double.NaN)]
    [TestCase(double.PositiveInfinity)]
    [TestCase(double.NegativeInfinity)]
    [TestCase(-1)]
    public void SensorRadiusMustRemainFiniteAndNonnegativeWhenCopied(double radius)
    {
        var radar = new RadarItemDefinition("radar", "Radar", "radar", "", false, 1, null!)
            { Mass = 1, Radius = 0, EnergyConsumption = 25 };
        var scanner = new ScannerItemDefinition("scanner", "Scanner", "scanner", "", false, 1, null!)
            { Mass = 1, Radius = double.MaxValue, EnergyConsumption = 25 };
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = radar with { Radius = radius });
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = scanner with { Radius = radius });
    }
}
