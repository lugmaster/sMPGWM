using System;
using System.Collections.Generic;
using Godot;
using sMPGWM.Scripts.CollisionSystem;
using sMPGWM.Scripts.VfxSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Scripts.SpaceStationSystem;

public sealed class SpaceStationPool : IDisposable
{
    private sealed class Entry
    {
        internal readonly SpaceStationBody Body;
        internal readonly TurretVisuals? Turrets;
        internal readonly CollisionShape2D[] Shapes;
        internal readonly int DefinitionIndex;
        internal long Id;

        internal Entry(SpaceStationInstance station, PreparedSpaceStationAssets assets)
        {
            DefinitionIndex = station.DefinitionIndex;
            Body = new SpaceStationBody
            {
                Name = "SpaceStation", Visible = false, CollisionLayer = 0, CollisionMask = 0, ZIndex = -1,
                ProcessMode = Node.ProcessModeEnum.Disabled, DisableMode = CollisionObject2D.DisableModeEnum.Remove
            };
            Shapes = new CollisionShape2D[assets.Shapes.Length];
            try
            {
                Body.AddChild(new Sprite2D { Name = "StationSprite", Texture = assets.Texture, Centered = true });
                for (var i = 0; i < Shapes.Length; i++)
                {
                    Shapes[i] = new CollisionShape2D { Shape = assets.Shapes[i], Disabled = true };
                    Body.AddChild(Shapes[i]);
                }
                if (station.Turrets is { } turrets) Turrets = new(Body, turrets);
                if (station.Definition.Icon?.IconTexture is { } icon)
                {
                    var size = icon.GetSize();
                    var scale = 24f / Math.Max(1f, Math.Max(size.X, size.Y));
                    Body.AddChild(new Sprite2D
                    {
                        Name = "StationIcon", Texture = icon, Centered = true,
                        Position = new Vector2(0, Turrets == null ? -24 : -64), Scale = Vector2.One * scale, ZIndex = 1
                    });
                }
            }
            catch { Body.Free(); throw; }
        }

        internal void Reset()
        {
            Body.Visible = false;
            Body.CollisionLayer = 0;
            Body.CollisionMask = 0;
            foreach (var shape in Shapes) shape.Disabled = true;
            Body.ProcessMode = Node.ProcessModeEnum.Disabled;
            Body.Transform = Transform2D.Identity;
            Id = 0;
            Body.StationInstanceId = 0;
        }
    }

    private sealed class Bucket(int capacity)
    {
        internal readonly Entry[] Free = new Entry[capacity];
        internal int Count;
    }

    private readonly Node2D _root;
    private readonly Bucket[] _buckets;
    private readonly Entry[] _active;
    private bool _disposed;
    public int Capacity { get; }
    public int ActiveCount { get; private set; }
    internal SpaceStationBody ActiveBody(int index) => _active[index].Body;

    internal void AimShot(long stationId, int mount, float angle)
    {
        for (var i = 0; i < ActiveCount; i++)
        {
            var entry = _active[i];
            if (entry.Id != stationId) continue;
            entry.Turrets?.AimShot(mount, angle);
            return;
        }
    }

    internal void AimTurrets(GameWorld world)
    {
        for (var i = 0; i < ActiveCount; i++)
        {
            var entry = _active[i];
            entry.Turrets?.Aim(world, entry.Body.FactionId);
        }
    }

    public SpaceStationPool(Node parent, PreparedSpaceStationCatalogue assets, IReadOnlyList<SpaceStationInstance> population)
    {
        RequireSafeBoundary();
        if (population.Count > SpaceStationSnapshot.MaxStations) throw new ArgumentException("Station pool population exceeds its limit.");
        var counts = new int[assets.Count];
        var ids = new HashSet<long>();
        foreach (var station in population)
        {
            Validate(station, counts.Length);
            if (!ids.Add(station.Id)) throw new ArgumentException("Duplicate station identity.");
            counts[station.DefinitionIndex]++;
        }
        Capacity = population.Count;
        _active = new Entry[Capacity];
        _buckets = new Bucket[counts.Length];
        _root = new Node2D { Name = "SpaceStationPool" };
        try
        {
            for (var i = 0; i < counts.Length; i++) _buckets[i] = new Bucket(counts[i]);
            foreach (var station in population)
            {
                var bucket = _buckets[station.DefinitionIndex];
                var entry = new Entry(station, assets.Get(station.DefinitionIndex));
                bucket.Free[bucket.Count++] = entry;
                _root.AddChild(entry.Body);
            }
            parent.AddChild(_root);
            if (_root.GetParent() != parent) throw new InvalidOperationException("Station pool parent cannot accept nodes.");
        }
        catch { _root.Free(); throw; }
    }

    public SpaceStationBody Activate(SpaceStationInstance station)
    {
        RequireAvailable();
        Validate(station, _buckets.Length);
        if (station.Runtime.Destroyed) throw new InvalidOperationException("Destroyed stations cannot activate.");
        for (var i = 0; i < ActiveCount; i++)
            if (_active[i].Id == station.Id) throw new InvalidOperationException("Station is already active.");
        var bucket = _buckets[station.DefinitionIndex];
        if (bucket.Count == 0) throw new InvalidOperationException("Station pool exhausted.");
        var entry = bucket.Free[--bucket.Count];
        bucket.Free[bucket.Count] = null!;
        entry.Id = station.Id;
        entry.Body.StationInstanceId = station.Id;
        entry.Body.FactionId = station.Definition.FactionId;
        entry.Body.Transform = new Transform2D(0, station.Position);
        entry.Body.ProcessMode = Node.ProcessModeEnum.Inherit;
        entry.Body.CollisionLayer = CollisionLayers.Structure;
        foreach (var shape in entry.Shapes) shape.Disabled = false;
        entry.Body.Visible = true;
        _active[ActiveCount++] = entry;
        return entry.Body;
    }

    public void Release(long id)
    {
        RequireAvailable();
        for (var i = 0; i < ActiveCount; i++)
        {
            var entry = _active[i];
            if (entry.Id != id) continue;
            entry.Reset();
            var bucket = _buckets[entry.DefinitionIndex];
            bucket.Free[bucket.Count++] = entry;
            _active[i] = _active[--ActiveCount];
            _active[ActiveCount] = null!;
            return;
        }
        throw new InvalidOperationException("Station is not active.");
    }

    public void Suppress(long id)
    {
        for (var i = 0; i < ActiveCount; i++)
            if (_active[i].Id == id)
            {
                _active[i].Body.CollisionLayer = 0;
                _active[i].Body.Visible = false;
                return;
            }
    }

    private static void Validate(SpaceStationInstance station, int definitions)
    {
        if (station == null || station.Id <= 0 || station.Id == long.MaxValue ||
            station.DefinitionIndex < 0 || station.DefinitionIndex >= definitions || !station.Position.IsFinite())
            throw new ArgumentException("Invalid station instance.");
    }

    private void RequireAvailable()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        RequireSafeBoundary();
    }

    private static void RequireSafeBoundary()
    {
        if (Engine.IsInPhysicsFrame()) throw new InvalidOperationException("Reconcile station pooling at an idle boundary.");
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        ActiveCount = 0;
        if (!GodotObject.IsInstanceValid(_root)) return;
        _root.Visible = false;
        if (Engine.IsInPhysicsFrame()) _root.QueueFree();
        else _root.Free();
        Array.Clear(_active);
        foreach (var bucket in _buckets) Array.Clear(bucket.Free);
    }
}
