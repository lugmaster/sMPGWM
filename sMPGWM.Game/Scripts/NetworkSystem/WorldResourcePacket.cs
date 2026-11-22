using sMPGWM.Scripts.AsteroidSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Scripts.NetworkSystem;

internal sealed record WorldResourcePacket(long Batch, bool Baseline, int Index, int Chunks,
    AsteroidMiningSnapshot[] Asteroids, WorldLootSnapshot[] Loot, long[] Removed);
