using sMPGWM.Scripts.WorldSystem;
using sMPGWM.Scripts.SpaceStationSystem;

namespace sMPGWM.Scripts.NetworkSystem;

internal readonly record struct WorldResourcePacket(long Batch, bool Baseline, int Index, int Chunks,
    WorldLootSnapshot[] Loot, long[] Removed, SpaceStationSnapshot[] Stations, WorldLootMotion[] Motion);
