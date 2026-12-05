using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Scripts.NetworkSystem;

public sealed record NetworkStartupData(NetworkRole Role, NetworkType Type,
    int MaxPlayers, int ConnectionTimeoutMs, string Address = "", int Port = 0, ulong LobbyId = 0)
{
    internal int AsteroidFrequency { get; init; } = 1;
    public PlayerStartupData PlayerStartupData { get; init; } = PlayerStartupData.Create();
    public RestoredWorldState? RestoredWorldState { get; init; }
    public WorldPopulationDefinition? Population { get; init; }
    internal AsteroidSystem.AsteroidFieldLayout? AsteroidLayout { get; init; }
    internal SpaceStationSystem.SpaceStationSnapshot[]? Stations { get; init; }
    internal UniverseSystem.UniverseManifest? Universe { get; init; }
}
