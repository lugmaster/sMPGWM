namespace sMPGWM.Scripts.AsteroidSystem;

internal sealed class AsteroidIncomingAdmission
{
    internal AsteroidIncomingAdmissionPhase Phase { get; private set; }
    internal bool AcceptsChanges => Phase is AsteroidIncomingAdmissionPhase.AwaitingBarrier or
        AsteroidIncomingAdmissionPhase.Synchronizing or AsteroidIncomingAdmissionPhase.Ready;
    internal bool Ready => Phase == AsteroidIncomingAdmissionPhase.Ready;

    internal bool TryQueue() => Transition(AsteroidIncomingAdmissionPhase.Collecting, AsteroidIncomingAdmissionPhase.Queued);
    internal bool TryInstall() => Transition(AsteroidIncomingAdmissionPhase.Queued, AsteroidIncomingAdmissionPhase.Installing);
    internal bool CompleteInstallation() => Transition(AsteroidIncomingAdmissionPhase.Installing, AsteroidIncomingAdmissionPhase.AwaitingBarrier);
    internal bool TrySynchronize() => Transition(AsteroidIncomingAdmissionPhase.AwaitingBarrier, AsteroidIncomingAdmissionPhase.Synchronizing);
    internal bool CompleteSynchronization() => Transition(AsteroidIncomingAdmissionPhase.Synchronizing, AsteroidIncomingAdmissionPhase.Ready);
    internal void Cancel() => Phase = AsteroidIncomingAdmissionPhase.Cancelled;

    private bool Transition(AsteroidIncomingAdmissionPhase expected, AsteroidIncomingAdmissionPhase next)
    {
        if (Phase != expected) return false;
        Phase = next;
        return true;
    }
}
