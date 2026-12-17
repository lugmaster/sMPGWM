using Godot;
using sMPGWM.Scripts.AsteroidSystem;
using sMPGWM.Scripts.UniverseSystem;
namespace sMPGWM.Tests;
public sealed class AsteroidFieldGeneratorTests
{
    [TestCase("small")]
    [TestCase("medium")]
    [TestCase("large")]
    public void NativeBudgetsFitMaximumPopulation(string size)
    {
        var preset = UniversePreset.Parse(UniverseSystem.UniverseTestData.ReadPreset(size));
        var catalogue = Load();
        var generation = catalogue.Generation;
        var multiplier = Math.Max(generation.ManyFrequency, Math.Max(generation.NormalFrequency, generation.FewFrequency));
        var systems = 0;
        foreach (var range in preset.Systems) systems += range[1];
        var systemFields = systems * (int)Math.Round(generation.SystemFieldCount.Max * multiplier, MidpointRounding.AwayFromZero);
        var openFields = (int)Math.Ceiling(systems * generation.OpenSpaceFieldsPerSystem * multiplier);
        var maximumBodies = (long)generation.Layers * (systemFields * catalogue.Fields[0].AsteroidCount.Max +
            openFields * catalogue.Fields[1].AsteroidCount.Max);
        var maximumShapes = maximumBodies * 16;
        var configuration = File.ReadAllLines(Path.Combine(GameplayTestData.DirectoryPath, "../../config/config.cfg"));
        int Budget(string key)
        {
            var inAsteroids = false;
            foreach (var line in configuration)
            {
                var text = line.Trim();
                if (text.StartsWith('[')) { inAsteroids = text == "[asteroids]"; continue; }
                if (!inAsteroids) continue;
                var parts = text.Split('=', 2);
                if (parts.Length == 2 && parts[0].Trim() == key) return int.Parse(parts[1].Trim(), System.Globalization.CultureInfo.InvariantCulture);
            }
            throw new InvalidOperationException($"Missing [asteroids] {key}.");
        }
        Assert.Multiple(() =>
        {
            Assert.That(Budget("max_bodies"), Is.GreaterThanOrEqualTo(maximumBodies));
            Assert.That(Budget("max_shapes"), Is.GreaterThanOrEqualTo(maximumShapes));
            Assert.That(sMPGWM.Scripts.GameConfigSystem.GameConfig.AsteroidMaxBodies, Is.EqualTo(Budget("max_bodies")));
            Assert.That(sMPGWM.Scripts.GameConfigSystem.GameConfig.AsteroidMaxShapes, Is.EqualTo(Budget("max_shapes")));
        });
    }

    private static AsteroidCatalogue Load() => AsteroidCatalogueLoader.Load(source =>
        GameplayTestData.Read(source.DefaultDirectory + source.FileName, source.DefaultDirectory + source.SchemaName),
        _ => new Vector2I(4096, 4096));

    private static UniverseManifest Universe(long seed) => new(seed, "test", new Vector2(200000, 200000), new Vector2(100000, 100000),
        0, Array.Empty<UniverseBody>(), new[] { new UniverseSystemDefinition(1, 0, new Vector2(100000, 100000), 40000, UniverseSystemSize.Small) }, Array.Empty<UniverseCelestialDefinition>());

