namespace sMPGWM.Scripts.NetworkSystem;

public static class NetworkChannels
{
    public const int State = 0;
    public const int Control = 1;
    public const int Realtime = 2;
    // GodotSteam 4.23.2's send bound excludes the highest configured lane.
    public const int SteamLaneCount = Realtime + 2;
}
