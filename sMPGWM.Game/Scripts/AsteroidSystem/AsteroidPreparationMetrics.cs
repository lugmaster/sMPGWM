namespace sMPGWM.Scripts.AsteroidSystem;

public sealed record AsteroidPreparationMetrics(double ElapsedMilliseconds, double LongestAppearanceMilliseconds,
    long TextureBytes, long PeakAccountedBufferBytes, int CacheHits, int ConvexPieces, int ConvexVertices,
    double LongestSliceMilliseconds = 0, double DefinitionMilliseconds = 0, double LongestDecodeMilliseconds = 0);
