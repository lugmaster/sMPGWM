namespace sMPGWM.Scripts.AsteroidSystem;

internal enum AsteroidIncomingAdmissionPhase
{
    Collecting,
    Queued,
    Installing,
    AwaitingBarrier,
    Synchronizing,
    Ready,
    Cancelled
}
