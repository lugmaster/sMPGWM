namespace sMPGWM.Scripts.AsteroidSystem;

internal sealed class AsteroidFieldAdmissionProgress
{
    internal bool Installed { get; private set; }
    internal bool Ready { get; private set; }
    private bool _synchronizationSent;
    internal bool AwaitingAcknowledgement => !Installed || _synchronizationSent && !Ready;

    internal void AcknowledgeInstallation() => Installed = true;

    internal bool TrySendSynchronization(int outstandingChanges)
    {
        if (!Installed || _synchronizationSent || outstandingChanges != 0) return false;
        _synchronizationSent = true;
        return true;
    }

    internal void AcknowledgeSynchronization()
    {
        if (_synchronizationSent) Ready = true;
    }
}
