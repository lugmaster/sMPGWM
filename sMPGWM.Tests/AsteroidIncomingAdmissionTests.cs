using sMPGWM.Scripts.AsteroidSystem;

namespace sMPGWM.Tests;

public sealed class AsteroidIncomingAdmissionTests
{
    [Test]
    public void AdmissionRequiresOwnedInstallationAndOneBarrierCompletion()
    {
        var admission = new AsteroidIncomingAdmission();
        Assert.That(admission.TryInstall(), Is.False);
        Assert.That(admission.CompleteInstallation(), Is.False);
        Assert.That(admission.TrySynchronize(), Is.False);
        Assert.That(admission.CompleteSynchronization(), Is.False);
        Assert.That(admission.TryQueue(), Is.True);
        Assert.That(admission.TryQueue(), Is.False);
        Assert.That(admission.TryInstall(), Is.True);
        Assert.That(admission.TryInstall(), Is.False);
        Assert.That(admission.AcceptsChanges, Is.False);
        Assert.That(admission.CompleteInstallation(), Is.True);
        Assert.That(admission.CompleteInstallation(), Is.False);
        Assert.That(admission.AcceptsChanges, Is.True);
        Assert.That(admission.Ready, Is.False);
        Assert.That(admission.TrySynchronize(), Is.True);
        Assert.That(admission.TrySynchronize(), Is.False);
        Assert.That(admission.AcceptsChanges, Is.True);
        Assert.That(admission.CompleteSynchronization(), Is.True);
        Assert.That(admission.CompleteSynchronization(), Is.False);
        Assert.That(admission.AcceptsChanges, Is.True);
        Assert.That(admission.Ready, Is.True);
    }

    [TestCase(0)]
    [TestCase(1)]
    [TestCase(2)]
    [TestCase(3)]
    [TestCase(4)]
    [TestCase(5)]
    public void CancellationRejectsLateCompletionsAtEveryBoundary(int boundary)
    {
        var admission = new AsteroidIncomingAdmission();
        if (boundary >= 1) admission.TryQueue();
        if (boundary >= 2) admission.TryInstall();
        if (boundary >= 3) admission.CompleteInstallation();
        if (boundary >= 4) admission.TrySynchronize();
        if (boundary >= 5) admission.CompleteSynchronization();
        admission.Cancel();
        admission.Cancel();
        Assert.That(admission.TryQueue(), Is.False);
        Assert.That(admission.TryInstall(), Is.False);
        Assert.That(admission.CompleteInstallation(), Is.False);
        Assert.That(admission.TrySynchronize(), Is.False);
        Assert.That(admission.CompleteSynchronization(), Is.False);
        Assert.That(admission.AcceptsChanges, Is.False);
        Assert.That(admission.Ready, Is.False);
    }
}
