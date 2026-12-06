using Godot;
using sMPGWM.Scripts.AsteroidSystem;
using sMPGWM.Scripts.UniverseSystem;
namespace sMPGWM.Tests;
public sealed class AsteroidFieldGeneratorTests
{
    [TestCase("small", 0)]
    [TestCase("small", 1)]
    [TestCase("small", 2)]
    [TestCase("medium", 0)]
    [TestCase("medium", 1)]
    [TestCase("medium", 2)]
    [TestCase("large", 0)]
    [TestCase("large", 1)]
    [TestCase("large", 2)]
    public void BundledNativeBudgetsFitEntireMaximumPopulation(string size, int frequency)
    {
        var preset = UniversePreset.Parse(UniverseSystem.UniverseTestData.ReadPreset(size));
        var catalogue = Load();
        var generation = catalogue.Generation;
        var multiplier = frequency switch { 0 => generation.FewFrequency, 1 => generation.NormalFrequency, _ => generation.ManyFrequency };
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
        TestContext.Out.WriteLine($"{size}, frequency={frequency}: at most {maximumBodies} bodies / {maximumShapes} shape nodes, independent of seed, layout and observer positions.");
        Assert.Multiple(() =>
        {
            Assert.That(Budget("max_bodies"), Is.GreaterThanOrEqualTo(maximumBodies));
            Assert.That(Budget("max_shapes"), Is.GreaterThanOrEqualTo(maximumShapes));
            Assert.That(sMPGWM.Scripts.GameConfigSystem.GameConfig.AsteroidMaxBodies, Is.EqualTo(Budget("max_bodies")));
            Assert.That(sMPGWM.Scripts.GameConfigSystem.GameConfig.AsteroidMaxShapes, Is.EqualTo(Budget("max_shapes")));
        });
    }

    private static AsteroidCatalogue Load(Action<Newtonsoft.Json.Linq.JObject>? edit = null) => AsteroidCatalogueLoader.Load(source =>
    {
        var document = GameplayTestData.Read(source.DefaultDirectory + source.FileName, source.DefaultDirectory + source.SchemaName);
        if (source == AsteroidCatalogueLoader.FieldSource) edit?.Invoke(document);
        return document;
    }, _ => new Vector2I(4096, 4096));

    private static UniverseManifest Universe(long seed) => new(seed, "test", new Vector2(200000, 200000), new Vector2(100000, 100000),
        0, Array.Empty<UniverseBody>(), new[] { new UniverseSystemDefinition(1, 0, new Vector2(100000, 100000), 40000, UniverseSystemSize.Small) }, Array.Empty<UniverseCelestialDefinition>());

    [TestCase(0L)]
    [TestCase(42L)]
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

