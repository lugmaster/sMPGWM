using Godot;
using sMPGWM.Scripts.AsteroidSystem;

namespace sMPGWM.Tests;

public sealed class AsteroidFieldGeneratorTests
{
    private static AsteroidCatalogue Load(Action<Newtonsoft.Json.Linq.JObject>? editFields = null) => AsteroidCatalogueLoader.Load(source =>
    {
        var document = GameplayTestData.Read(source.DefaultDirectory + source.FileName, source.DefaultDirectory + source.SchemaName);
        if (source == AsteroidCatalogueLoader.FieldSource) editFields?.Invoke(document);
        return document;
    }, _ => new Vector2I(4096, 4096));

    [TestCase(0UL)]
    [TestCase(1UL)]
    [TestCase(42UL)]
    [TestCase(123456UL)]
    [TestCase(ulong.MaxValue)]
    public async Task FieldsRespectBoundsCompositionAndOverlap(ulong seed)
    {
        var catalogue = Load();
        var requests = new[] { new AsteroidFieldRequest(1, 0, new Vector2(-600, 360)), new AsteroidFieldRequest(2, 1, new Vector2(1600, 360)) };
        var result = await AsteroidFieldGenerator.GenerateAsync(catalogue, seed, requests, 1, () => Task.CompletedTask);
        Assert.That(result.Instances.Count, Is.InRange(54, 64));
        Assert.That(result.NextInstanceId, Is.EqualTo(result.Instances.Count + 1));
        Assert.That(result.Seed, Is.EqualTo(seed));
        var polygons = new Vector2[result.Instances.Count][];
        for (var i = 0; i < result.Instances.Count; i++)
        {
            var instance = result.Instances[i];
            var appearance = catalogue.Appearances[instance.AppearanceIndex];
            var field = result.Fields[instance.FieldId - 1];
            var preset = catalogue.Fields[field.PresetIndex];
            Assert.That(instance.InstanceId, Is.EqualTo(i + 1));
            Assert.That(instance.Rotation, Is.GreaterThanOrEqualTo(0).And.LessThan((float)Math.Tau));
            Assert.That(appearance.AtlasId, Is.EqualTo(preset.AtlasId));
            Assert.That(appearance.ArchetypeId, Is.EqualTo(preset.ArchetypeId));
            polygons[i] = AsteroidFootprintGeometry.RotatedCells(appearance, instance.Rotation);
            Assert.That(AsteroidFootprintGeometry.InsideDisc(polygons[i], instance.Position, field.Center, preset.Radius), Is.True);
        }
        for (var i = 0; i < result.Instances.Count; i++)
        {
            var total = 0.0;
            var ownArea = polygons[i].Length / 4 * 4096;
            for (var j = 0; j < result.Instances.Count; j++)
            {
                if (i == j) continue;
                var area = AsteroidFootprintGeometry.IntersectionArea(polygons[i], result.Instances[i].Position, polygons[j], result.Instances[j].Position);
                Assert.That(area, Is.LessThanOrEqualTo(0.05 * Math.Min(ownArea, polygons[j].Length / 4 * 4096) + 0.00001));
                total += area;
            }
            Assert.That(total, Is.LessThanOrEqualTo(0.10 * ownArea + 0.00001));
        }
        foreach (var field in result.Fields)
        {
            var plain = 0;
            var resource = 0;
            foreach (var instance in result.Instances)
                if (instance.FieldId == field.FieldId)
                {
                    if (catalogue.Appearances[instance.AppearanceIndex].TypeId == "plain") plain++;
                    else resource++;
                }
            Assert.That(plain, Is.GreaterThan(0));
            Assert.That(resource, Is.GreaterThan(0));
            Assert.That(plain + resource, Is.EqualTo(field.InstanceCount));
        }
        var repeated = await AsteroidFieldGenerator.GenerateAsync(catalogue, seed, requests, 1, () => Task.CompletedTask);
        Assert.That(repeated.Instances, Is.EqualTo(result.Instances));
    }

    [Test]
    public void LShapedCavityDoesNotCountAsOccupied()
    {
        var catalogue = Load();
        AsteroidAppearanceDefinition? triple = null;
        AsteroidAppearanceDefinition? single = null;
        foreach (var appearance in catalogue.Appearances)
        {
            if (appearance.FootprintCells.Count == 3) triple ??= appearance;
            if (appearance.FootprintCells.Count == 1) single ??= appearance;
        }
        var occupied = new HashSet<Vector2I>(triple!.FootprintCells);
        var missing = Vector2.Zero;
        for (var y = 0; y < 2; y++)
            for (var x = 0; x < 2; x++)
                if (!occupied.Contains(new Vector2I(x, y))) missing = new Vector2(x * 64 - 32, y * 64 - 32);
        var left = AsteroidFootprintGeometry.RotatedCells(triple, 0);
        var right = AsteroidFootprintGeometry.RotatedCells(single!, 0);
        Assert.That(AsteroidFootprintGeometry.IntersectionArea(left, Vector2.Zero, right, missing), Is.Zero);
        Assert.That(AsteroidFootprintGeometry.IntersectionArea(right, Vector2.Zero, right, new Vector2(32, 0)), Is.EqualTo(2048));
        Assert.That(AsteroidFootprintGeometry.IntersectionArea(right, Vector2.Zero, right, Vector2.Zero), Is.EqualTo(4096));
    }

    [Test]
    public void ImpossibleFieldFailsWithReproductionDiagnostic()
    {
        var catalogue = Load(document => document["Fields"]![0]!["Placement"]!["Radius"] = 1);
        var error = Assert.ThrowsAsync<InvalidOperationException>(async () => await AsteroidFieldGenerator.GenerateAsync(catalogue, 42,
            new[] { new AsteroidFieldRequest(1, 0, Vector2.Zero) }, 1, () => Task.CompletedTask));
        Assert.That(error!.Message, Does.Contain("seed=42").And.Contain("development_resources").And.Contain("attempts=4").And.Contain("candidates=256"));
    }

    [Test]
    public void CancellationPublishesNoLayout()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        Assert.ThrowsAsync<OperationCanceledException>(async () => await AsteroidFieldGenerator.GenerateAsync(Load(), 42,
            new[] { new AsteroidFieldRequest(1, 0, Vector2.Zero) }, 1, () => Task.CompletedTask, cancellation.Token));
    }
}
