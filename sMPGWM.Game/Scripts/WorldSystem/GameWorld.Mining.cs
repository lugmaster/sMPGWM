using System;
using System.Collections.Generic;
using Godot;
using sMPGWM.Scripts.AsteroidSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;

namespace sMPGWM.Scripts.WorldSystem;

public partial class GameWorld
{
    private readonly Dictionary<long, AsteroidInstanceOwner> _asteroidInstances = new();
    private readonly HashSet<long> _physicalAsteroids = new();
    private readonly HashSet<long> _incomingAsteroidIds = new();
    private Dictionary<long, AsteroidMiningState>? _pendingAsteroidMining;
    private bool _asteroidReconcileQueued;
    private long _asteroidTick = -1;
    private Func<int, bool>? _storeMinedOre;
    private string _minedResource = "";
    private Vector2 _minedPosition, _minedOutward;
    public int AsteroidInstanceCount
    {
        get
        {
            var count = 0;
            foreach (var field in _asteroidFields.Values)
                if (field.LogicalInstalled) count += field.Records.Length;
            return count;
        }
    }

    public AsteroidMiningState GetAsteroidMiningState(long id) =>
        TryGetAsteroidMiningState(id, out var state) ? state : throw new KeyNotFoundException("Unknown asteroid instance.");

    public bool TryGetAsteroidMiningState(long id, out AsteroidMiningState state)
    {
        if (_asteroidInstances.TryGetValue(id, out var owner) && owner.Field.LogicalInstalled)
        {
            state = owner.Mining;
            return true;
        }
        state = null!;
        return false;
    }

    private AsteroidFieldRuntime[] StageFields(PreparedAsteroidCatalogue assets, AsteroidFieldLayout layout,
        IReadOnlyDictionary<long, AsteroidMiningState>? supplied)
    {
        if (supplied != null && supplied.Count != layout.Instances.Count) throw new ArgumentException("Incomplete asteroid mining baseline.");
        var result = new AsteroidFieldRuntime[layout.Fields.Count];
        for (var f = 0; f < result.Length; f++)
        {
            var descriptor = layout.Fields[f];
            var records = new AsteroidInstanceRecord[descriptor.InstanceCount];
            var mining = new AsteroidMiningState[records.Length];
            var slot = 0;
            var generation = 1L;
            var revision = 1L;
            var deadline = -1L;
            foreach (var record in layout.Instances)
            {
                if (record.FieldId != descriptor.FieldId) continue;
                records[slot] = record;
                var appearance = assets.Definitions.Appearances[record.AppearanceIndex];
                var type = assets.Definitions.Types.GetById(appearance.TypeId);
                if (type.ResourceItemId != null && (!GameplayDefinitions.Current.Items.TryGetById(type.ResourceItemId, out var item) ||
                    item is not ResourceItemDefinition)) throw new ArgumentException($"Asteroid type '{type.Id}' references invalid resource_item_id '{type.ResourceItemId}'.");
                if (supplied != null)
                {
                    if (!supplied.TryGetValue(record.InstanceId, out var state)) throw new ArgumentException("Unknown asteroid mining identity.");
                    mining[slot] = new AsteroidMiningState(state.Snapshot);
                    if (slot != 0 && generation != state.Snapshot.Generation) throw new ArgumentException("Mixed field generations.");
                    generation = state.Snapshot.Generation;
                    revision = Math.Max(revision, state.Snapshot.Revision);
                    if (!state.Snapshot.Active)
                    {
                        var candidate = checked(state.Snapshot.DepletionTick + sMPGWM.Scripts.GamePlaySystem.SimulationTiming.MillisecondsToTicks(
                            sMPGWM.Scripts.GameConfigSystem.GameConfig.AsteroidRegenerationDelaySeconds * 1000));
                        deadline = deadline < 0 ? candidate : Math.Min(deadline, candidate);
                    }
                }
                else mining[slot] = new AsteroidMiningState(CreateMiningSnapshot(layout.Seed, descriptor.FieldId, 1, slot, record, assets, 1));
                slot++;
            }
            AsteroidFieldArrangement? arrangement = null;
            foreach (var candidate in layout.Arrangements)
                if (candidate.FieldId == descriptor.FieldId) { arrangement = candidate; break; }
            if (arrangement != null)
            {
                var match = arrangement.Records.Count == records.Length;
                for (var i = 0; match && i < records.Length; i++) match = arrangement.Records[i] == records[i];
                if (!match) throw new ArgumentException("Active asteroid records differ from the original arrangement.");
            }
            result[f] = new AsteroidFieldRuntime(descriptor, records, mining, arrangement)
                { Generation = generation, Revision = revision, Deadline = deadline };
        }
        return result;
    }