    [TestCase(0L)]
    [TestCase(long.MaxValue)]
    public async Task LayoutsRespectPopulationBoundsAndSeeds(long seed)
    {
        var steps = new List<string>();
        var catalogue = Load();
        var universe = Universe(seed);
        var result = await AsteroidFieldGenerator.GenerateUniverseAsync(catalogue, universe, Array.Empty<AsteroidFieldExclusion>(),
            64 * 1024 * 1024, () => Task.CompletedTask, status: (step, _) => steps.Add(step));
        Assert.That(steps, Does.Contain("Asteroid fields: generating populations"));
        Assert.That(steps, Does.Contain("Asteroid fields: placing field boundaries"));
        Assert.That(steps, Does.Contain("Asteroid fields: placing individual asteroids"));
        Assert.That(steps[^1], Is.EqualTo("Asteroid fields: layouts ready"));
        Assert.DoesNotThrow(() => AsteroidPopulationValidator.Validate(catalogue, result.Fields, result.Instances));
        Assert.That(result.Fields.Count, Is.InRange(5, 8));
        Assert.That(result.Arrangements.Count, Is.EqualTo(result.Fields.Count));
        for (var f = 0; f < result.Fields.Count; f++)
        {
            var field = result.Fields[f];
            var rule = catalogue.Fields[field.PresetIndex];
            Assert.That(field.InstanceCount, Is.InRange(rule.AsteroidCount.Min * catalogue.Generation.Layers, rule.AsteroidCount.Max * catalogue.Generation.Layers));
            Assert.That(field.Radius, Is.GreaterThan(0));
            var bank = result.Arrangements[f];
            var session = Guid.NewGuid();
            var collector = new AsteroidBaselineCollector(session, catalogue);
            var chunkCount = AsteroidBaselineProtocol.ChunkCount(field.InstanceCount);
            Assert.That(collector.Begin(1, AsteroidBaselineProtocol.Version, session, 1, field.InstanceCount, chunkCount, [field]),
                Is.EqualTo(AsteroidBaselineAdmission.Accepted));
            for (var chunk = 0; chunk < chunkCount; chunk++)
            {
                var offset = chunk * AsteroidBaselineProtocol.RowsPerChunk;
                var rows = new AsteroidInstanceRecord[Math.Min(AsteroidBaselineProtocol.RowsPerChunk, field.InstanceCount - offset)];
                for (var i = 0; i < rows.Length; i++) rows[i] = bank.Records[offset + i];
                Assert.That(collector.Chunk(1, session, 1, chunk, rows), Is.EqualTo(chunk == chunkCount - 1
                    ? AsteroidBaselineAdmission.Complete : AsteroidBaselineAdmission.Accepted));
            }
            Assert.That(collector.Completed!.Instances, Is.EqualTo(bank.Records));
            foreach (var record in bank.Records)
            {
                var footprint = AsteroidFootprintGeometry.RotatedCells(catalogue.Appearances[record.AppearanceIndex], record.Rotation);
                Assert.That(AsteroidFootprintGeometry.InsideDisc(footprint, record.Position - field.Center, Vector2.Zero, field.Radius), Is.True);
            }
        }
        var repeated = await AsteroidFieldGenerator.GenerateUniverseAsync(catalogue, universe, Array.Empty<AsteroidFieldExclusion>(),
            64 * 1024 * 1024, () => Task.CompletedTask);
        Assert.That(repeated.Instances, Is.EqualTo(result.Instances));
    }

    [TestCase("count")]
    [TestCase("finite")]
    public void ReplaceablePlacementOutputIsValidatedBeforePublishing(string failure)
    {
        var error = Assert.ThrowsAsync<InvalidOperationException>(async () => await AsteroidFieldGenerator.GenerateUniverseAsync(Load(), Universe(42),
            Array.Empty<AsteroidFieldExclusion>(), 10000000, () => Task.CompletedTask, placement: new InvalidPlacement(failure)));
        Assert.That(error!.Message, Does.Contain("seed=42").And.Contain("field=1"));
    }

    private sealed class InvalidPlacement(string failure) : IAsteroidFieldPlacement
    {
        public Task<Vector2[]> PlaceAsync(AsteroidPlannedInstance[] instances, float radius, ulong seed,
            AsteroidGenerationDefinition settings, Func<Task> yieldToFrame, CancellationToken cancellation)
        {
            var positions = new Vector2[failure == "count" ? instances.Length - 1 : instances.Length];
            if (failure == "finite") positions[0] = new Vector2(float.NaN, 0);
            return Task.FromResult(positions);
        }
    }

