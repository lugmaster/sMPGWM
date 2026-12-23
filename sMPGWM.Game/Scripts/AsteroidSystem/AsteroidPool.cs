using System;
using System.Collections.Generic;
using Godot;
using sMPGWM.Scripts.CollisionSystem;

namespace sMPGWM.Scripts.AsteroidSystem;

public sealed class AsteroidPool : IDisposable
{
    private static readonly StringName HoverParameter = new("hovered");
    private sealed class Entry
    {
        internal readonly AsteroidBody Body;
        internal readonly Sprite2D Sprite;
        internal readonly CollisionShape2D[] Shapes;
        internal long InstanceId;
        internal long Lease;
        internal int ShapeCount;
        internal int BoundShapeCount;

        internal Entry(int shapeCapacity)
        {
            Body = new AsteroidBody { Name = "Asteroid", Visible = false, CollisionLayer = 0, CollisionMask = 0,
                ProcessMode = Node.ProcessModeEnum.Disabled, DisableMode = CollisionObject2D.DisableModeEnum.Remove };
            Sprite = new Sprite2D { Centered = true };
            Shapes = new CollisionShape2D[shapeCapacity];
            try { Body.AddChild(Sprite); }
            catch { Body.Free(); throw; }
        }

        internal void EnsureShapes(int count)
        {
            if (count > Shapes.Length) throw new InvalidOperationException("Asteroid appearance exceeds its shell shape capacity.");
            while (ShapeCount < count)
            {
                var shape = new CollisionShape2D { Disabled = true, Visible = false };
                try
                {
                    Body.AddChild(shape);
                    if (shape.GetParent() != Body) throw new InvalidOperationException("Asteroid shape parent is not ready.");
                    Shapes[ShapeCount++] = shape;
                }
                catch { shape.Free(); throw; }
            }
        }

        internal void Reset()
        {
            Body.Visible = false;
            Body.CollisionLayer = 0;
            Body.CollisionMask = 0;
            Body.ProcessMode = Node.ProcessModeEnum.Disabled;
            for (var i = 0; i < BoundShapeCount; i++) Shapes[i].Disabled = true;
            BoundShapeCount = 0;
            InstanceId = 0;
            Lease = 0;
            Body.AsteroidInstanceId = 0;
            Body.FieldId = 0;
            Body.Generation = 0;
            Body.Slot = -1;
            Body.FieldCanvas = default;
        }
    }

    private readonly Node2D _root;
    private readonly PreparedAsteroidCatalogue _assets;
    private readonly Stack<Entry> _free = new();
    private readonly Dictionary<long, Entry> _active = new();
    private Entry? _hovered;
    private readonly Dictionary<int, Rid> _fieldCanvases = new();
    private readonly int _shapeCapacity;
    private readonly int _maximumBodies;
    private bool _disposed;
    public int Capacity { get; private set; }
    public int ActiveCount => _active.Count;
    public int ShapeCapacity => _shapeCapacity;
    public int ShapeNodeCount { get; private set; }
    public bool Contains(long instanceId) => _active.ContainsKey(instanceId);
    public bool Contains(long instanceId, long lease) => _active.TryGetValue(instanceId, out var entry) && entry.Lease == lease;

    internal void SetHovered(long instanceId, Material? material)
    {
        if ((_hovered?.InstanceId ?? 0) == instanceId) return;
        ClearHover();
        if (material == null || !_active.TryGetValue(instanceId, out var entry)) return;
        _hovered = entry;
        entry.Sprite.Material = material;
        entry.Sprite.SetInstanceShaderParameter(HoverParameter, true);
    }

    private void ClearHover()
    {
        if (_hovered == null) return;
        _hovered.Sprite.SetInstanceShaderParameter(HoverParameter, default);
        _hovered.Sprite.Material = null;
        _hovered = null;
    }

    // TEST-SUPPORT: ASTEROID-POOL-FIXTURE-CAPACITY-001
    // Tests: sMPGWM.Tests.AsteroidPoolTests
    // Tests: sMPGWM.Tests.AsteroidShipCollisionTests
    public AsteroidPool(Node parent, PreparedAsteroidCatalogue assets, IReadOnlyList<AsteroidInstanceRecord> population)
        : this(parent, assets, population.Count, population.Count) { }

    public AsteroidPool(Node parent, PreparedAsteroidCatalogue assets, int initialCapacity, int maximumBodies)
    {
        RequireSafeBoundary();
        _assets = assets;
        _maximumBodies = maximumBodies;
        foreach (var asset in assets.Appearances) _shapeCapacity = Math.Max(_shapeCapacity, asset.Shapes.Count);
        _root = new Node2D { Name = "AsteroidPool" };
        try
        {
            parent.AddChild(_root);
            if (_root.GetParent() != parent) throw new InvalidOperationException("Asteroid pool parent is not ready.");
            EnsureCapacity(initialCapacity);
        }
        catch { _root.Free(); throw; }
    }

    public void EnsureCapacity(int capacity)
    {
        RequireAvailable();
        if (capacity > _maximumBodies) throw new InvalidOperationException($"Asteroid native body budget exceeded: {capacity} > {_maximumBodies}.");
        _free.EnsureCapacity(capacity);
        _active.EnsureCapacity(capacity);
        while (Capacity < capacity)
        {
            var entry = new Entry(_shapeCapacity);
            try
            {
                _root.AddChild(entry.Body);
                if (entry.Body.GetParent() != _root) throw new InvalidOperationException("Asteroid body parent is not ready.");
                entry.EnsureShapes(_shapeCapacity);
                _free.Push(entry);
                Capacity++;
                ShapeNodeCount += entry.ShapeCount;
            }
            catch { entry.Body.Free(); throw; }
        }
    }