    private static AsteroidMiningSnapshot CreateMiningSnapshot(ulong seed, int field, long generation, int slot,
        AsteroidInstanceRecord record, PreparedAsteroidCatalogue assets, long revision)
    {
        var appearance = assets.Definitions.Appearances[record.AppearanceIndex];
        var type = assets.Definitions.Types.GetById(appearance.TypeId);
        var fieldSeed = AsteroidSeed.Derive(seed, field, 1, 0x4D494E494E47UL);
        var hardnessSeed = AsteroidSeed.Derive(fieldSeed, slot, 1, 1);
        var resourceSeed = AsteroidSeed.Derive(fieldSeed, slot, 1, 2);
        var hardness = (double)type.Hardness.Min + hardnessSeed % ((ulong)type.Hardness.Max - (ulong)type.Hardness.Min + 1);
        var resources = type.ResourceAmount.Min + (int)(resourceSeed % ((ulong)type.ResourceAmount.Max - (ulong)type.ResourceAmount.Min + 1));
        return new AsteroidMiningSnapshot(record.InstanceId, hardness, hardness, resources, 0, 0,
            true, generation, revision, -1);
    }

    public bool MineAsteroid(long id, MiningLaserItemDefinition tool, double durationSeconds, Vector2 contact, long tick, ShipSystem.ShipRuntime? miner = null)
    {
        if (!AuthoritativeItems || !contact.IsFinite() || !TryGetAsteroidMiningState(id, out var state)) return false;
        var record = _asteroidInstances[id].Record;
        if (!_asteroidFields[record.FieldId].Resident) return false;
        var appearance = _asteroidAssets!.Definitions.Appearances[record.AppearanceIndex];
        _minedResource = _asteroidAssets.Definitions.Types.GetById(appearance.TypeId).ResourceItemId ?? "";
        _minedOutward = (contact - record.Position).Normalized();
        if (_minedOutward.IsZeroApprox()) _minedOutward = Vector2.Right;
        // Use the supporting plane of every convex piece so even concave contacts spawn outside the body.
        var support = float.MinValue;
        var localContact = contact - record.Position;
        var localOutward = new Transform2D(record.Rotation, Vector2.Zero).BasisXformInv(_minedOutward);
        foreach (var polygon in _asteroidAssets.Appearances[record.AppearanceIndex].Polygons)
            foreach (var point in polygon) support = Math.Max(support, point.Dot(localOutward));
        _minedPosition = contact + _minedOutward * Math.Max(5, support - localContact.Dot(_minedOutward) + 5);
        _storeMinedOre ??= StoreMinedOre;
        var drops = Loot.Drops;
        var firstDrop = drops.Count;
        if (!state.Mine(tool.Impact, durationSeconds, miner?.MiningEfficiency(tool.EfficiencyPercent) ?? tool.EfficiencyPercent, tick, _storeMinedOre)) return false;
        if (!state.Snapshot.Active)
        {
            _asteroidPool!.Suppress(id);
            var field = _asteroidFields[record.FieldId];
            if (field.Deadline < 0)
            {
                field.Deadline = checked(tick + _asteroidRegenerationTicks);
                _asteroidDeadlines.Enqueue(field, field.Deadline);
            }
            _dirtyAsteroids.Add(id);
            QueueAsteroidReconcile();
        }
        _asteroidFields[record.FieldId].Revision++;
        if (drops.Count > firstDrop) AsteroidDroppedLoot?.Invoke(drops[firstDrop].Position);
        AsteroidMiningChanged?.Invoke(record.FieldId, id);
        return true;
    }

