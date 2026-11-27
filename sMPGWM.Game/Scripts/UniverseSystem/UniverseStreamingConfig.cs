namespace sMPGWM.Scripts.UniverseSystem;

public static class UniverseStreamingConfig
{
    public const int ChunkSize = 16384;
    public const int ResidentRadius = 1;
    public const int CacheRadius = 2;
    public const int MaximumPlayers = 10;
    public const long TextureBudgetBytes = 64 * 1024 * 1024;
    public const double RetentionSeconds = 3;
}
