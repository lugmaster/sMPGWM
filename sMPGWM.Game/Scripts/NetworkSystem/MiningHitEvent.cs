namespace sMPGWM.Scripts.NetworkSystem;

public readonly record struct MiningHitEvent(long Tick, int Shooter, ulong Item, long Sequence, int Field, long Generation, int Slot);
