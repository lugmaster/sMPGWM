namespace sMPGWM.Scripts.AsteroidSystem;

public static class AsteroidBaselineProtocol
{
    public const int Version = 2;
    public static int MaxInstances => GameConfigSystem.GameConfig.AsteroidMaxInstancesPerField;
    public const int MaxFields = 4096;
    public const int RowsPerChunk = 32;
    public static int MaxChunks => ChunkCount(MaxInstances);

    internal static class Begin
    {
        internal const int Version = 0, Session = 1, Baseline = 2, Total = 3, Chunks = 4, Fields = 5, Length = 6;
    }

    internal static class Field
    {
        internal const int Id = 0, Preset = 1, X = 2, Y = 3, Count = 4, Radius = 5, System = 6, Length = 7;
    }

    internal static class Chunk
    {
        internal const int Session = 0, Baseline = 1, Index = 2, Rows = 3, Length = 4;
    }

    internal static class Instance
    {
        internal const int Id = 0, Field = 1, Appearance = 2, X = 3, Y = 4, Rotation = 5, Length = 6;
    }

    public static int ChunkCount(int instances) => (instances + RowsPerChunk - 1) / RowsPerChunk;
}