    [Test]
    public void IncompatibleParallaxFailsCleanly()
    {
        var universe = UniverseGenerator.Generate(UniversePreset.Parse(UniverseSystem.UniverseTestData.ReadPreset())) with { ParallaxFactor = 0.01f };
        var error = Assert.ThrowsAsync<InvalidOperationException>(async () => await AsteroidFieldGenerator.GenerateUniverseAsync(Load(), universe,
            Array.Empty<AsteroidFieldExclusion>(), 256 * 1024 * 1024, () => Task.CompletedTask));
        Assert.That(error!.Message, Does.Contain("seed=").And.Contain("system=").And.Contain("exclusion=celestial"));
    }

    [Test]
    public async Task EnclosingCircleIsComputedFromFinishedLocalLayout()
    {
        var catalogue = Load();
        var placement = new CompactPlacement();
        var layout = await AsteroidFieldGenerator.GenerateUniverseAsync(catalogue, Universe(42),
            Array.Empty<AsteroidFieldExclusion>(), 64 * 1024 * 1024, () => Task.CompletedTask, placement: placement);
        Assert.That(placement.Calls, Is.EqualTo(layout.Fields.Count));
        foreach (var field in layout.Fields)
        {
            var expected = 0f;
            foreach (var record in layout.Arrangements[field.FieldId - 1].Records)
            {
                Assert.That(record.Position, Is.EqualTo(field.Center + new Vector2(100, 0)));
                var footprint = AsteroidFootprintGeometry.RotatedCells(catalogue.Appearances[record.AppearanceIndex], record.Rotation);
                foreach (var point in footprint) expected = Math.Max(expected, 100 + point.Length());
            }
            Assert.That(field.Radius, Is.EqualTo(expected).Within(0.1));
            foreach (var other in layout.Fields)
                if (field.FieldId != other.FieldId)
                    Assert.That(field.Center.DistanceTo(other.Center), Is.GreaterThan(field.Radius + other.Radius));
        }
        Assert.DoesNotThrow(() => AsteroidPopulationValidator.Validate(catalogue, layout.Fields, layout.Instances));
    }

    private sealed class CompactPlacement : IAsteroidFieldPlacement
    {
        public int Calls { get; private set; }
        public Task<Vector2[]> PlaceAsync(AsteroidPlannedInstance[] instances, float radius, ulong seed,
            AsteroidGenerationDefinition settings, Func<Task> yieldToFrame, CancellationToken cancellation)
        {
            Calls++;
            var positions = new Vector2[instances.Length];
            Array.Fill(positions, new Vector2(100, 0));
            return Task.FromResult(positions);
        }
    }

    [Test]
    public void ImpossibleReservationsFailWithDiagnostic()
    {
        var error = Assert.ThrowsAsync<InvalidOperationException>(async () => await AsteroidFieldGenerator.GenerateUniverseAsync(Load(), Universe(42),
            new[] { new AsteroidFieldExclusion(new Vector2(100000, 100000), 300000, "test reservation") }, 10000000, () => Task.CompletedTask));
        Assert.That(error!.Message, Does.Contain("seed=42").And.Contain("test reservation"));
    }

    [Test]
    public void CancellationPublishesNoLayout()
    {
        using var cancellation = new CancellationTokenSource(); cancellation.Cancel();
        Assert.ThrowsAsync<OperationCanceledException>(async () => await AsteroidFieldGenerator.GenerateUniverseAsync(Load(), Universe(42),
            Array.Empty<AsteroidFieldExclusion>(), 10000000, () => Task.CompletedTask, cancellation.Token));
    }

    [Test]
    public void MemoryBudgetFailsBeforePlacement()
    {
        Assert.ThrowsAsync<InvalidOperationException>(async () => await AsteroidFieldGenerator.GenerateUniverseAsync(Load(), Universe(42),
            Array.Empty<AsteroidFieldExclusion>(), 1, () => Task.CompletedTask));
    }
}
