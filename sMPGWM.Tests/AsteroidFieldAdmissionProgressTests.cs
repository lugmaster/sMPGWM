using sMPGWM.Scripts.AsteroidSystem;

namespace sMPGWM.Tests;

public sealed class AsteroidFieldAdmissionProgressTests
{
    [Test]
    public void MiningDuringAdmissionMustDrainBeforeMovementBecomesReady()
    {
        var admission = new AsteroidFieldAdmissionProgress();
        Assert.That(admission.AwaitingAcknowledgement, Is.True);
        Assert.That(admission.TrySendSynchronization(0), Is.False);
        admission.AcknowledgeSynchronization();
        Assert.That(admission.Ready, Is.False);
        admission.AcknowledgeInstallation();
        Assert.That(admission.AwaitingAcknowledgement, Is.False);
        Assert.That(admission.TrySendSynchronization(65), Is.False);
        Assert.That(admission.TrySendSynchronization(33), Is.False);
        Assert.That(admission.TrySendSynchronization(1), Is.False);
        Assert.That(admission.Ready, Is.False);
        Assert.That(admission.TrySendSynchronization(0), Is.True);
        Assert.That(admission.AwaitingAcknowledgement, Is.True);
        Assert.That(admission.Ready, Is.False);
        admission.AcknowledgeSynchronization();
        Assert.That(admission.Ready, Is.True);
        Assert.That(admission.AwaitingAcknowledgement, Is.False);
        Assert.That(admission.TrySendSynchronization(0), Is.False);
    }

    [Test]
    public void ReplacementRequiresItsOwnCatchupAcknowledgement()
    {
        var old = new AsteroidFieldAdmissionProgress();
        old.AcknowledgeInstallation();
        old.TrySendSynchronization(0);
        old.AcknowledgeSynchronization();
        var replacement = new AsteroidFieldAdmissionProgress();
        replacement.AcknowledgeSynchronization();
        Assert.That(old.Ready, Is.True);
        Assert.That(replacement.Ready, Is.False);
    }
}