    // TEST-SUPPORT: ASTEROID-POOL-IMMEDIATE-ACTIVATION-001
    // Tests: sMPGWM.Tests.AsteroidPoolTests
    // Tests: sMPGWM.Tests.AsteroidShipCollisionTests
    public StaticBody2D Activate(AsteroidInstanceRecord record, long generation = 1, int slot = 0) => Bind(record, generation, slot, true, 0);

    public void Prepare(AsteroidInstanceRecord record, long generation, int slot, long lease = 0) => Bind(record, generation, slot, false, lease);

    public void Commit(long instanceId)
    {
        RequireAvailable();
        var entry = _active[instanceId];
        entry.Body.Visible = true;
    }

    public void PublishField(int fieldId)
    {
        RequireAvailable();
        if (_fieldCanvases.TryGetValue(fieldId, out var canvas)) RenderingServer.CanvasItemSetVisible(canvas, true);
    }

    public void HideField(int fieldId)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_fieldCanvases.TryGetValue(fieldId, out var canvas)) RenderingServer.CanvasItemSetVisible(canvas, false);
    }

    private Rid GetFieldCanvas(int fieldId)
    {
        if (_fieldCanvases.TryGetValue(fieldId, out var canvas)) return canvas;
        canvas = RenderingServer.CanvasItemCreate();
        try
        {
            RenderingServer.CanvasItemSetParent(canvas, _root.GetCanvasItem());
            RenderingServer.CanvasItemSetVisible(canvas, false);
            _fieldCanvases.Add(fieldId, canvas);
            return canvas;
        }
        catch { RenderingServer.FreeRid(canvas); throw; }
    }

    private StaticBody2D Bind(AsteroidInstanceRecord record, long generation, int slot, bool publish, long lease)
    {
        RequireAvailable();
        if (record.InstanceId <= 0 || record.FieldId <= 0 || record.AppearanceIndex < 0 ||
            record.AppearanceIndex >= _assets.Appearances.Count || !record.Position.IsFinite() || !float.IsFinite(record.Rotation))
            throw new ArgumentException("Invalid asteroid instance record.");
        if (_active.ContainsKey(record.InstanceId)) throw new InvalidOperationException("Asteroid instance is already active.");
        if (_free.Count == 0) throw new InvalidOperationException("Asteroid pool exhausted; prepare capacity before activation.");
        var entry = _free.Pop();
        var asset = _assets.Appearances[record.AppearanceIndex];
        var registered = false;
        try
        {
            var canvas = GetFieldCanvas(record.FieldId);
            RenderingServer.CanvasItemSetVisible(canvas, publish);
            // Keep pooled body nodes in place; one server ancestor publishes the field without recursive visibility updates.
            entry.Body.FieldCanvas = canvas;
            RenderingServer.CanvasItemSetParent(entry.Body.GetCanvasItem(), canvas);
            entry.InstanceId = record.InstanceId;
            entry.Lease = lease;
            entry.Body.AsteroidInstanceId = record.InstanceId;
            entry.Body.FieldId = record.FieldId;
            entry.Body.Generation = generation;
            entry.Body.Slot = slot;
            entry.Sprite.Texture = asset.Texture;
            entry.Body.Transform = new Transform2D(record.Rotation, record.Position);
            entry.BoundShapeCount = asset.Shapes.Count;
            for (var i = 0; i < asset.Shapes.Count; i++) { entry.Shapes[i].Shape = asset.Shapes[i]; entry.Shapes[i].Disabled = false; }
            _active.Add(record.InstanceId, entry);
            registered = true;
            entry.Body.ProcessMode = Node.ProcessModeEnum.Inherit;
            entry.Body.CollisionLayer = CollisionLayers.Asteroid;
            entry.Body.Visible = publish;
            return entry.Body;
        }
        catch
        {
            if (registered) _active.Remove(record.InstanceId);
            try { entry.Reset(); }
            finally { _free.Push(entry); }
            throw;
        }
    }

    public void Release(long instanceId)
    {
        RequireAvailable();
        if (!_active.Remove(instanceId, out var entry)) throw new InvalidOperationException("Asteroid instance is not active.");
        if (_hovered == entry) ClearHover();
        entry.Reset();
        _free.Push(entry);
    }

    public void Suppress(long instanceId)
    {
        if (_hovered?.InstanceId == instanceId) ClearHover();
        if (_active.TryGetValue(instanceId, out var entry)) { entry.Body.CollisionLayer = 0; entry.Body.Visible = false; }
    }

    public void ReleaseAll()
    {
        RequireAvailable();
        ClearHover();
        foreach (var entry in _active.Values) { entry.Reset(); _free.Push(entry); }
        _active.Clear();
        foreach (var canvas in _fieldCanvases.Values) RenderingServer.CanvasItemSetVisible(canvas, false);
    }

    private void RequireAvailable()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        RequireSafeBoundary();
    }

    private static void RequireSafeBoundary()
    {
        if (Engine.IsInPhysicsFrame()) throw new InvalidOperationException("Apply asteroid pool changes at a deferred idle boundary.");
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _hovered = null;
        _active.Clear();
        _free.Clear();
        ShapeNodeCount = 0;
        foreach (var canvas in _fieldCanvases.Values) RenderingServer.FreeRid(canvas);
        _fieldCanvases.Clear();
        if (!GodotObject.IsInstanceValid(_root)) return;
        _root.Visible = false;
        if (Engine.IsInPhysicsFrame()) _root.QueueFree();
        else _root.Free();
    }
}
