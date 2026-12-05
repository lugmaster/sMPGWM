namespace sMPGWM.Scripts.AsteroidSystem;

internal sealed class AsteroidGenerationState
{
    internal AsteroidInstanceRecord[] Records;
    internal readonly AsteroidMiningState[] Mining;
    internal long Generation = 1;
    internal long Revision = 1;
    internal long Deadline = -1;
    internal int Variant;

    internal AsteroidGenerationState(AsteroidInstanceRecord[] records, AsteroidMiningState[] mining)
    {
        Records = records;
        Mining = mining;
    }
}
