using Godot;
using sMPGWM.Scripts.AsteroidSystem;

namespace sMPGWM.Tests;

public sealed class AsteroidBaselineCollectorTests
{
    private AsteroidCatalogue _catalogue = null!;
    private readonly Guid _session = Guid.NewGuid();
    private int _appearance;
    private int _plainAppearance;

    [OneTimeSetUp]
    public void LoadCatalogue()
    {
        _catalogue = AsteroidCatalogueLoader.Load(source => GameplayTestData.Read(
            source.DefaultDirectory + source.FileName, source.DefaultDirectory + source.SchemaName), _ => new Vector2I(4096, 4096));
        var fields = new AsteroidFieldDefinition[_catalogue.Fields.Count];
        for (var i = 0; i < fields.Length; i++)
        {
            var field = _catalogue.Fields[i];
            fields[i] = new(i, field.Id, field.AtlasId, field.ArchetypeId, new(2, 4096), field.Coverage, field.ExtentScale,
                new List<AsteroidFieldFamily>(field.Families).ToArray());
        }
        _catalogue = new(_catalogue.Types, new List<AsteroidAppearanceDefinition>(_catalogue.Appearances).ToArray(),
            new List<AsteroidFamilyDefinition>(_catalogue.Families).ToArray(), fields, _catalogue.Generation with { Layers = 1 });
        _appearance = _catalogue.Families[_catalogue.Fields[0].Families[0].FamilyIndex].AppearanceIndices[0];
        foreach (var member in _catalogue.Fields[0].Families)
            if (_catalogue.Families[member.FamilyIndex].TypeId == "plain")
                _plainAppearance = _catalogue.Families[member.FamilyIndex].AppearanceIndices[0];
    }

    private AsteroidBaselineCollector Collector() => new(_session, _catalogue);
    private AsteroidFieldRecord[] Fields(int count) => [new(1, 0, Vector2.Zero, count) { Radius = 10000 }];
    private AsteroidInstanceRecord[] Rows(int count, int offset = 0)
    {
        var result = new AsteroidInstanceRecord[count];
        for (var i = 0; i < result.Length; i++) result[i] = new(i + offset + 1, 1,
            (i + offset) % 2 == 0 ? _plainAppearance : _appearance, new(i, offset), i * 0.1f);
        return result;
    }

    [Test]
    public void LargestBundledFieldOutOfOrderChunksPublishOnlyAfterCompleteValidation()
    {
        var collector = Collector();
        Assert.That(collector.Begin(1, AsteroidBaselineProtocol.Version, _session, 7, 750, 24, Fields(750)), Is.EqualTo(AsteroidBaselineAdmission.Accepted));
        for (var chunk = 23; chunk >= 0; chunk--)
        {
            var rows = Rows(Math.Min(32, 750 - chunk * 32), chunk * 32);
            Assert.That(collector.Completed, Is.Null);
            Assert.That(collector.Chunk(1, _session, 7, chunk, rows), Is.EqualTo(chunk == 0
                ? AsteroidBaselineAdmission.Complete : AsteroidBaselineAdmission.Accepted));
            rows[0] = rows[0] with { Position = new(999, 999) };
        }
        Assert.That(collector.Completed!.Instances.Count, Is.EqualTo(750));
        Assert.That(collector.Completed.Instances[0].InstanceId, Is.EqualTo(1));
        Assert.That(collector.Completed.Instances[749].InstanceId, Is.EqualTo(750));
        Assert.That(collector.Completed.Instances[0].Position, Is.EqualTo(Vector2.Zero));
    }

    [Test]
    public void EmptyBaselineCompletesExplicitly()
    {
        var collector = Collector();
        Assert.That(collector.Begin(1, AsteroidBaselineProtocol.Version, _session, 1, 0, 0, []), Is.EqualTo(AsteroidBaselineAdmission.Complete));
        Assert.That(collector.Completed!.Instances, Is.Empty);
    }

