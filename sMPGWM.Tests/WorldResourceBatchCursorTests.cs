using sMPGWM.Scripts.NetworkSystem;

namespace sMPGWM.Tests;

public sealed class WorldResourceBatchCursorTests
{
    [Test]
    public void BaselineCommitsOnlyAfterEveryChunkAndDuplicateChunksNeverReplay()
    {
        var cursor = new WorldResourceBatchCursor();
        Assert.That(cursor.Admit(1, true, 0, 2), Is.EqualTo(WorldResourceAdmission.Pending));
        Assert.That(cursor.Admit(1, true, 0, 2), Is.EqualTo(WorldResourceAdmission.Ignored));
        Assert.That(cursor.Admit(1, true, 1, 2), Is.EqualTo(WorldResourceAdmission.Complete));
        Assert.That(cursor.Admit(1, true, 1, 2), Is.EqualTo(WorldResourceAdmission.Ignored));
        Assert.That(cursor.Admit(2, false, 0, 1), Is.EqualTo(WorldResourceAdmission.Complete));
        Assert.That(cursor.Admit(1, true, 0, 2), Is.EqualTo(WorldResourceAdmission.Ignored));
    }

    [Test]
    public void MissingChunkOrInterleavedBatchCannotCommitPartialLoot()
    {
        var cursor = new WorldResourceBatchCursor();
        Assert.That(cursor.Admit(3, true, 1, 2), Is.EqualTo(WorldResourceAdmission.Rejected));
        Assert.That(cursor.Admit(3, true, 0, 3), Is.EqualTo(WorldResourceAdmission.Pending));
        Assert.That(cursor.Admit(3, true, 2, 3), Is.EqualTo(WorldResourceAdmission.Rejected));
        Assert.That(cursor.Admit(4, false, 0, 1), Is.EqualTo(WorldResourceAdmission.Rejected));
        Assert.That(cursor.Admit(3, false, 1, 3), Is.EqualTo(WorldResourceAdmission.Rejected));
        Assert.That(cursor.Admit(3, true, 1, 2), Is.EqualTo(WorldResourceAdmission.Rejected));
        Assert.That(cursor.Admit(3, true, 1, 3), Is.EqualTo(WorldResourceAdmission.Pending));
        Assert.That(cursor.Admit(3, true, 2, 3), Is.EqualTo(WorldResourceAdmission.Complete));
    }

    [Test]
    public void SessionResetAllowsFreshSequenceAndGapsBetweenTargetedBaselines()
    {
        var cursor = new WorldResourceBatchCursor();
        Assert.That(cursor.Admit(2, true, 0, 1), Is.EqualTo(WorldResourceAdmission.Complete));
        Assert.That(cursor.Admit(9, false, 0, 1), Is.EqualTo(WorldResourceAdmission.Complete));
        Assert.That(cursor.Admit(8, false, 0, 1), Is.EqualTo(WorldResourceAdmission.Ignored));
        cursor.Reset();
        Assert.That(cursor.Admit(1, true, 0, 1), Is.EqualTo(WorldResourceAdmission.Complete));
    }
}
