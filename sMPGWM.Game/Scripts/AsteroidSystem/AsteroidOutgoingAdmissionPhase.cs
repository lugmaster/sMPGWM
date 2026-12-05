namespace sMPGWM.Scripts.AsteroidSystem;

internal enum AsteroidOutgoingAdmissionPhase
{
    Queued,
    Transmitting,
    AwaitingInstallation,
    CatchingUp,
    AwaitingSynchronization,
    Ready,
    Cancelled
}