    [Test]
    public void IdenticalDuplicatesAreIdempotentAndConflictsDiscardPendingState()
    {
        var collector = Collector();
        collector.Begin(1, AsteroidBaselineProtocol.Version, _session, 1, 33, 2, Fields(33));
        var rows = Rows(32);
        Assert.That(collector.Chunk(1, _session, 1, 0, rows), Is.EqualTo(AsteroidBaselineAdmission.Accepted));
        Assert.That(collector.Chunk(1, _session, 1, 0, Rows(32)), Is.EqualTo(AsteroidBaselineAdmission.Accepted));
        Assert.That(collector.Begin(1, AsteroidBaselineProtocol.Version, _session, 1, 33, 2, Fields(33)), Is.EqualTo(AsteroidBaselineAdmission.Accepted));
        rows[0] = rows[0] with { Rotation = 1 };
        Assert.That(collector.Chunk(1, _session, 1, 0, rows), Is.EqualTo(AsteroidBaselineAdmission.Rejected));
        Assert.That(collector.Completed, Is.Null);
        Assert.That(collector.Error, Does.Contain("Conflicting"));
        Assert.That(collector.Chunk(1, _session, 1, 1, Rows(1, 32)), Is.EqualTo(AsteroidBaselineAdmission.Ignored));
    }

    [Test]
    public void UnauthenticatedAndStaleMessagesDoNotChangeCurrentBaseline()
    {
        var collector = Collector();
        collector.Begin(1, AsteroidBaselineProtocol.Version, _session, 5, 2, 1, Fields(2));
        Assert.That(collector.Begin(2, AsteroidBaselineProtocol.Version, _session, 6, 0, 0, []), Is.EqualTo(AsteroidBaselineAdmission.Ignored));
        Assert.That(collector.Begin(1, AsteroidBaselineProtocol.Version, Guid.NewGuid(), 6, 0, 0, []), Is.EqualTo(AsteroidBaselineAdmission.Ignored));
        Assert.That(collector.Begin(1, AsteroidBaselineProtocol.Version, _session, 4, 0, 0, []), Is.EqualTo(AsteroidBaselineAdmission.Ignored));
        Assert.That(collector.Chunk(2, _session, 5, 0, Rows(2)), Is.EqualTo(AsteroidBaselineAdmission.Ignored));
        Assert.That(collector.Chunk(1, _session, 4, 0, Rows(2)), Is.EqualTo(AsteroidBaselineAdmission.Ignored));
        Assert.That(collector.Chunk(1, _session, 5, 0, Rows(2)), Is.EqualTo(AsteroidBaselineAdmission.Complete));
    }

    [TestCase(4097, 129)]
    [TestCase(32, 2)]
    [TestCase(33, 1)]
    [TestCase(-1, 0)]
    public void InvalidEnvelopeCountsAreRejected(int total, int chunks)
    {
        Assert.That(Collector().Begin(1, AsteroidBaselineProtocol.Version, _session, 1, total, chunks, Fields(total)), Is.EqualTo(AsteroidBaselineAdmission.Rejected));
    }

    [TestCase("unknownPreset")]
    [TestCase("duplicateField")]
    [TestCase("oneInstance")]
    [TestCase("nonfiniteCenter")]
    [TestCase("invalidRadius")]
    [TestCase("invalidSystem")]
    [TestCase("wrongCount")]
    public void InvalidFieldDeclarationsFailBeforeCollection(string kind)
    {
        var fields = Fields(2);
        switch (kind)
        {
            case "unknownPreset": fields[0] = fields[0] with { PresetIndex = _catalogue.Fields.Count }; break;
            case "duplicateField": fields = [fields[0], fields[0]]; break;
            case "oneInstance": fields[0] = fields[0] with { InstanceCount = 1 }; break;
            case "nonfiniteCenter": fields[0] = fields[0] with { Center = new(float.NaN, 0) }; break;
            case "invalidRadius": fields[0] = fields[0] with { Radius = float.NaN }; break;
            case "invalidSystem": fields[0] = fields[0] with { SystemId = -2 }; break;
            case "wrongCount": fields[0] = fields[0] with { InstanceCount = 3 }; break;
        }
        Assert.That(Collector().Begin(1, AsteroidBaselineProtocol.Version, _session, 1, 2, 1, fields), Is.EqualTo(AsteroidBaselineAdmission.Rejected));
    }

