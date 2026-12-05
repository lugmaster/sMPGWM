namespace sMPGWM.Scripts.AsteroidSystem;

public readonly record struct AsteroidMiningSnapshot(long Id, double InitialHardness, double CurrentHardness,
    int InitialResourceAmount, int ProcessedThreshold, decimal YieldRemainder, bool Active,
    long Generation, long Revision, long DepletionTick);
