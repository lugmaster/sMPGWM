namespace sMPGWM.Scripts.AsteroidSystem;
public static class AsteroidSeed
{
    public static ulong Derive(ulong seed, long identity, long generation, ulong purpose)
        => Mix(seed ^ Mix(unchecked((ulong)identity)) ^ Mix(unchecked((ulong)generation) + purpose));
    public static ulong Mix(ulong value)
    {
        value = unchecked((value ^ (value >> 30)) * 0xBF58476D1CE4E5B9UL);
        value = unchecked((value ^ (value >> 27)) * 0x94D049BB133111EBUL);
        return value ^ (value >> 31);
    }
}
