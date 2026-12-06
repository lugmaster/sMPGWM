using System;
using GodotAdvancedLogger.addons.godot_advanced_logger.core;
using Godot;
using sMPGWM.Scripts.MovementSystem;
using sMPGWM.Scripts.UniverseSystem;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Scripts.WorldSystem;

public partial class GameWorld
{
    public bool[] DiscoveredCelestials { get; private set; } = Array.Empty<bool>();
    public CelestialRuntime[] Celestials { get; private set; } = Array.Empty<CelestialRuntime>();
    public event Action<CelestialRuntime, ShipController>? CelestialEntered;
    public event Action<CelestialRuntime, ShipController>? CelestialExited;
    private AreaEffectSimulation? _celestialAreas;
    private ProjectedCelestialIndex? _celestialIndex;
    private int[] _celestialCandidates = Array.Empty<int>();
    private CelestialResidency[] _chunkResidency = Array.Empty<CelestialResidency>();
    private bool _celestialResidencyDirty;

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
        var factor = Universe.ParallaxFactor;
        if (_discoveryIndex == null || _discoveryFactor != factor)
        {
            var bounds = new UniverseBody[Universe.Bodies.Length];
            for (var i = 0; i < bounds.Length; i++)
                bounds[i] = Universe.Bodies[i] with { Radius = Universe.Bodies[i].Radius * 1.1f };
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
                var radius = body.Radius * 1.1f / factor;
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
        var celestials = new CelestialRuntime[manifest.Bodies.Length];
        var bounds = new Rect2[celestials.Length];
        for (var i = 0; i < celestials.Length; i++)
        {
            celestials[i] = new CelestialRuntime(manifest.Bodies[i], manifest);
            bounds[i] = CelestialFootprint.Bounds(manifest.Bodies[i], manifest.ParallaxFactor);
        }
        var index = new ProjectedCelestialIndex(bounds);
        var candidates = new int[celestials.Length];
        var residency = new CelestialResidency[celestials.Length];
        var discovered = new bool[manifest.Bodies.Length];
        Universe = manifest;
        Celestials = celestials;
        _celestialIndex = index;
        _celestialCandidates = candidates;
        _chunkResidency = residency;
        _celestialResidencyDirty = true;
        DiscoveredCelestials = discovered;
        _discoveryIndex = null;
        UpdateCelestialDiscovery();
        UniverseChanged?.Invoke(manifest);
        if (Log.IsEnabled(LogLevel.Debug)) Log.Debug($"Universe installed: identity={manifest.Identity} celestials={manifest.Bodies.Length}.");
    }

    internal void UpdateUniverseChunks()
    {
        if (Universe == null || !AuthoritativeItems) return;
        Span<Vector2> positions = stackalloc Vector2[MovementWire.MaxPlayers];
        var count = 0;
        foreach (var player in _players.Values)
            if (player.ControlledShip is { } ship && count < positions.Length)
                positions[count++] = ship.Position;
        if (UniverseChunks.Update(positions[..count])) _celestialResidencyDirty = true;
    }

    internal void StepCelestialAreas(AbilityRuntime abilities, SimulationStep step)
    {
        if (Universe == null || !AuthoritativeItems) return;
        UpdateUniverseChunks();
        if (_celestialResidencyDirty)
        {
            Array.Clear(_chunkResidency);
            ApplyChunkResidency(UniverseChunks.CachedChunks, CelestialResidency.Cached);
            ApplyChunkResidency(UniverseChunks.ResidentChunks, CelestialResidency.Resident);
            ApplyChunkResidency(UniverseChunks.ActiveChunks, CelestialResidency.Active);
            _celestialResidencyDirty = false;
        }
        if (_celestialAreas == null)
        {
            var sources = new CircularAreaSource[Celestials.Length];
            for (var i = 0; i < sources.Length; i++)
            {
                var celestial = Celestials[i];
                sources[i] = new CircularAreaSource(i + 1, celestial.Position, celestial.Radius,
                    celestial.Body.Role == UniverseBodyRole.Sun ? "sunExposure" : null);
            }
            _celestialAreas = new AreaEffectSimulation(this, abilities, sources);
            _celestialAreas.ShipEntered += OnCelestialEntered;
            _celestialAreas.ShipExited += OnCelestialExited;
        }
        for (var i = 0; i < Celestials.Length; i++)
            Celestials[i].Residency = _chunkResidency[i];
        foreach (var ship in Ships)
        {
            if (!ship.ShipRuntime.IsAlive) continue;
            var chunk = (Vector2)UniverseChunkCoordinator.ChunkAt(ship.Position);
            var rectangle = new Rect2(chunk * UniverseStreamingConfig.ChunkSize, Vector2.One * UniverseStreamingConfig.ChunkSize);
            var count = _celestialIndex!.Query(rectangle, _celestialCandidates);
            for (var candidate = 0; candidate < count; candidate++)
            {
                var index = _celestialCandidates[candidate];
                if (CelestialFootprint.Intersects(Celestials[index].Body, Universe.ParallaxFactor, rectangle))
                    Celestials[index].Residency = CelestialResidency.Active;
            }
        }
        var areas = _celestialAreas;
        for (var i = 0; i < Celestials.Length; i++)
        {
            areas.SetActive(i + 1, Celestials[i].Residency == CelestialResidency.Active);
            if (!ReferenceEquals(_celestialAreas, areas)) return;
        }
        areas.Step(step);
    }

    private void ApplyChunkResidency(System.Collections.Generic.IReadOnlySet<Vector2I> chunks, CelestialResidency residency)
    {
        foreach (var chunk in chunks)
        {
            var rectangle = new Rect2((Vector2)chunk * UniverseStreamingConfig.ChunkSize,
                Vector2.One * UniverseStreamingConfig.ChunkSize);
            var count = _celestialIndex!.Query(rectangle, _celestialCandidates);
            for (var candidate = 0; candidate < count; candidate++)
            {
                var index = _celestialCandidates[candidate];
                if (CelestialFootprint.Intersects(Celestials[index].Body, Universe!.ParallaxFactor, rectangle))
                    _chunkResidency[index] = residency;
            }
        }
    }

    private void OnCelestialEntered(int source, ShipController ship) => CelestialEntered?.Invoke(Celestials[source - 1], ship);
    private void OnCelestialExited(int source, ShipController ship) => CelestialExited?.Invoke(Celestials[source - 1], ship);

    internal void ReleaseCelestialAreaSimulation()
    {
        if (_celestialAreas != null)
        {
            _celestialAreas.ShipEntered -= OnCelestialEntered;
            _celestialAreas.ShipExited -= OnCelestialExited;
            _celestialAreas.Dispose();
        }
        _celestialAreas = null;
    }

    private void ClearCelestials()
    {
        ReleaseCelestialAreaSimulation();
        Celestials = Array.Empty<CelestialRuntime>();
        _celestialIndex = null;
        _celestialCandidates = Array.Empty<int>();
        _chunkResidency = Array.Empty<CelestialResidency>();
        DiscoveredCelestials = Array.Empty<bool>();
    }
}
