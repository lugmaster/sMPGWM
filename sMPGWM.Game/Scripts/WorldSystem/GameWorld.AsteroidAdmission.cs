using System;
using System.Collections.Generic;
using Godot;
using sMPGWM.Scripts.AsteroidSystem;
using sMPGWM.Scripts.GameConfigSystem;
using sMPGWM.Scripts.UniverseSystem;

namespace sMPGWM.Scripts.WorldSystem;

public partial class GameWorld
{
    private long _asteroidAdmissionSequence;
    private float _asteroidMaximumHullRadius = -1;
    private readonly Dictionary<long, int> _asteroidSlots = new();
    private readonly HashSet<int> _asteroidQueryFields = new();
    private ulong _asteroidReadinessFrame = ulong.MaxValue;
    private long _asteroidReadinessTick = long.MinValue;
    private int _asteroidReadinessEntityCount = -1;
    private double _asteroidReadinessMargin;
    public long AsteroidFieldIndexRevision { get; private set; }

    public double AsteroidReadinessMargin
    {
        get
        {
            var frame = Engine.GetPhysicsFrames();
            if (_asteroidReadinessFrame == frame && _asteroidReadinessTick == _asteroidTick &&
                _asteroidReadinessEntityCount == _entities.Count) return _asteroidReadinessMargin;
            if (_asteroidMaximumHullRadius < 0)
            {
                _asteroidMaximumHullRadius = 0;
                foreach (var ship in sMPGWM.Scripts.GameplayDataSystem.GameplayDefinitions.Current.Ships.All)
                    foreach (var point in ship.ColliderPoints) _asteroidMaximumHullRadius = Math.Max(_asteroidMaximumHullRadius, point.Length());
            }
            var speed = 0f;
            foreach (var ship in _entities.Values)
                speed = Math.Max(speed, Math.Max(ship.Velocity.Length(), ship.MovementConfiguration.AfterBurnerSpeed));
            _asteroidReadinessFrame = frame;
            _asteroidReadinessTick = _asteroidTick;
            _asteroidReadinessEntityCount = _entities.Count;
            _asteroidReadinessMargin = ((_asteroidAssets ?? AsteroidPreparation.Current)?.Definitions.Generation.RegenerationSafetyMargin ?? 0) +
                _asteroidMaximumHullRadius + speed * sMPGWM.Scripts.GamePlaySystem.SimulationTiming.DeltaSeconds;
            return _asteroidReadinessMargin;
        }
    }

    public bool IsAsteroidFieldNear(AsteroidFieldRecord field, Vector2 position)
    {
        var radius = field.Radius + AsteroidReadinessMargin;
        return position.DistanceSquaredTo(field.Center) <= radius * radius;
    }

    public bool AreAsteroidsReadyAt(Vector2 position)
    {
        var center = UniverseChunkCoordinator.ChunkAt(position);
        var margin = AsteroidReadinessMargin;
        var ring = 1 + (int)(margin / UniverseStreamingConfig.ChunkSize);
        _asteroidQueryFields.Clear();
        for (var y = -ring; y <= ring; y++)
        for (var x = -ring; x <= ring; x++)
            if (_fieldDiscoveryChunks.TryGetValue(center + new Vector2I(x, y), out var fields))
                foreach (var field in fields)
                {
                    if (!_asteroidQueryFields.Add(field.FieldId)) continue;
                    var radius = field.Radius + margin;
                    if (position.DistanceSquaredTo(field.Center) <= radius * radius && !IsAsteroidFieldReady(field.FieldId)) return false;
                }
        return true;
    }

    public bool TryGetAsteroidIdentity(long instanceId, out int fieldId, out long generation, out int slot)
    {
        fieldId = 0; generation = 0; slot = -1;
        if (!_asteroidRecords.TryGetValue(instanceId, out var record) || !_asteroidSlots.TryGetValue(instanceId, out var index)) return false;
        fieldId = record.FieldId;
        var field = _asteroidFields[fieldId];
        if (!field.Resident) return false;
        generation = field.Generation;
        slot = index;
        return true;
    }

    public bool TryResolveAsteroidIdentity(int fieldId, long generation, int slot, out long instanceId)
    {
        instanceId = 0;
        if (!_asteroidFields.TryGetValue(fieldId, out var field) || field.RegenerationSlot >= 0 || field.Generation != generation || slot < 0 || slot >= field.Records.Length) return false;
        instanceId = field.Records[slot].InstanceId;
        return true;
    }

