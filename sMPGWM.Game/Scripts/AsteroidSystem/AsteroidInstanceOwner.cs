namespace sMPGWM.Scripts.AsteroidSystem;

internal readonly record struct AsteroidInstanceOwner(AsteroidFieldRuntime Field, int Slot)
{
    internal AsteroidInstanceRecord Record => Field.Records[Slot];
    internal AsteroidMiningState Mining => Field.Mining[Slot];
}
