namespace sMPGWM.Scripts.AsteroidSystem;

internal static class AsteroidFieldProtocol
{
    internal static class Begin
    {
        internal const int Field = 0, Generation = 1, Deadline = 2, Content = 3, Layout = 4, Length = 5;
    }

    internal static class Chunk
    {
        internal const int Field = 0, Generation = 1, Layout = 2, Mining = 3, Length = 4;
    }

    internal static class Delta
    {
        internal const int Session = 0, Field = 1, Generation = 2, Epoch = 3, Deadline = 4, Mining = 5, Length = 6;
    }
}