    public bool IsAsteroidFieldReady(int fieldId) => _asteroidFields.TryGetValue(fieldId, out var field) && field.Resident && field.Synchronized;
    public bool MarkAsteroidFieldSynchronized(int fieldId, long generation)
    {
        if (AuthoritativeItems || Engine.IsInPhysicsFrame() || !_asteroidFields.TryGetValue(fieldId, out var field) ||
            !field.Resident || field.Generation != generation) return false;
        ReconcileAsteroids();
        field.Synchronized = true;
        return true;
    }

    public long GetAsteroidFieldGeneration(int fieldId) => _asteroidFields[fieldId].Generation;
    public long GetAsteroidFieldRevision(int fieldId) => _asteroidFields[fieldId].Revision;
    public long GetAsteroidFieldDeadline(int fieldId) => _asteroidFields[fieldId].Deadline;
    public void SetAsteroidFieldDeadline(int fieldId, long deadline)
    {
        if (deadline < -1 || AuthoritativeItems) throw new ArgumentOutOfRangeException(nameof(deadline));
        _asteroidFields[fieldId].Deadline = deadline;
    }

    public void GetRelevantAsteroidFields(Vector2 position, List<int> destination)
    {
        destination.Clear();
        _asteroidQueryFields.Clear();
        var center = UniverseChunkCoordinator.ChunkAt(position);
        for (var y = -UniverseStreamingConfig.ResidentRadius; y <= UniverseStreamingConfig.ResidentRadius; y++)
        for (var x = -UniverseStreamingConfig.ResidentRadius; x <= UniverseStreamingConfig.ResidentRadius; x++)
            if (_asteroidChunks.TryGetValue(center + new Vector2I(x, y), out var ids))
                foreach (var id in ids)
                    if (_asteroidQueryFields.Add(id)) destination.Add(id);
    }

    private AsteroidFieldLayout CaptureAsteroidPopulation()
    {
        var fields = new AsteroidFieldRecord[_asteroidFields.Count];
        var records = new AsteroidInstanceRecord[_asteroidRecords.Count];
        var banks = new List<AsteroidFieldArrangementBank>(_asteroidFields.Count);
        var fieldSlot = 0;
        var recordSlot = 0;
        var next = 1L;
        foreach (var field in _asteroidFields.Values)
        {
            fields[fieldSlot++] = field.Descriptor;
            if (field.Bank != null) banks.Add(field.Bank);
            foreach (var record in field.Records)
            {
                records[recordSlot++] = record;
                next = Math.Max(next, checked(record.InstanceId + 1));
            }
        }
        return new AsteroidFieldLayout(_asteroidSeed, next, fields, records, banks.ToArray());
    }

    public AsteroidBaseline CaptureAsteroidBaseline(int fieldId, Guid session, long baselineId)
    {
        var field = _asteroidFields[fieldId];
        if (field.RegenerationSlot >= 0) throw new InvalidOperationException("Asteroid generation is still being prepared.");
        return AsteroidBaseline.FromValidatedCollection(session, baselineId, new[] { field.Descriptor }, field.Records);
    }

    public AsteroidFieldLayout CaptureAsteroidField(int fieldId)
    {
        var field = _asteroidFields[fieldId];
        var next = 1L;
        foreach (var record in field.Records) next = Math.Max(next, checked(record.InstanceId + 1));
        return new AsteroidFieldLayout(_asteroidSeed, next, new[] { field.Descriptor }, field.Records);
    }

    public AsteroidMiningSnapshot[] CaptureAsteroidMining(int fieldId)
    {
        var states = _asteroidFields[fieldId].Mining;
        var result = new AsteroidMiningSnapshot[states.Length];
        for (var i = 0; i < result.Length; i++) result[i] = states[i].Snapshot;
        return result;
    }

