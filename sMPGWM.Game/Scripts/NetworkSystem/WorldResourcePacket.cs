using sMPGWM.Scripts.AsteroidSystem;
using sMPGWM.Scripts.WorldSystem;
using sMPGWM.Scripts.SpaceStationSystem;

namespace sMPGWM.Scripts.NetworkSystem;

internal sealed record WorldResourcePacket(long Batch, bool Baseline, int Index, int Chunks,
    AsteroidMiningSnapshot[] Asteroids, WorldLootSnapshot[] Loot, long[] Removed, SpaceStationSnapshot[] Stations);