    private bool StoreMinedOre(int quantity) => _minedResource == "" || SpawnResourceLoot(_minedResource, quantity, _minedPosition, _minedOutward);

    public void StepAsteroids(long tick)
    {
        if (_asteroidPool == null) return;
        _asteroidTick = tick;
        QueueAsteroidReconcile();
    }

    private void QueueAsteroidReconcile()
    {
        if (_asteroidReconcileQueued) return;
        if (!Engine.IsInPhysicsFrame()) { ReconcileAsteroids(); return; }
        _asteroidReconcileQueued = true;

    }

    private void ReconcileAsteroids()
    {
        _asteroidReconcileQueued = false;
        if (_asteroidPool == null) return;
        BeginAsteroidWork();
        if (AuthoritativeItems)
        {
            UpdateAsteroidResidency();
            _asteroidRelease.Clear();
            foreach (var id in _residentAsteroidFields)
            {
                var field = _asteroidFields[id];
                if (field.ReleaseTick >= 0 && _asteroidTick >= field.ReleaseTick) _asteroidRelease.Add(id);
            }
            foreach (var id in _asteroidRelease) ReleaseAsteroidField(_asteroidFields[id]);
            while (AsteroidWorkAvailable && _asteroidDeadlines.TryPeek(out var field, out var deadline) && deadline <= _asteroidTick)
            {
                CountAsteroidWork();
                _asteroidDeadlines.Dequeue();
                if (!_asteroidFields.TryGetValue(field.Descriptor.FieldId, out var current) || !ReferenceEquals(current, field) ||
                    field.Deadline < 0 || field.RegenerationSlot >= 0) continue;
                var clear = true;
                foreach (var ship in _entities.Values)
                    if (!_asteroidClearance.IsEnvelopeClear(ship, field.Descriptor.Center,
                        field.Descriptor.Radius + (float)_asteroidAssets!.Definitions.Generation.RegenerationSafetyMargin)) { clear = false; break; }
                if (clear) RegenerateAsteroidField(field);
                else _asteroidDeadlines.Enqueue(field, checked(_asteroidTick + 30));
            }
        }
        foreach (var id in _dirtyAsteroids)
        {
            if (!TryGetAsteroidMiningState(id, out var state)) continue;
            if (!state.Snapshot.Active && (_physicalAsteroids.Remove(id) || _asteroidPool.Contains(id)))
            {
                _asteroidPool.Release(id);
            }
        }
        _dirtyAsteroids.Clear();
        if (!IsInsideTree()) ContinueAsteroidPreparation();
    }

    public bool IsAsteroidFieldRegenerating(int fieldId) =>
        _asteroidFields.TryGetValue(fieldId, out var field) && field.RegenerationSlot >= 0;

    private void RegenerateAsteroidField(AsteroidFieldRuntime field)
    {
        if (field.Arrangement == null) throw new InvalidOperationException("Authoritative field has no original arrangement.");
        var resident = field.Resident || _preparingAsteroidFields.ContainsKey(field.Descriptor.FieldId);
        if (resident) ReleaseAsteroidField(field);
        field.BeginReplacement();
        _asteroidRegenerationQueue.Enqueue(field);
        if (resident) RequestAsteroidPreparation(field);
    }

