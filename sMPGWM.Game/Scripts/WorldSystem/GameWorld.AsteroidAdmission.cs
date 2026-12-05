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

    public double AsteroidReadinessMargin
    {
        get
        {
            if (_asteroidMaximumHullRadius < 0)
            {
                _asteroidMaximumHullRadius = 0;
                foreach (var ship in sMPGWM.Scripts.GameplayDataSystem.GameplayDefinitions.Current.Ships.All)
                    foreach (var point in ship.ColliderPoints) _asteroidMaximumHullRadius = Math.Max(_asteroidMaximumHullRadius, point.Length());
            }
            var speed = 0f;
            foreach (var ship in _entities.Values)
                speed = Math.Max(speed, Math.Max(ship.Velocity.Length(), ship.MovementConfiguration.AfterBurnerSpeed));
            return (_asteroidAssets ?? AsteroidPreparation.Current)?.Definitions.Generation.RegenerationSafetyMargin +
                _asteroidMaximumHullRadius + speed * sMPGWM.Scripts.GamePlaySystem.SimulationTiming.DeltaSeconds ?? _asteroidMaximumHullRadius;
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
        var ring = 1 + (int)(AsteroidReadinessMargin / UniverseStreamingConfig.ChunkSize);
        for (var y = -ring; y <= ring; y++)
        for (var x = -ring; x <= ring; x++)
            if (_fieldDiscoveryChunks.TryGetValue(center + new Vector2I(x, y), out var fields))
                foreach (var field in fields)
                    if (IsAsteroidFieldNear(field, position) && !IsAsteroidFieldReady(field.FieldId)) return false;
        return true;
    }

    public bool TryGetAsteroidIdentity(long instanceId, out int fieldId, out long generation, out int slot)
    {
        fieldId = 0; generation = 0; slot = -1;
        if (!_asteroidRecords.TryGetValue(instanceId, out var record)) return false;
        fieldId = record.FieldId;
        var field = _asteroidFields[fieldId];
        if (!field.Resident) return false;
        generation = field.Generation;
        for (var i = 0; i < field.Records.Length; i++)
            if (field.Records[i].InstanceId == instanceId) { slot = i; return true; }
        return false;
    }

    public bool TryResolveAsteroidIdentity(int fieldId, long generation, int slot, out long instanceId)
    {
        instanceId = 0;
        if (!_asteroidFields.TryGetValue(fieldId, out var field) || field.Generation != generation || slot < 0 || slot >= field.Records.Length) return false;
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
        var center = UniverseChunkCoordinator.ChunkAt(position);
        for (var y = -UniverseStreamingConfig.ResidentRadius; y <= UniverseStreamingConfig.ResidentRadius; y++)
        for (var x = -UniverseStreamingConfig.ResidentRadius; x <= UniverseStreamingConfig.ResidentRadius; x++)
            if (_asteroidChunks.TryGetValue(center + new Vector2I(x, y), out var ids))
                foreach (var id in ids)
                    if (!destination.Contains(id)) destination.Add(id);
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
        var start = System.Diagnostics.Stopwatch.GetTimestamp();
        while (pool.Capacity < pool.ActiveCount + count)
        {
            cancellation.ThrowIfCancellationRequested();
            if (!ReferenceEquals(_asteroidPool, pool)) throw new OperationCanceledException("Asteroid world was cleared.");
            pool.EnsureCapacity(pool.Capacity + 1);
            if (System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds < GameConfig.AsteroidPreparationBudgetMs) continue;
            await yield();
            cancellation.ThrowIfCancellationRequested();
            start = System.Diagnostics.Stopwatch.GetTimestamp();
        }
    }

    public async System.Threading.Tasks.Task InstallAsteroidFieldAsync(PreparedAsteroidCatalogue assets,
        AsteroidFieldLayout layout, AsteroidMiningSnapshot[] snapshots, Func<System.Threading.Tasks.Task> yield,
        System.Threading.CancellationToken cancellation)
    {
        if (AuthoritativeItems || layout.Fields.Count != 1) throw new ArgumentException("Expected one client field admission.");
        AsteroidPopulationValidator.Validate(assets.Definitions, layout.Fields, layout.Instances);
        var supplied = new Dictionary<long, AsteroidMiningState>(snapshots.Length);
        foreach (var snapshot in snapshots) supplied.Add(snapshot.Id, new AsteroidMiningState(snapshot));
        ValidateAsteroidIndexBudget(layout.Fields);
        var field = StageFields(assets, layout, supplied)[0];
        field.Synchronized = false;
        ValidateNewAsteroidIdentities(field);
        if (_asteroidFields.ContainsKey(field.Descriptor.FieldId)) throw new ArgumentException("Release obsolete field before admitting a generation.");
        await PrepareAsteroidCapacityAsync(assets, field.Records.Length, yield, cancellation);
        cancellation.ThrowIfCancellationRequested();
        var pool = _asteroidPool!;
        _asteroidAssets = assets;
        var lease = checked(++_asteroidAdmissionSequence);
        var published = false;
        var start = System.Diagnostics.Stopwatch.GetTimestamp();
        var rows = 0;
        try
        {
            for (var slot = 0; slot < field.Records.Length; slot++)
            {
                cancellation.ThrowIfCancellationRequested();
                if (!ReferenceEquals(_asteroidPool, pool)) throw new OperationCanceledException("Asteroid world was cleared.");
                if (field.Mining[slot].Snapshot.Active) pool.Prepare(field.Records[slot], field.Generation, slot, lease);
                field.PreparedSlots++;
                if (++rows < GameConfig.AsteroidAdmissionRowsPerFrame &&
                    System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds < GameConfig.AsteroidPreparationBudgetMs) continue;
                await yield();
                cancellation.ThrowIfCancellationRequested();
                rows = 0;
                start = System.Diagnostics.Stopwatch.GetTimestamp();
            }
            cancellation.ThrowIfCancellationRequested();
            if (!ReferenceEquals(_asteroidPool, pool)) throw new OperationCanceledException("Asteroid world was cleared.");
            _asteroidAssets = assets;
            PublishAsteroidField(field);
            published = true;
            for (var slot = 0; slot < field.Records.Length; slot++)
                if (field.Mining[slot].Snapshot.Active)
                {
                    pool.Commit(field.Records[slot].InstanceId);
                    _physicalAsteroids.Add(field.Records[slot].InstanceId);
                }
            field.PreparedSlots = 0;
            field.Resident = true;
            _residentAsteroidFields.Add(field.Descriptor.FieldId);
        }
        catch
        {
            if (ReferenceEquals(_asteroidPool, pool))
            {
                if (published) RemoveAsteroidField(field.Descriptor.FieldId);
                else
                {
                    start = System.Diagnostics.Stopwatch.GetTimestamp();
                    rows = 0;
                    for (var slot = 0; slot < field.PreparedSlots; slot++)
                    {
                        if (!ReferenceEquals(_asteroidPool, pool)) break;
                        if (pool.Contains(field.Records[slot].InstanceId, lease)) pool.Release(field.Records[slot].InstanceId);
                        if (++rows < GameConfig.AsteroidAdmissionRowsPerFrame &&
                            System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds < GameConfig.AsteroidPreparationBudgetMs) continue;
                        await yield();
                        rows = 0;
                        start = System.Diagnostics.Stopwatch.GetTimestamp();
                    }
                }
            }
            throw;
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
            _dirtyAsteroids.Remove(record.InstanceId);
        }
        _asteroidFields.Remove(fieldId);
        foreach (var ids in _asteroidChunks.Values) ids.Remove(fieldId);
    }
}
