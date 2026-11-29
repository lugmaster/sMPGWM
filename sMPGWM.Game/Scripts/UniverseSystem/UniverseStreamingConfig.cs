namespace sMPGWM.Scripts.UniverseSystem;

public static class UniverseStreamingConfig
{
    public const int ChunkSize = 16384;
    public const int ResidentRadius = 1;
    public const int CacheRadius = 2;
    public const int MaximumPlayers = 10;
    public const long WorldTextureBudgetBytes = 256 * 1024 * 1024;
    public const long MaximumVisibleTextureBytes = 2L * 1024 * 1024 * 1024;
    public const long MapTextureBudgetBytes = 16 * 1024 * 1024;
    // Includes bounded map storage, reusable bake targets and transient readback storage.
    public const long TextureBudgetBytes = MaximumVisibleTextureBytes + 192 * 1024 * 1024;
    public const double RetentionSeconds = 3;
}