    [TestCase("small")]
    [TestCase("medium")]
    [TestCase("large")]
    public async Task BundledUniversesProduceFieldsAndEvidence(string size)
    {
        var preset = UniversePreset.Parse(UniverseSystem.UniverseTestData.ReadPreset(size));
        var universe = UniverseGenerator.Generate(preset) with { ParallaxFactor = 0.6f };
        var timer = System.Diagnostics.Stopwatch.StartNew();
        var allocated = GC.GetTotalAllocatedBytes();
        var layout = await AsteroidFieldGenerator.GenerateUniverseAsync(Load(), universe, Array.Empty<AsteroidFieldExclusion>(),
            256 * 1024 * 1024, () => Task.CompletedTask);
        var elapsed = timer.Elapsed.TotalMilliseconds;
        var bytes = GC.GetTotalAllocatedBytes() - allocated;
        var evidence = Path.Combine(TestContext.CurrentContext.WorkDirectory, "asteroid-field-evidence");
        Directory.CreateDirectory(evidence);
        var min = float.MaxValue; var max = 0f;
        foreach (var field in layout.Fields) { min = Math.Min(min, field.Radius); max = Math.Max(max, field.Radius); }
        File.WriteAllText(Path.Combine(evidence, size + ".json"), System.Text.Json.JsonSerializer.Serialize(new
        {
            size, universe.Seed, systems = universe.Systems.Length, fields = layout.Fields.Count,
            asteroids = layout.Instances.Count, minRadius = min, maxRadius = max, generationMilliseconds = elapsed,
            managedAllocatedBytes = bytes, arrangementEstimatedBytes = (long)layout.Instances.Count * 64
        }, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
        var selected = layout.Fields[0];
        var svg = new System.Text.StringBuilder();
        svg.Append(System.FormattableString.Invariant($"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"{-selected.Radius} {-selected.Radius} {selected.Radius * 2} {selected.Radius * 2}\"><rect x=\"{-selected.Radius}\" y=\"{-selected.Radius}\" width=\"{selected.Radius * 2}\" height=\"{selected.Radius * 2}\" fill=\"#10151d\"/><circle r=\"{selected.Radius - 2}\" fill=\"none\" stroke=\"#4c6479\" stroke-width=\"4\"/>"));
        var catalogue = Load();
        foreach (var record in layout.Arrangements[0].Records)
        {
            var footprint = AsteroidFootprintGeometry.RotatedCells(catalogue.Appearances[record.AppearanceIndex], record.Rotation);
            for (var c = 0; c < footprint.Length; c += 4)
            {
                svg.Append("<polygon fill=\"#91a879\" points=\"");
                for (var j = 0; j < 4; j++)
                {
                    var point = record.Position - selected.Center + footprint[c + j];
                    svg.Append(System.FormattableString.Invariant($"{point.X},{point.Y} "));
                }
                svg.Append("\"/>");
            }
        }
        svg.Append("</svg>");
        File.WriteAllText(Path.Combine(evidence, size + ".svg"), svg.ToString());
        TestContext.Out.WriteLine($"{size}: {layout.Fields.Count} fields, {layout.Instances.Count} asteroids, radii={min}..{max}, {elapsed:F1}ms, {bytes} allocated bytes; {evidence}");
        Assert.That(layout.Fields.Count, Is.InRange(universe.Systems.Length * 3 + (int)Math.Ceiling(universe.Systems.Length * catalogue.Generation.OpenSpaceFieldsPerSystem), universe.Systems.Length * 6 + (int)Math.Ceiling(universe.Systems.Length * catalogue.Generation.OpenSpaceFieldsPerSystem)));
    }

    [TestCase("small")]
    [TestCase("medium")]
    [TestCase("large")]
    public async Task MaximumPopulationResidencyDemandEvidence(string size)
    {
        var catalogue = Load(document =>
        {
            foreach (var field in document["Fields"]!) field["AsteroidCount"]!["Min"] = field["AsteroidCount"]!["Max"]!.DeepClone();
            document["Generation"]!["SystemFieldCount"]!["Min"] = document["Generation"]!["SystemFieldCount"]!["Max"]!.DeepClone();
        });
        var universe = UniverseGenerator.Generate(UniversePreset.Parse(UniverseSystem.UniverseTestData.ReadPreset(size))) with { ParallaxFactor = 0.6f };
        var layout = await AsteroidFieldGenerator.GenerateUniverseAsync(catalogue, universe, Array.Empty<AsteroidFieldExclusion>(),
            256 * 1024 * 1024, () => Task.CompletedTask);
        var resident = AsteroidResidencyDemand.Estimate(layout.Fields, 10);
        var cached = AsteroidResidencyDemand.Estimate(layout.Fields, 10, UniverseStreamingConfig.CacheRadius);
        var evidence = Path.Combine(TestContext.CurrentContext.WorkDirectory, "asteroid-field-evidence");
        Directory.CreateDirectory(evidence);
        File.WriteAllText(Path.Combine(evidence, size + "-maximum-demand.json"), System.Text.Json.JsonSerializer.Serialize(new
        {
            size, universe.Seed, systems = universe.Systems.Length, fields = layout.Fields.Count,
            asteroids = layout.Instances.Count, observers = 10,
            residentRadius = UniverseStreamingConfig.ResidentRadius,
            cacheRadius = UniverseStreamingConfig.CacheRadius,
            resident = new { resident.TotalBodies, resident.MaximumRegionBodies, resident.ConservativeBodies, resident.GreedyBodies, resident.CandidateRegions },
            cached = new { cached.TotalBodies, cached.MaximumRegionBodies, cached.ConservativeBodies, cached.GreedyBodies, cached.CandidateRegions },
            greedyResidentCenters = Centers(resident.GreedyCenters), greedyCachedCenters = Centers(cached.GreedyCenters),
            uniformShellShapeCapacity = 16,
            residentConservativeShapeNodes = (long)resident.ConservativeBodies * 16,
            cachedConservativeShapeNodes = (long)cached.ConservativeBodies * 16
        }, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
        Assert.That(resident.GreedyBodies, Is.LessThanOrEqualTo(resident.ConservativeBodies));
        Assert.That(resident.ConservativeBodies, Is.LessThanOrEqualTo(resident.TotalBodies));
        Assert.That(cached.ConservativeBodies, Is.GreaterThanOrEqualTo(resident.ConservativeBodies));
        static int[][] Centers(Vector2I[] chunks)
        {
            var result = new int[chunks.Length][];
            for (var i = 0; i < chunks.Length; i++) result[i] = new[] { chunks[i].X, chunks[i].Y };
            return result;
        }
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