    public async System.Threading.Tasks.Task PrepareAsteroidCapacityAsync(PreparedAsteroidCatalogue assets, int count,
        Func<System.Threading.Tasks.Task> yield, System.Threading.CancellationToken cancellation)
    {
        if (_asteroidAssets != null && _asteroidAssets.Checksum != assets.Checksum) throw new ArgumentException("Asteroid content mismatch.");
        _asteroidPool ??= new AsteroidPool(this, assets, 0,
            Math.Min(GameConfig.AsteroidMaxBodies, GameConfig.AsteroidMaxShapes / MaximumAsteroidShapes(assets)));
        var pool = _asteroidPool;
        while (_retiringAsteroidFields.Count > 0)
        {
            cancellation.ThrowIfCancellationRequested();
            if (!ReferenceEquals(_asteroidPool, pool)) throw new OperationCanceledException("Asteroid world was cleared.");
            ContinueAsteroidPreparation();
            if (_retiringAsteroidFields.Count > 0) await yield();
        }
        BeginAsteroidWork();
        while (pool.Capacity < pool.ActiveCount + count)
        {
            cancellation.ThrowIfCancellationRequested();
            if (!ReferenceEquals(_asteroidPool, pool)) throw new OperationCanceledException("Asteroid world was cleared.");
            if (AsteroidWorkAvailable)
            {
                pool.EnsureCapacity(pool.Capacity + 1);
                CountAsteroidWork();
            }
            if (AsteroidWorkAvailable) continue;
            await yield();
            cancellation.ThrowIfCancellationRequested();
            BeginAsteroidWork();
        }
    }

    public async System.Threading.Tasks.Task InstallAsteroidFieldAsync(PreparedAsteroidCatalogue assets,
        AsteroidFieldLayout layout, AsteroidMiningSnapshot[] snapshots, Func<System.Threading.Tasks.Task> yield,
        System.Threading.CancellationToken cancellation)
    {
        if (AuthoritativeItems || layout.Fields.Count != 1) throw new ArgumentException("Expected one client field admission.");
        AsteroidPopulationValidator.ValidateFields(assets.Definitions, layout.Fields, layout.Instances.Count);
        ValidateAsteroidIndexBudget(layout.Fields);
        if (snapshots.Length != layout.Instances.Count) throw new ArgumentException("Incomplete asteroid mining baseline.");
        var descriptor = layout.Fields[0];
        if (_asteroidFields.ContainsKey(descriptor.FieldId)) throw new ArgumentException("Release obsolete field before admitting a generation.");
        var supplied = new Dictionary<long, AsteroidMiningSnapshot>(snapshots.Length);
        BeginAsteroidWork();
        foreach (var snapshot in snapshots)
        {
            cancellation.ThrowIfCancellationRequested();
            supplied.Add(snapshot.Id, snapshot);
            await NextRow();
        }
        var records = new AsteroidInstanceRecord[snapshots.Length];
        var mining = new AsteroidMiningState[snapshots.Length];
        var ids = new HashSet<long>(snapshots.Length);
        var generation = snapshots.Length == 0 ? 1 : snapshots[0].Generation;
        var revision = 1L;
        for (var slot = 0; slot < records.Length; slot++)
        {
            cancellation.ThrowIfCancellationRequested();
            var record = layout.Instances[slot];
            AsteroidPopulationValidator.ValidateInstance(assets.Definitions, layout.Fields, record);
            if (!ids.Add(record.InstanceId) || _asteroidRecords.ContainsKey(record.InstanceId) ||
                !supplied.TryGetValue(record.InstanceId, out var snapshot) || snapshot.Generation != generation)
                throw new ArgumentException("Invalid or already installed asteroid mining identity.");
            var type = assets.Definitions.Types.GetById(assets.Definitions.Appearances[record.AppearanceIndex].TypeId);
            if (type.ResourceItemId != null && (!sMPGWM.Scripts.GameplayDataSystem.GameplayDefinitions.Current.Items.TryGetById(type.ResourceItemId, out var item) ||
                item is not sMPGWM.Scripts.ItemSystem.ResourceItemDefinition)) throw new ArgumentException("Invalid asteroid resource item.");
            records[slot] = record;
            mining[slot] = new AsteroidMiningState(snapshot);
            revision = Math.Max(revision, snapshot.Revision);
            await NextRow();
        }
        var field = new AsteroidFieldRuntime(descriptor, records, mining, null)
            { Generation = generation, Revision = revision, Synchronized = false };
        await PrepareAsteroidCapacityAsync(assets, records.Length, yield, cancellation);
        cancellation.ThrowIfCancellationRequested();
        var pool = _asteroidPool!;
        _asteroidAssets = assets;
        var lease = checked(++_asteroidAdmissionSequence);
        var published = false;
        try
        {
            _asteroidFields.Add(descriptor.FieldId, field);
            published = true;
            for (var slot = 0; slot < records.Length; slot++)
            {
                CheckWorld();
                var record = records[slot];
                _asteroidRecords.Add(record.InstanceId, record);
                _asteroidSlots.Add(record.InstanceId, slot);
                _asteroidMining.Add(record.InstanceId, mining[slot]);
                await NextRow();
            }
            IndexAsteroidField(descriptor);
            for (var slot = 0; slot < records.Length; slot++)
            {
                CheckWorld();
                if (mining[slot].Snapshot.Active)
                {
                    pool.Prepare(records[slot], generation, slot, lease);
                    pool.Commit(records[slot].InstanceId);
                    _physicalAsteroids.Add(records[slot].InstanceId);
                }
                field.PreparedSlots++;
                await NextRow();
            }
            CheckWorld();
            pool.PublishField(descriptor.FieldId);
            field.PreparedSlots = 0;
            field.Resident = true;
            _residentAsteroidFields.Add(descriptor.FieldId);
        }
        catch
        {
            if (published && ReferenceEquals(_asteroidPool, pool))
            {
                pool.HideField(descriptor.FieldId);
                for (var slot = 0; slot < records.Length; slot++)
                {
                    if (!ReferenceEquals(_asteroidPool, pool)) break;
                    var record = records[slot];
                    if (pool.Contains(record.InstanceId)) pool.Release(record.InstanceId);
                    _physicalAsteroids.Remove(record.InstanceId);
                    _asteroidRecords.Remove(record.InstanceId);
                    _asteroidSlots.Remove(record.InstanceId);
                    _asteroidMining.Remove(record.InstanceId);
                    CountAsteroidWork();
                    if (!AsteroidWorkAvailable) { await yield(); BeginAsteroidWork(); }
                }
                if (ReferenceEquals(_asteroidPool, pool))
                {
                    _asteroidFields.Remove(descriptor.FieldId);
                    UnindexAsteroidField(descriptor);
                }
            }
            throw;
        }

        void CheckWorld()
        {
            cancellation.ThrowIfCancellationRequested();
            if (!ReferenceEquals(_asteroidPool, pool)) throw new OperationCanceledException("Asteroid world was cleared.");
        }

        async System.Threading.Tasks.Task NextRow()
        {
            CountAsteroidWork();
            while (!AsteroidWorkAvailable)
            {
                await yield();
                cancellation.ThrowIfCancellationRequested();
                BeginAsteroidWork();
            }
        }
    }

