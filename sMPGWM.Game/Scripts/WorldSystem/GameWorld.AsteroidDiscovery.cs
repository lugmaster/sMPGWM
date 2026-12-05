using System;
using System.Collections.Generic;
using Godot;
using sMPGWM.Scripts.AsteroidSystem;
using sMPGWM.Scripts.GameConfigSystem;
using sMPGWM.Scripts.UniverseSystem;

namespace sMPGWM.Scripts.WorldSystem;

public partial class GameWorld
{
    private readonly AsteroidDiscoveryStore _fieldDiscoveries = new();
    private readonly Dictionary<int, string> _discoveryAccounts = new();
    private readonly HashSet<int> _localFieldDiscoveries = new();
    private Dictionary<Vector2I, List<AsteroidFieldRecord>> _fieldDiscoveryChunks = new();
    private HashSet<int> _descriptorIds = new();
    public IReadOnlyList<AsteroidFieldRecord> AsteroidFieldDescriptors { get; private set; } = Array.Empty<AsteroidFieldRecord>();
    public event Action? AsteroidDiscoveryChanged;

    public void SetAsteroidFieldDescriptors(IReadOnlyList<AsteroidFieldRecord> fields)
    {
        var copy = new AsteroidFieldRecord[fields.Count];
        var ids = new HashSet<int>();
        for (var i = 0; i < copy.Length; i++)
        {
            var field = fields[i];
            if (field == null || field.FieldId <= 0 || !ids.Add(field.FieldId) || !field.Center.IsFinite() ||
                !float.IsFinite(field.Radius) || field.Radius <= 0) throw new ArgumentException("Invalid asteroid field descriptor.");
            copy[i] = field;
        }
        var chunks = new Dictionary<Vector2I, List<AsteroidFieldRecord>>();
        var membershipCount = 0L;
        var approach = AsteroidPreparation.Current?.Definitions.Generation.DiscoveryDistance ?? 0;
        foreach (var field in copy)
        {
            var reach = Vector2.One * (float)(field.Radius + approach);
            var min = UniverseChunkCoordinator.ChunkAt(field.Center - reach);
            var max = UniverseChunkCoordinator.ChunkAt(field.Center + reach);
            var width = (long)max.X - min.X + 1;
            var height = (long)max.Y - min.Y + 1;
            if (width <= 0 || height <= 0 || width > 262144 || height > 262144)
                throw new ArgumentException("Asteroid discovery index exceeds its membership safety limit.");
            membershipCount += width * height;
            if (membershipCount > 262144) throw new ArgumentException("Asteroid discovery index exceeds its membership safety limit.");
            for (var y = min.Y; y <= max.Y; y++)
            for (var x = min.X; x <= max.X; x++)
            {
                var chunk = new Vector2I(x, y);
                if (!chunks.TryGetValue(chunk, out var entries)) chunks.Add(chunk, entries = new());
                entries.Add(field);
            }
        }
        _fieldDiscoveryChunks = chunks;
        _descriptorIds = ids;
        _asteroidQueryFields.EnsureCapacity(copy.Length);
        AsteroidFieldDescriptors = Array.AsReadOnly(copy);
        AsteroidDiscoveryChanged?.Invoke();
    }

    public void UpdateAsteroidDiscovery()
    {
        if (!AuthoritativeItems) return;
        var approach = AsteroidPreparation.Current?.Definitions.Generation.DiscoveryDistance ?? 0;
        foreach (var player in Participants)
        {
            if (!_discoveryAccounts.TryGetValue(player.ControllingPeerId, out var account) ||
                player.ControlledShip is not { } ship || !GodotObject.IsInstanceValid(ship) ||
                !_fieldDiscoveryChunks.TryGetValue(UniverseChunkCoordinator.ChunkAt(ship.Position), out var candidates)) continue;
            foreach (var field in candidates)
            {
                var reach = field.Radius + approach;
                if (ship.Position.DistanceSquaredTo(field.Center) <= reach * reach && _fieldDiscoveries.Discover(account, field.FieldId))
                    AsteroidDiscoveryChanged?.Invoke();
            }
        }
    }

    public bool IsAsteroidFieldDiscovered(int field) =>
        GameConfig.Development && GameConfig.UseDevAsteroidReveal ||
        (AuthoritativeItems ? LocalParticipant != null && _discoveryAccounts.TryGetValue(LocalParticipant.ControllingPeerId, out var account) &&
            _fieldDiscoveries.Contains(account, field) : _localFieldDiscoveries.Contains(field));

    public int AsteroidDiscoveryRevision(int peer) => _discoveryAccounts.TryGetValue(peer, out var account) ? _fieldDiscoveries.Count(account) : 0;
    public int[] CaptureAsteroidDiscoveries(int peer) => _discoveryAccounts.TryGetValue(peer, out var account) ? _fieldDiscoveries.Capture(account) : Array.Empty<int>();
    public bool ApplyAsteroidDiscoveries(int[] fields)
    {
        foreach (var field in fields) if (!_descriptorIds.Contains(field)) return false;
        _localFieldDiscoveries.Clear();
        foreach (var field in fields) _localFieldDiscoveries.Add(field);
        AsteroidDiscoveryChanged?.Invoke();
        return true;
    }

    private void ClearAsteroidDiscovery()
    {
        _fieldDiscoveries.Clear();
        _discoveryAccounts.Clear();
        _localFieldDiscoveries.Clear();
        _descriptorIds.Clear();
        _fieldDiscoveryChunks.Clear();
        AsteroidFieldDescriptors = Array.Empty<AsteroidFieldRecord>();
        AsteroidDiscoveryChanged?.Invoke();
    }
}
