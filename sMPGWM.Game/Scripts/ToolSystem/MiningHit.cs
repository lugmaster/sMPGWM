namespace sMPGWM.Scripts.ToolSystem;

public readonly record struct MiningHit(long Tick, string Shooter, ulong Item, long Sequence, int Field, long Generation, int Slot);
