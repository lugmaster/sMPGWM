using System;
using System.Collections.Generic;
using Godot;
using sMPGWM.Scripts.CollisionSystem;

namespace sMPGWM.Scripts.AsteroidSystem;

public sealed class AsteroidPool : IDisposable
{
    private sealed class Entry
    {
        internal readonly AsteroidBody Body;
        internal readonly CollisionShape2D[] Shapes;
        internal readonly int Appearance;
        internal long InstanceId;

        internal Entry(int appearance, PreparedAsteroidAppearance asset)
        {
            Appearance = appearance;
            Body = new AsteroidBody
            {
                Name = "Asteroid", Visible = false, CollisionLayer = 0, CollisionMask = 0,
                ProcessMode = Node.ProcessModeEnum.Disabled, DisableMode = CollisionObject2D.DisableModeEnum.Remove
            };
            try
            {
                Body.AddChild(new Sprite2D { Texture = asset.Texture, Centered = true });
                Shapes = new CollisionShape2D[asset.Shapes.Count];
                for (var i = 0; i < Shapes.Length; i++)
                {
                    Shapes[i] = new CollisionShape2D { Shape = asset.Shapes[i], Disabled = true };
                    Body.AddChild(Shapes[i]);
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
            InstanceId = 0;
            Body.AsteroidInstanceId = 0;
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

    public AsteroidPool(Node parent, PreparedAsteroidCatalogue assets, IReadOnlyList<AsteroidInstanceRecord> population)
    {
        RequireSafeBoundary();
        if (population.Count > AsteroidBaselineProtocol.MaxInstances)
            throw new ArgumentException("Asteroid pool population exceeds 256 instances.");
        var counts = new int[assets.Appearances.Count];
        var ids = new HashSet<long>();
        foreach (var record in population)
        {
            Validate(record, counts.Length);
            if (!ids.Add(record.InstanceId)) throw new ArgumentException("Duplicate asteroid instance identity.");
            counts[record.AppearanceIndex]++;
        }
        Capacity = population.Count;
        _active = new Entry[Capacity];
        _buckets = new Bucket[counts.Length];
        _root = new Node2D { Name = "AsteroidPool" };
        try
        {
            for (var i = 0; i < counts.Length; i++)
            {
                var bucket = new Bucket(counts[i]);
                _buckets[i] = bucket;
                for (var j = 0; j < counts[i]; j++)
                {
                    var entry = new Entry(i, assets.Appearances[i]);
                    bucket.Free[bucket.Count++] = entry;
                    _root.AddChild(entry.Body);
                }
            }
            parent.AddChild(_root);
            if (_root.GetParent() != parent)
                throw new InvalidOperationException("Asteroid pool parent is not ready to accept nodes.");
        }
        catch { _root.Free(); throw; }
    }

    public StaticBody2D Activate(AsteroidInstanceRecord record)
    {
        RequireAvailable();
        Validate(record, _buckets.Length);
        for (var i = 0; i < ActiveCount; i++)
            if (_active[i].InstanceId == record.InstanceId)
                throw new InvalidOperationException("Asteroid instance is already active.");
        var bucket = _buckets[record.AppearanceIndex];
        if (bucket.Count == 0) throw new InvalidOperationException("Asteroid pool exhausted; instances must be prewarmed before activation.");
        var entry = bucket.Free[--bucket.Count];
        bucket.Free[bucket.Count] = null!;
        entry.InstanceId = record.InstanceId;
        entry.Body.AsteroidInstanceId = record.InstanceId;
        entry.Body.Transform = new Transform2D(record.Rotation, record.Position);
        entry.Body.ProcessMode = Node.ProcessModeEnum.Inherit;
        entry.Body.CollisionLayer = CollisionLayers.Asteroid;
        foreach (var shape in entry.Shapes) shape.Disabled = false;
        entry.Body.Visible = true;
        _active[ActiveCount++] = entry;
        return entry.Body;
    }

    public void Release(long instanceId)
    {
        RequireAvailable();
        for (var i = 0; i < ActiveCount; i++)
        {
            var entry = _active[i];
            if (entry.InstanceId != instanceId) continue;
            entry.Reset();
            var bucket = _buckets[entry.Appearance];
            bucket.Free[bucket.Count++] = entry;
            _active[i] = _active[--ActiveCount];
            _active[ActiveCount] = null!;
            return;
        }
        throw new InvalidOperationException("Asteroid instance is not active.");
    }

    public void Suppress(long instanceId)
    {
        for (var i = 0; i < ActiveCount; i++)
            if (_active[i].InstanceId == instanceId)
            {
                _active[i].Body.CollisionLayer = 0;
                _active[i].Body.Visible = false;
                return;
            }
    }

    public void ReleaseAll()
    {
        RequireAvailable();
        while (ActiveCount > 0) Release(_active[ActiveCount - 1].InstanceId);
    }

    private static void Validate(AsteroidInstanceRecord record, int appearances)
    {
        if (record == null || record.InstanceId <= 0 || record.InstanceId == long.MaxValue || record.FieldId <= 0 ||
            record.AppearanceIndex < 0 || record.AppearanceIndex >= appearances || !record.Position.IsFinite() || !float.IsFinite(record.Rotation))
            throw new ArgumentException("Invalid asteroid instance record.");
    }

    private void RequireAvailable()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        RequireSafeBoundary();
    }

    private static void RequireSafeBoundary()
    {
        if (Engine.IsInPhysicsFrame())
            throw new InvalidOperationException("Apply asteroid pool changes at a deferred idle boundary before gameplay activation.");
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
        System.Array.Clear(_active);
        foreach (var bucket in _buckets) System.Array.Clear(bucket.Free);
    }
}
