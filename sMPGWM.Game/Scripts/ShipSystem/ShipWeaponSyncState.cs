namespace sMPGWM.Scripts.ShipSystem;

internal readonly record struct ShipWeaponSyncState(ulong Item, long Revision, double NextEligibleTick,
    long Sequence, long LastAcceptedTick, int Rounds, long ReloadStartTick, long ReloadDeadlineTick);
