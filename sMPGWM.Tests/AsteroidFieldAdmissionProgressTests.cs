using sMPGWM.Scripts.AsteroidSystem;

namespace sMPGWM.Tests;

public sealed class AsteroidFieldAdmissionProgressTests
{
    [Test]
    public void MiningDuringAdmissionMustDrainBeforeMovementBecomesReady()
    {
        var admission = new AsteroidFieldAdmissionProgress();
        Assert.That(admission.AwaitingAcknowledgement, Is.False);
        Assert.That(admission.TrySendSynchronization(0, 0), Is.False);
        admission.AcknowledgeSynchronization();
        Assert.That(admission.Ready, Is.False);
        admission.BeginTransmission();
        admission.CompleteTransmission(10);
        Assert.That(admission.AwaitingAcknowledgement, Is.True);
        admission.AcknowledgeInstallation();
        Assert.That(admission.AwaitingAcknowledgement, Is.False);
        Assert.That(admission.TrySendSynchronization(65, 20), Is.False);
        Assert.That(admission.TrySendSynchronization(33, 20), Is.False);
        Assert.That(admission.TrySendSynchronization(1, 20), Is.False);
        Assert.That(admission.Ready, Is.False);
        Assert.That(admission.TrySendSynchronization(0, 20), Is.True);
        Assert.That(admission.AwaitingAcknowledgement, Is.True);
        Assert.That(admission.Ready, Is.False);
        admission.AcknowledgeSynchronization();
        Assert.That(admission.Ready, Is.True);
        Assert.That(admission.AwaitingAcknowledgement, Is.False);
        Assert.That(admission.TrySendSynchronization(0, 30), Is.False);
    }

    [Test]
    public void PrematureAcknowledgementsCannotSkipTransferOrBarrier()
    {
        var admission = new AsteroidFieldAdmissionProgress();
        admission.AcknowledgeInstallation();
        admission.AcknowledgeSynchronization();
        Assert.That(admission.Installed, Is.False);
        admission.BeginTransmission();
        admission.AcknowledgeInstallation();
        Assert.That(admission.Installed, Is.False);
        admission.CompleteTransmission(100);
        admission.AcknowledgeSynchronization();
        Assert.That(admission.Ready, Is.False);
        admission.AcknowledgeInstallation();
        admission.AcknowledgeSynchronization();
        Assert.That(admission.Ready, Is.False);
    }

    [Test]
    public void OnlyOutstandingAcknowledgementsConsumeTimeoutAndDuplicatesCannotRenewIt()
    {
        var admission = new AsteroidFieldAdmissionProgress();
        Assert.That(admission.HasTimedOut(100000, 100), Is.False);
        admission.BeginTransmission();
        Assert.That(admission.HasTimedOut(100000, 100), Is.False);
        admission.CompleteTransmission(100000);
        admission.CompleteTransmission(100100);
        Assert.That(admission.HasTimedOut(100100, 100), Is.False);
        Assert.That(admission.HasTimedOut(100101, 100), Is.True);
        admission.AcknowledgeInstallation();
        Assert.That(admission.HasTimedOut(200000, 100), Is.False);
        Assert.That(admission.TrySendSynchronization(1, 200000), Is.False);
        Assert.That(admission.TrySendSynchronization(0, 200000), Is.True);
        admission.AcknowledgeInstallation();
        Assert.That(admission.TrySendSynchronization(1, 200050), Is.False);
        Assert.That(admission.TrySendSynchronization(0, 200050), Is.False);
        Assert.That(admission.HasTimedOut(200101, 100), Is.True);
        admission.AcknowledgeSynchronization();
        Assert.That(admission.HasTimedOut(300000, 100), Is.False);
    }

    [TestCase(0)]
    [TestCase(1)]
    [TestCase(2)]
    [TestCase(3)]
    [TestCase(4)]
    [TestCase(5)]
    public void CancellationIsTerminalAtEveryBoundary(int boundary)
    {
        var old = new AsteroidFieldAdmissionProgress();
        if (boundary >= 1) old.BeginTransmission();
        if (boundary >= 2) old.CompleteTransmission(1);
        if (boundary >= 3) old.AcknowledgeInstallation();
        if (boundary >= 4) old.TrySendSynchronization(0, 2);
        if (boundary >= 5) old.AcknowledgeSynchronization();
        old.Cancel();
        old.Cancel();
        old.BeginTransmission();
        old.CompleteTransmission(3);
        old.AcknowledgeInstallation();
        Assert.That(old.TrySendSynchronization(0, 4), Is.False);
        old.AcknowledgeSynchronization();
        Assert.That(old.Ready, Is.False);
        Assert.That(old.Installed, Is.False);
        Assert.That(old.HasTimedOut(100000, 10), Is.False);
        var replacement = new AsteroidFieldAdmissionProgress();
        replacement.AcknowledgeSynchronization();
        Assert.That(replacement.Ready, Is.False);
    }
}
