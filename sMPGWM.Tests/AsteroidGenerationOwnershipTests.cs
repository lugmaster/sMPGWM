using Godot;
using sMPGWM.Scripts.AsteroidSystem;

namespace sMPGWM.Tests;

public sealed class AsteroidGenerationOwnershipTests
{
    [Test]
    public void ReplacementKeepsActiveLookupsCompleteAndReusesBothBuffers()
    {
        AsteroidInstanceRecord[] first = [new(73, 1, 0, Vector2.Zero, 0), new(9, 1, 0, Vector2.One, 0)];
        AsteroidInstanceRecord[] second = [first[0] with { Rotation = 1 }, first[1] with { Rotation = 1 }];
        var mining = new[] { new AsteroidMiningState(73, 100, 10), new AsteroidMiningState(9, 100, 10) };
        var field = new AsteroidFieldRuntime(new(1, 0, Vector2.Zero, 2), first, mining,
            new AsteroidFieldArrangementBank(1, [first, second], 1));
        var owner = new AsteroidInstanceOwner(field, 1);
        var old = owner.Mining;
        field.BeginReplacement();
        var pendingBuffer = field.PendingGeneration.Mining;
        for (var slot = 0; slot < 2; slot++)
        {
            field.PendingGeneration.Mining[slot].Apply(mining[slot].Snapshot with { Generation = 2 });
            field.AdvanceReplacement();
            Assert.That(owner.Record, Is.SameAs(first[1]));
            Assert.That(owner.Mining, Is.SameAs(old));
            Assert.That(owner.Mining.Snapshot.Generation, Is.EqualTo(1));
        }
        field.CommitReplacement();
        Assert.That(owner.Mining, Is.SameAs(pendingBuffer[1]));
        Assert.That(owner.Mining.Snapshot.Generation, Is.EqualTo(2));
        Assert.That(owner.Record.Rotation, Is.EqualTo(1));
        field.BeginReplacement();
        Assert.That(field.PendingGeneration.Mining, Is.SameAs(mining));
        for (var slot = 0; slot < 2; slot++)
        {
            field.PendingGeneration.Mining[slot].Apply(pendingBuffer[slot].Snapshot with { Generation = 3 });
            field.AdvanceReplacement();
        }
        field.CommitReplacement();
        Assert.That(owner.Mining, Is.SameAs(old));
        Assert.That(owner.Mining.Snapshot.Generation, Is.EqualTo(3), "Retained selections must also compare generation.");
    }

    [Test]
    public void IncompleteReplacementCannotPublishAndWarmedReplacementDoesNotAllocate()
    {
        AsteroidInstanceRecord[] records = [new(1, 1, 0, Vector2.Zero, 0)];
        var field = new AsteroidFieldRuntime(new(1, 0, Vector2.Zero, 1), records,
            [new AsteroidMiningState(1, 100, 10)], new AsteroidFieldArrangementBank(1, [records, records], 1));
        field.BeginReplacement();
        Assert.Throws<InvalidOperationException>(field.CommitReplacement);
        Complete();
        for (var i = 0; i < 10; i++) { field.BeginReplacement(); Complete(); }
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 100; i++) { field.BeginReplacement(); Complete(); }
        Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.Zero);

        void Complete()
        {
            var pending = field.PendingGeneration;
            pending.Mining[0].Apply(field.Mining[0].Snapshot with { Generation = pending.Generation });
            field.AdvanceReplacement();
            field.CommitReplacement();
        }
    }
}
