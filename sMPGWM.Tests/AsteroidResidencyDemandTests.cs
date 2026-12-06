using Godot;
using sMPGWM.Scripts.AsteroidSystem;
using sMPGWM.Scripts.UniverseSystem;
namespace sMPGWM.Tests;
public sealed class AsteroidResidencyDemandTests
{
    [Test]
    public void SharedRegionsDoNotDoubleCountFieldsAndSeparatedObserversAccumulate()
    {
        var chunk = UniverseStreamingConfig.ChunkSize;
        AsteroidFieldRecord[] fields = [
            new(1, 0, new Vector2(chunk * 2.5f, chunk * 2.5f), 100) { Radius = 100 },
            new(2, 0, new Vector2(chunk * 3.5f, chunk * 2.5f), 200) { Radius = 100 },
            new(3, 0, new Vector2(chunk * 20.5f, chunk * 2.5f), 500) { Radius = 100 }
        ];
        var one = AsteroidResidencyDemand.Estimate(fields, 1);
        var two = AsteroidResidencyDemand.Estimate(fields, 2);
        Assert.That(one.MaximumRegionBodies, Is.EqualTo(500));
        Assert.That(one.GreedyBodies, Is.EqualTo(500));
        Assert.That(two.GreedyBodies, Is.EqualTo(800));
        Assert.That(two.ConservativeBodies, Is.EqualTo(800));
        Assert.That(two.GreedyCenters, Has.Length.EqualTo(2));
    }

    [Test]
    public void BoundaryEnvelopeExpandsObserverCandidateRegions()
    {
        var chunk = UniverseStreamingConfig.ChunkSize;
        var field = new AsteroidFieldRecord(1, 0, new Vector2(chunk * 3, chunk * 3), 750) { Radius = 100 };
        var demand = AsteroidResidencyDemand.Estimate(new[] { field }, 10);
        Assert.That(demand.CandidateRegions, Is.EqualTo(16));
        Assert.That(demand.ConservativeBodies, Is.EqualTo(750));
        Assert.That(demand.GreedyBodies, Is.EqualTo(750));
    }

    [Test]
    public void ArrangementMemoryEstimateCoversRetainedManagedRecords()
    {
        const int slots = 10000;
        var before = GC.GetTotalMemory(true);
        var arrangement = CreateArrangement(slots);
        var retained = GC.GetTotalMemory(true) - before;
        var estimate = (long)slots * 64;
        var evidence = Path.Combine(TestContext.CurrentContext.WorkDirectory, "asteroid-field-evidence");
        Directory.CreateDirectory(evidence);
        File.WriteAllText(Path.Combine(evidence, "arrangement-memory.json"), System.Text.Json.JsonSerializer.Serialize(new
        {
            slots, retainedManagedBytes = retained, estimatedBytes = estimate,
            bytesPerRecordWithArrayReference = (double)retained / slots,
            pointerBytes = IntPtr.Size,
            runtime = System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription,
            includes = "Arrangement records, array, readonly view; excludes temporary construction arrays and active world dictionaries."
        }, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
        Assert.That(retained, Is.LessThanOrEqualTo(estimate));
        GC.KeepAlive(arrangement);
    }

    private static AsteroidFieldArrangement CreateArrangement(int slots)
    {
        var records = new AsteroidInstanceRecord[slots];
        for (var slot = 0; slot < slots; slot++) records[slot] = new(slot + 1, 1, 0, Vector2.Zero, 0);
        return new AsteroidFieldArrangement(1, records);
    }
}
