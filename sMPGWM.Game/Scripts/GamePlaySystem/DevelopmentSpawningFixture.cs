using Godot;
using sMPGWM.Scripts.LoadoutSystem;

namespace sMPGWM.Scripts.GamePlaySystem;

internal sealed class DevelopmentSpawningFixture() : SpawningFixture("development-alien-fighters",
    [
        new HostileSpawnRequest("alien_fighter", new Vector2(640, 100), 0, 2, new AlienFighterLoadout()) { SquadId = 1 },
        new HostileSpawnRequest("alien_fighter", new Vector2(640, 300), 0, 2, new AlienFighterLoadout()) { SquadId = 1 }
    ]);
