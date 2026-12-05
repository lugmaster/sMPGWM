namespace sMPGWM.Scripts.AsteroidSystem;

internal sealed class AsteroidFieldAdmissionProgress
{
    internal AsteroidOutgoingAdmissionPhase Phase { get; private set; }
    private ulong _acknowledgementStartedAt;
    internal bool Installed => Phase is AsteroidOutgoingAdmissionPhase.CatchingUp or
        AsteroidOutgoingAdmissionPhase.AwaitingSynchronization or AsteroidOutgoingAdmissionPhase.Ready;
    internal bool Ready => Phase == AsteroidOutgoingAdmissionPhase.Ready;
    internal bool AwaitingAcknowledgement => Phase is AsteroidOutgoingAdmissionPhase.AwaitingInstallation or
        AsteroidOutgoingAdmissionPhase.AwaitingSynchronization;

    internal void BeginTransmission()
    {
        if (Phase == AsteroidOutgoingAdmissionPhase.Queued) Phase = AsteroidOutgoingAdmissionPhase.Transmitting;
    }

    internal void CompleteTransmission(ulong now)
    {
        if (Phase != AsteroidOutgoingAdmissionPhase.Transmitting) return;
        Phase = AsteroidOutgoingAdmissionPhase.AwaitingInstallation;
        _acknowledgementStartedAt = now;
    }

    internal void AcknowledgeInstallation()
    {
        if (Phase == AsteroidOutgoingAdmissionPhase.AwaitingInstallation) Phase = AsteroidOutgoingAdmissionPhase.CatchingUp;
    }

    internal bool TrySendSynchronization(int outstandingChanges, ulong now)
    {
        if (Phase != AsteroidOutgoingAdmissionPhase.CatchingUp || outstandingChanges != 0) return false;
        Phase = AsteroidOutgoingAdmissionPhase.AwaitingSynchronization;
        _acknowledgementStartedAt = now;
        return true;
    }

    internal void AcknowledgeSynchronization()
    {
        if (Phase == AsteroidOutgoingAdmissionPhase.AwaitingSynchronization) Phase = AsteroidOutgoingAdmissionPhase.Ready;
    }

    internal bool HasTimedOut(ulong now, int timeoutMilliseconds) =>
        AwaitingAcknowledgement && now - _acknowledgementStartedAt > (ulong)timeoutMilliseconds;

    internal void Cancel() => Phase = AsteroidOutgoingAdmissionPhase.Cancelled;
}
