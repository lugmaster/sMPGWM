namespace sMPGWM.Scripts.UniverseSystem;

public static class UniverseStreamingConfig
{
    public const int ChunkSize = 16384;
    public const int ResidentRadius = 1;
    public const int CacheRadius = 2;
    public const int MaximumPlayers = 10;
    public const long TextureBudgetBytes = 64 * 1024 * 1024;
    public const double RetentionSeconds = 3;
    public const int NearParallaxNumerator = 3;
    public const int ParallaxDenominator = 100;
    public const float NearParallax = (float)NearParallaxNumerator / ParallaxDenominator;
    public const float ParallaxTransitionDistance = 5120;
}
