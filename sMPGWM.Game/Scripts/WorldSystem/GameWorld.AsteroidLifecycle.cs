using GodotAdvancedLogger.addons.godot_advanced_logger.core;
using System;
using System.Collections.Generic;
using sMPGWM.Scripts.AsteroidSystem;
using sMPGWM.Scripts.GameConfigSystem;

namespace sMPGWM.Scripts.WorldSystem;

public partial class GameWorld
{
    private readonly Queue<AsteroidFieldRuntime> _asteroidPreparationQueue = new();
    private readonly HashSet<AsteroidFieldRuntime> _queuedAsteroidPreparations = new();
    private int _asteroidWorkKind;

    private void RequestAsteroidPreparation(AsteroidFieldRuntime field)
    {
        if (field.Resident || !_preparingAsteroidFields.TryAdd(field.Descriptor.FieldId, field)) return;
        EnqueueAsteroidPreparation(field);
    }

    private void EnqueueAsteroidPreparation(AsteroidFieldRuntime field)
    {
        if (_queuedAsteroidPreparations.Add(field)) _asteroidPreparationQueue.Enqueue(field);
    }

    private long BeginAsteroidPreparation(AsteroidFieldRuntime field)
    {
        var lease = checked(++_asteroidAdmissionSequence);
        field.BeginPreparation(lease);
        return lease;
    }

    private void CompleteAsteroidPreparation(AsteroidFieldRuntime field)
    {
        if (!_asteroidFields.TryGetValue(field.Descriptor.FieldId, out var current) || !ReferenceEquals(current, field))
            throw new InvalidOperationException("Cannot publish an obsolete asteroid field.");
        _asteroidPool!.PublishField(field.Descriptor.FieldId);
        field.CompletePreparation();
        _residentAsteroidFields.Add(field.Descriptor.FieldId);
        ForgetAsteroidPreparation(field);
    }

    private void ForgetAsteroidPreparation(AsteroidFieldRuntime field)
    {
        if (_preparingAsteroidFields.TryGetValue(field.Descriptor.FieldId, out var current) && ReferenceEquals(current, field))
            _preparingAsteroidFields.Remove(field.Descriptor.FieldId);
    }

    private void ReleaseAsteroidField(AsteroidFieldRuntime field)
    {
        ForgetAsteroidPreparation(field);
        if (field.Retiring) return;
        if (!_asteroidFields.TryGetValue(field.Descriptor.FieldId, out var current) || ReferenceEquals(current, field))
        {
            _asteroidPool?.HideField(field.Descriptor.FieldId);
            _residentAsteroidFields.Remove(field.Descriptor.FieldId);
        }
        var hasBindings = field.Resident || field.PreparedSlots > 0 ||
            field.NativeState == AsteroidNativeState.Preparing && field.PreparedSlots < field.Records.Length &&
            _asteroidPool != null && _asteroidPool.Contains(field.Records[field.PreparedSlots].InstanceId, field.NativeLease);
        field.BeginRetirement();
        if (!hasBindings)
        {
            field.CompleteRetirement();
            return;
        }
        _retiringAsteroidFields.Add(field);
        _asteroidRetirementQueue.Enqueue(field);
    }

    private void ContinueAsteroidPreparation()
    {
        if (_asteroidPool == null) return;
        BeginAsteroidWork();
        while (AsteroidWorkAvailable)
        {
            var progressed = false;
            for (var attempt = 0; attempt < 3 && !progressed; attempt++)
            {
                var kind = _asteroidWorkKind;
                _asteroidWorkKind = (_asteroidWorkKind + 1) % 3;
                progressed = kind switch
                {
                    0 => TryContinueAsteroidRetirement(),
                    1 => TryContinueAsteroidRegeneration(),
                    _ => TryContinueAsteroidAdmission()
                };
            }
            if (progressed) continue;
            if (_asteroidPool.Capacity >= _asteroidPrewarmCapacity) break;
            _asteroidPool.EnsureCapacity(_asteroidPool.Capacity + 1);
            CountAsteroidWork();
        }
    }

