using Godot;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Scripts.GamePlaySystem;

/// <summary>Development-only spawn arrangement, scoped to one fresh host session.</summary>
internal sealed class DevelopmentSpawningFixture
{
    private bool _applied;

    public void Apply(GameWorld world)
    {
        if (_applied || !world.AuthoritativeItems || world.IsRestored) return;
        world.SpawnHostileShip("alien_fighter", new Vector2(640, 100), 0, 2);
        _applied = true;
    }
}