    [TestCase("identity")]
    [TestCase("duplicate")]
    [TestCase("unknownField")]
    [TestCase("unknownAppearance")]
    [TestCase("outsideEnvelope")]
    [TestCase("nonfinitePosition")]
    [TestCase("nonfiniteRotation")]
    [TestCase("wrongChunkCount")]
    public void MalformedInstancesNeverPublish(string kind)
    {
        var collector = Collector();
        collector.Begin(1, AsteroidBaselineProtocol.Version, _session, 1, 2, 1, Fields(2));
        var rows = Rows(2);
        switch (kind)
        {
            case "identity": rows[0] = rows[0] with { InstanceId = 0 }; break;
            case "duplicate": rows[1] = rows[0]; break;
            case "unknownField": rows[0] = rows[0] with { FieldId = 2 }; break;
            case "unknownAppearance": rows[0] = rows[0] with { AppearanceIndex = _catalogue.Appearances.Count }; break;
            case "crossArchetype": rows[0] = rows[0] with { AppearanceIndex = _catalogue.Families[_catalogue.Fields[1].Families[0].FamilyIndex].AppearanceIndices[0] }; break;
            case "outsideEnvelope": rows[0] = rows[0] with { Position = new(10000, 0) }; break;
            case "nonfinitePosition": rows[0] = rows[0] with { Position = new(float.PositiveInfinity, 0) }; break;
            case "nonfiniteRotation": rows[0] = rows[0] with { Rotation = float.NaN }; break;
            case "wrongChunkCount": rows = Rows(1); break;
        }
        Assert.That(collector.Chunk(1, _session, 1, 0, rows), Is.EqualTo(AsteroidBaselineAdmission.Rejected));
        Assert.That(collector.Completed, Is.Null);
    }

    [Test]
    public void CrossChunkDuplicateIdsAndPerFieldCountMismatchesAreRejected()
    {
        var collector = Collector();
        collector.Begin(1, AsteroidBaselineProtocol.Version, _session, 1, 33, 2, Fields(33));
        collector.Chunk(1, _session, 1, 0, Rows(32));
        Assert.That(collector.Chunk(1, _session, 1, 1, Rows(1)), Is.EqualTo(AsteroidBaselineAdmission.Rejected));
        collector.Begin(1, AsteroidBaselineProtocol.Version, _session, 2, 4, 1, [new(1, 0, Vector2.Zero, 2) { Radius = 10000 }, new(2, 0, Vector2.Zero, 2) { Radius = 10000 }]);
        Assert.That(collector.Chunk(1, _session, 2, 0, Rows(4)), Is.EqualTo(AsteroidBaselineAdmission.Rejected));
    }

    [Test]
    public void UniformCompositionDoesNotRequireEveryTypeInEachField()
    {
        var collector = Collector();
        collector.Begin(1, AsteroidBaselineProtocol.Version, _session, 1, 2, 1, Fields(2));
        var rows = Rows(2);
        rows[1] = rows[1] with { AppearanceIndex = _plainAppearance };
        Assert.That(collector.Chunk(1, _session, 1, 0, rows), Is.EqualTo(AsteroidBaselineAdmission.Complete));
    }

    [Test]
    public void LocalPopulationAndNetworkAdmissionUseIdenticalEnvelopeValidation()
    {
        var fields = Fields(2);
        var rows = Rows(2);
        Assert.DoesNotThrow(() => AsteroidPopulationValidator.Validate(_catalogue, fields, rows));
        rows[0] = rows[0] with { Position = new(fields[0].Radius, 0) };
        Assert.Throws<ArgumentException>(() => AsteroidPopulationValidator.Validate(_catalogue, fields, rows));
        var collector = Collector();
        collector.Begin(1, AsteroidBaselineProtocol.Version, _session, 1, 2, 1, fields);
        Assert.That(collector.Chunk(1, _session, 1, 0, rows), Is.EqualTo(AsteroidBaselineAdmission.Rejected));
        Assert.That(collector.Error, Does.Contain("envelope"));
    }

    [Test]
    public void ResetDropsAllPendingRecords()
    {
        var collector = Collector();
        collector.Begin(1, AsteroidBaselineProtocol.Version, _session, 1, 2, 1, Fields(2));
        collector.Reset();
        Assert.That(collector.Chunk(1, _session, 1, 0, Rows(2)), Is.EqualTo(AsteroidBaselineAdmission.Ignored));
        Assert.That(collector.Completed, Is.Null);
    }
}
