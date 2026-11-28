using System;
using Godot;
using sMPGWM.Scripts.MovementSystem;
using sMPGWM.Scripts.UniverseSystem;

namespace sMPGWM.Scripts.WorldSystem;

public partial class GameWorld
{
    public CelestialPresenter? CelestialPresentation { get; set; }
    public bool[] DiscoveredCelestials { get; private set; } = Array.Empty<bool>();

    public void RevealSystem(int systemId)
    {
        if (Universe == null) return;
        for (var i = 0; i < Universe.Bodies.Length; i++)
            if (Universe.Bodies[i].SystemId == systemId) DiscoveredCelestials[i] = true;
    }

    public void UpdateCelestialDiscovery()
    {
        if (Universe == null) return;
        var factor = GameConfigSystem.GameConfig.CelestialParallaxFactor;
        for (var i = 0; i < Universe.Bodies.Length; i++)
        {
            if (DiscoveredCelestials[i]) continue;
            var body = Universe.Bodies[i];
            var radius = body.CoreRadius * 1.1f / factor;
            foreach (var player in Participants)
                if (player.ControlledShip is { } ship && GodotObject.IsInstanceValid(ship) &&
                    ship.Position.DistanceSquaredTo(body.Position) <= radius * radius)
                {
                    DiscoveredCelestials[i] = true;
                    break;
                }
        }
    }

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
        DiscoveredCelestials = new bool[manifest.Bodies.Length];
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
