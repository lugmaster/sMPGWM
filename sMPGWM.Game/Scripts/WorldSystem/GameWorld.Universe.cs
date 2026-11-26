using System;
using Godot;
using sMPGWM.Scripts.MovementSystem;
using sMPGWM.Scripts.UniverseSystem;

namespace sMPGWM.Scripts.WorldSystem;

public partial class GameWorld
{
    public UniverseManifest? Universe { get; private set; }
    public UniverseChunkCoordinator UniverseChunks { get; } = new();
    public event Action<UniverseManifest>? UniverseChanged;

    public void InstallUniverse(UniverseManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        if (ReferenceEquals(Universe, manifest)) return;
        if (Universe != null)
            throw new InvalidOperationException("A running world's universe cannot be replaced.");
        Universe = manifest;
        UniverseChanged?.Invoke(manifest);
    }

    internal void UpdateUniverseChunks()
    {
        if (Universe == null || !AuthoritativeItems) return;
        Span<Vector2> positions = stackalloc Vector2[MovementWire.MaxPlayers];
        var count = 0;
        foreach (var player in _players.Values)
            if (player.ControlledShip is { } ship && count < positions.Length)
                positions[count++] = ship.Position;
        UniverseChunks.Update(positions[..count]);
    }
}