    private bool TryContinueAsteroidRetirement()
    {
        if (!_asteroidRetirementQueue.TryDequeue(out var field)) return false;
        if (field.RetirementSlot < field.Records.Length)
        {
            var id = field.Records[field.RetirementSlot++].InstanceId;
            if (_asteroidPool!.Contains(id, field.NativeLease))
            {
                _physicalAsteroids.Remove(id);
                _asteroidPool.Release(id);
            }
            _asteroidRetirementQueue.Enqueue(field);
        }
        else
        {
            field.CompleteRetirement();
            _retiringAsteroidFields.Remove(field);
        }
        CountAsteroidWork();
        return true;
    }

    private bool TryContinueAsteroidAdmission()
    {
        var remaining = _asteroidPreparationQueue.Count;
        while (remaining-- > 0 && _asteroidPreparationQueue.TryDequeue(out var field))
        {
            _queuedAsteroidPreparations.Remove(field);
            var fieldId = field.Descriptor.FieldId;
            if (!_asteroidFields.TryGetValue(fieldId, out var current) || !ReferenceEquals(current, field) ||
                !_preparingAsteroidFields.TryGetValue(fieldId, out current) || !ReferenceEquals(current, field))
            {
                CountAsteroidWork();
                return true;
            }
            if (!_asteroidDemand.Contains(fieldId))
            {
                ReleaseAsteroidField(field);
                CountAsteroidWork();
                return true;
            }
            if (field.Retiring || field.RegenerationSlot >= 0)
            {
                EnqueueAsteroidPreparation(field);
                CountAsteroidWork();
                return true;
            }
            try
            {
                if (field.NativeState == AsteroidNativeState.Dormant) BeginAsteroidPreparation(field);
                var required = _asteroidPool!.ActiveCount + field.Records.Length - field.PreparedSlots;
                var limit = Math.Min(GameConfig.AsteroidMaxBodies, GameConfig.AsteroidMaxShapes / _asteroidPool.ShapeCapacity);
                if (required > limit)
                {
                    _asteroidRelease.Clear();
                    foreach (var id in _residentAsteroidFields)
                        if (!_asteroidDemand.Contains(id)) _asteroidRelease.Add(id);
                    foreach (var id in _asteroidRelease) ReleaseAsteroidField(_asteroidFields[id]);
                    EnqueueAsteroidPreparation(field);
                    if (_retiringAsteroidFields.Count == 0 && AsteroidPreparationError == null)
                    {
                        AsteroidPreparationError = $"Asteroid field {fieldId} requires {required} concurrent bodies; configured capacity is {limit}. Entry remains blocked.";
                        Log.Error(AsteroidPreparationError);
                    }
                    CountAsteroidWork();
                    return true;
                }
                AsteroidPreparationError = null;
                if (_asteroidPool.Capacity < required) _asteroidPool.EnsureCapacity(_asteroidPool.Capacity + 1);
                else if (field.PreparedSlots < field.Records.Length)
                {
                    var slot = field.PreparedSlots;
                    if (field.Mining[slot].Snapshot.Active)
                    {
                        foreach (var ship in _entities.Values)
                        {
                            var geometry = _asteroidClearance.Prepare(ship);
                            if (!_asteroidClearance.IsClear(geometry, field.Records[slot], _asteroidAssets!, _asteroidAssets!.AllowedContactPenetration))
                                throw new ArgumentException($"Ship '{ship.EntityId}' overlaps asteroid {field.Records[slot].InstanceId}.");
                        }
                        _asteroidPool.Prepare(field.Records[slot], field.Generation, slot, field.NativeLease);
                        _asteroidPool.Commit(field.Records[slot].InstanceId);
                        _physicalAsteroids.Add(field.Records[slot].InstanceId);
                    }
                    field.PreparedSlots++;
                }
                else
                {
                    CompleteAsteroidPreparation(field);
                    CountAsteroidWork();
                    return true;
                }
                EnqueueAsteroidPreparation(field);
                CountAsteroidWork();
                return true;
            }
            catch
            {
                ReleaseAsteroidField(field);
                CountAsteroidWork();
                throw;
            }
        }
        return false;
    }
}
