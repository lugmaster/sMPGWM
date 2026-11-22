using System;
using Godot;

namespace sMPGWM.Scripts.WorldSystem;

public static class PlayerSpawnPolicy
{
    public static float MinColumnX => DevelopmentWorldFixture.DefaultPlayerSpawner.Origin.X;
    public static float MaxColumnX => DevelopmentWorldFixture.DefaultPlayerSpawner.Position(
        DevelopmentWorldFixture.DefaultPlayerSpawner.Columns - 1).X;
    public static Vector2 InitialPosition => DevelopmentWorldFixture.DefaultPlayerSpawner.Origin;

    public static Vector2 Position(int spawnIndex)
    {
        if (spawnIndex < 0) throw new ArgumentOutOfRangeException(nameof(spawnIndex));
        return DevelopmentWorldFixture.DefaultPlayerSpawner.Position(spawnIndex);
    }
}
