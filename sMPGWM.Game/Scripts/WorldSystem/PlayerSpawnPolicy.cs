using System;
using Godot;

namespace sMPGWM.Scripts.WorldSystem;

public static class PlayerSpawnPolicy
{
    private const int Columns = 4;
    private const int Spacing = 140;
    public const int MinColumnX = 640;
    public const int MaxColumnX = MinColumnX + (Columns - 1) * Spacing;
    public static Vector2 InitialPosition => new(MinColumnX, 360);

    public static Vector2 Position(int spawnIndex)
    {
        if (spawnIndex < 0) throw new ArgumentOutOfRangeException(nameof(spawnIndex));
        return InitialPosition + new Vector2(spawnIndex % Columns * Spacing, (float)(spawnIndex / Columns) * Spacing);
    }
}