    public void RemoveAsteroidField(int fieldId)
    {
        if (!_asteroidFields.TryGetValue(fieldId, out var field)) return;
        ReleaseAsteroidField(field);
        foreach (var record in field.Records)
        {
            _asteroidMining.Remove(record.InstanceId);
            _asteroidRecords.Remove(record.InstanceId);
            _asteroidSlots.Remove(record.InstanceId);
            _dirtyAsteroids.Remove(record.InstanceId);
        }
        _asteroidFields.Remove(fieldId);
        _preparingAsteroidFields.Remove(fieldId);
        UnindexAsteroidField(field.Descriptor);
    }

    private void UnindexAsteroidField(AsteroidFieldRecord field)
    {
        var reach = Vector2.One * field.Radius;
        var first = UniverseChunkCoordinator.ChunkAt(field.Center - reach);
        var last = UniverseChunkCoordinator.ChunkAt(field.Center + reach);
        for (var y = first.Y; y <= last.Y; y++)
        for (var x = first.X; x <= last.X; x++)
        {
            var chunk = new Vector2I(x, y);
            if (!_asteroidChunks.TryGetValue(chunk, out var fields)) continue;
            fields.Remove(field.FieldId);
            if (fields.Count == 0) _asteroidChunks.Remove(chunk);
        }
        AsteroidFieldIndexRevision++;
    }

    private void ResetAsteroidQueries()
    {
        _asteroidSlots.Clear();
        _asteroidQueryFields.Clear();
        _asteroidMaximumHullRadius = -1;
        _asteroidReadinessFrame = ulong.MaxValue;
        _asteroidReadinessTick = long.MinValue;
        _asteroidReadinessEntityCount = -1;
        AsteroidFieldIndexRevision++;
    }
}
