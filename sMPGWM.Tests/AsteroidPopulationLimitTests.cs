using Godot;
using sMPGWM.Scripts.AsteroidSystem;
using sMPGWM.Scripts.GameConfigSystem;
using sMPGWM.Scripts.GameplayDataSystem;

namespace sMPGWM.Tests;

[NonParallelizable]
public sealed class AsteroidPopulationLimitTests
{
    private int _previousLimit;

    [SetUp]
    public void CaptureLimit() => _previousLimit = GameConfig.AsteroidMaxInstancesPerField;

    [TearDown]
    public void RestoreLimit() => SetLimit(_previousLimit);

    private static void SetLimit(int value) => typeof(GameConfig)
        .GetProperty(nameof(GameConfig.AsteroidMaxInstancesPerField))!.SetValue(null, value);

    private static AsteroidCatalogue Load(int layers, int minimum, int maximum) => AsteroidCatalogueLoader.Load(source =>
    {
        var document = GameplayTestData.Read(source.DefaultDirectory + source.FileName, source.DefaultDirectory + source.SchemaName);
        if (source != AsteroidCatalogueLoader.FieldSource) return document;
        document["Generation"]!["Layers"] = layers;
        foreach (var field in document["Fields"]!)
        {
            field["AsteroidCount"]!["Min"] = minimum;
            field["AsteroidCount"]!["Max"] = maximum;
        }
        return document;
    }, _ => new Vector2I(4096, 4096));

    [TestCase(1)]
    [TestCase(2)]
    public void AuthoredCountRangeIncludesEveryLayer(int layers)
    {
        var catalogue = Load(layers, 4, 6);
        var minimum = 4 * layers;
        var maximum = 6 * layers;
        foreach (var count in new[] { minimum, maximum })
        {
            var field = new AsteroidFieldRecord(1, 0, Vector2.Zero, count) { Radius = 10000 };
            Assert.DoesNotThrow(() => AsteroidPopulationValidator.ValidateFields(catalogue, [field], count));
        }
        foreach (var count in new[] { minimum - 1, maximum + 1 })
        {
            var field = new AsteroidFieldRecord(1, 0, Vector2.Zero, count) { Radius = 10000 };
            Assert.Throws<ArgumentException>(() => AsteroidPopulationValidator.ValidateFields(catalogue, [field], count));
        }
    }

    [Test]
    public void ConfiguredLimitAdmitsLayeredCountsAboveThePreviousConstant()
    {
        SetLimit(4101);
        var catalogue = Load(2, 2050, 2050);
        var field = new AsteroidFieldRecord(1, 0, Vector2.Zero, 4100) { Radius = 10000 };
        Assert.DoesNotThrow(() => AsteroidPopulationValidator.ValidateFields(catalogue, [field], 4100));
        var session = Guid.NewGuid();
        var collector = new AsteroidBaselineCollector(session, catalogue);
        Assert.That(AsteroidBaselineProtocol.MaxChunks, Is.EqualTo(129), "Partial final chunks must fit the configured limit.");
        Assert.That(collector.Begin(1, AsteroidBaselineProtocol.Version, session, 1, 4100, 129, [field]),
            Is.EqualTo(AsteroidBaselineAdmission.Accepted));
    }

    [Test]
    public void CatalogueRejectsLayeredCountAboveConfiguredLimitBeforeGeneration()
    {
        SetLimit(4099);
        var error = Assert.Throws<CatalogueLoadException>(() => Load(2, 2050, 2050));
        Assert.That(error!.Message, Does.Contain("asteroid_fields.yml").And.Contain("4099"));
    }
}