    private bool TryContinueAsteroidRegeneration()
    {
        if (!_asteroidRegenerationQueue.TryDequeue(out var field)) return false;
        CountAsteroidWork();
        if (!_asteroidFields.TryGetValue(field.Descriptor.FieldId, out var current) || !ReferenceEquals(current, field))
            return true;
        if (field.Retiring)
        {
            _asteroidRegenerationQueue.Enqueue(field);
            return true;
        }
        var pending = field.PendingGeneration;
        if (field.RegenerationSlot < pending.Records.Length)
        {
            var slot = field.RegenerationSlot;
            pending.Mining[slot].Apply(CreateMiningSnapshot(_asteroidSeed, field.Descriptor.FieldId, pending.Generation,
                slot, pending.Records[slot], _asteroidAssets!, 1));
            _dirtyAsteroids.Remove(pending.Records[slot].InstanceId);
            field.AdvanceReplacement();
            _asteroidRegenerationQueue.Enqueue(field);
        }
        else
        {
            field.CommitReplacement();
            AsteroidFieldRegenerated?.Invoke(field.Descriptor.FieldId);
        }
        return true;
    }

    public AsteroidMiningSnapshot[] CaptureAsteroidMining()
    {
        var result = new AsteroidMiningSnapshot[AsteroidInstanceCount];
        var index = 0;
        foreach (var field in _asteroidFields.Values)
            if (field.LogicalInstalled)
            foreach (var state in field.Mining) result[index++] = state.Snapshot;
        return result;
    }

    public bool ApplyAsteroidMining(AsteroidMiningSnapshot snapshot)
    {
        if (!AsteroidMiningState.IsValid(snapshot) || !_asteroidInstances.TryGetValue(snapshot.Id, out var owner) ||
            !owner.Field.LogicalInstalled || owner.Field.Generation != snapshot.Generation) return false;
        if (TryGetAsteroidMiningState(snapshot.Id, out var current))
        {
            if (!current.Apply(snapshot)) return false;
        }
        else return false;
        if (!snapshot.Active) { _asteroidPool!.Suppress(snapshot.Id); _dirtyAsteroids.Add(snapshot.Id); }
        QueueAsteroidReconcile();
        return true;
    }

    public bool ValidateAsteroidMiningStates(ReadOnlySpan<AsteroidMiningSnapshot> snapshots, bool baseline)
    {
        _incomingAsteroidIds.Clear();
        foreach (var snapshot in snapshots)
            if (!AsteroidMiningState.IsValid(snapshot) || !_incomingAsteroidIds.Add(snapshot.Id)) return false;
        if (_asteroidFields.Count == 0)
        {
            if (baseline) return true;
            if (_pendingAsteroidMining == null) return false;
            foreach (var snapshot in snapshots)
                if (!_pendingAsteroidMining.ContainsKey(snapshot.Id)) return false;
            return true;
        }
        if (baseline && snapshots.Length != AsteroidInstanceCount) return false;
        foreach (var snapshot in snapshots)
            if (!_asteroidInstances.TryGetValue(snapshot.Id, out var owner) ||
                !owner.Field.LogicalInstalled || owner.Field.Generation != snapshot.Generation) return false;
        return true;
    }

    public bool ApplyAsteroidMiningStates(ReadOnlySpan<AsteroidMiningSnapshot> snapshots, bool baseline)
    {
        if (!ValidateAsteroidMiningStates(snapshots, baseline)) return false;
        if (_asteroidFields.Count == 0)
        {
            if (baseline)
            {
                var pending = new Dictionary<long, AsteroidMiningState>(snapshots.Length);
                foreach (var snapshot in snapshots) pending.Add(snapshot.Id, new(snapshot));
                _pendingAsteroidMining = pending;
                return true;
            }
            foreach (var snapshot in snapshots) _pendingAsteroidMining![snapshot.Id].Apply(snapshot);
            return true;
        }
        var changed = false;
        foreach (var snapshot in snapshots)
        {
            if (TryGetAsteroidMiningState(snapshot.Id, out var current))
            {
                if (!current.Apply(snapshot)) continue;
            }
            else return false;
            if (!snapshot.Active) { _asteroidPool!.Suppress(snapshot.Id); _dirtyAsteroids.Add(snapshot.Id); }
            changed = true;
        }
        if (changed) QueueAsteroidReconcile();
        return true;
    }

}
