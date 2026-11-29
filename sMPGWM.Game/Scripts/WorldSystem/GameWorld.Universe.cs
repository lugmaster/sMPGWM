using System;
using Godot;
using sMPGWM.Scripts.GameConfigSystem;
using sMPGWM.Scripts.MovementSystem;
using sMPGWM.Scripts.UniverseSystem;

namespace sMPGWM.Scripts.WorldSystem;

public partial class GameWorld
{
    public bool[] DiscoveredCelestials { get; private set; } = Array.Empty<bool>();

    public void RevealSystem(int systemId)
    {
        if (Universe == null) return;
        for (var i = 0; i < Universe.Bodies.Length; i++)
            if (Universe.Bodies[i].SystemId == systemId) DiscoveredCelestials[i] = true;
    }

    private ProjectedCelestialIndex? _discoveryIndex;
    private int[] _discoveryCandidates = Array.Empty<int>();
    private float _discoveryFactor;

    public void UpdateCelestialDiscovery()
    {
        if (Universe == null) return;
        var factor = GameConfig.CelestialParallaxFactor;
        if (_discoveryIndex == null || _discoveryFactor != factor)
        {
            var bounds = new UniverseBody[Universe.Bodies.Length];
            for (var i = 0; i < bounds.Length; i++)
                bounds[i] = Universe.Bodies[i] with { Radius = Universe.Bodies[i].CoreRadius * 1.1f };
            _discoveryIndex = new ProjectedCelestialIndex(bounds, factor);
            _discoveryCandidates = new int[bounds.Length];
            _discoveryFactor = factor;
        }
        foreach (var player in Participants)
        {
            if (player.ControlledShip is not { } ship || !GodotObject.IsInstanceValid(ship)) continue;
            var position = ship.Position;
            var count = _discoveryIndex.Query(new Rect2(position * factor, Vector2.Zero), _discoveryCandidates);
            for (var candidate = 0; candidate < count; candidate++)
            {
                var i = _discoveryCandidates[candidate];
                if (DiscoveredCelestials[i]) continue;
                var body = Universe.Bodies[i];
                var radius = body.CoreRadius * 1.1f / factor;
                if (position.DistanceSquaredTo(body.Position) <= radius * radius) DiscoveredCelestials[i] = true;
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
        _discoveryIndex = null;
        UpdateCelestialDiscovery();
        if (GameConfig.Development && GameConfig.UseDevMapReveal)
            Array.Fill(DiscoveredCelestials, true);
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
