using System;
using Godot;

namespace sMPGWM.Scripts.WorldSystem;

public sealed record PlayerSpawnerDefinition(
    Vector2 Origin,
    int Columns,
    float Spacing,
    float Rotation,
    string LoadoutId)
{
    public Vector2 Position(int index)
    {
        if (index < 0) throw new ArgumentOutOfRangeException(nameof(index));
        Validate();
        var position = Origin + new Vector2(index % Columns * Spacing, (float)(index / Columns) * Spacing);
        if (!position.IsFinite()) throw new ArgumentOutOfRangeException(nameof(index));
        return position;
    }

    internal void Validate()
    {
        if (!Origin.IsFinite() || Columns <= 0 || !float.IsFinite(Spacing) || Spacing <= 0 ||
            !float.IsFinite(Rotation) || string.IsNullOrWhiteSpace(LoadoutId))
            throw new ArgumentException("Invalid player spawner.");
    }
}
