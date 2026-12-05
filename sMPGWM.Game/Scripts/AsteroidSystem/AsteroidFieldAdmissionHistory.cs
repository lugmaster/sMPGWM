using System;
using System.Collections.Generic;

namespace sMPGWM.Scripts.AsteroidSystem;

internal sealed class AsteroidFieldAdmissionHistory
{
    private readonly Dictionary<int, (long Generation, long Epoch)> _fields = new();

    internal bool TryBegin(int field, long generation, long epoch, long interestEpoch, bool expected)
    {
        if (field <= 0 || generation <= 0 || epoch <= 0 || epoch <= interestEpoch && !expected) return false;
        if (_fields.TryGetValue(field, out var previous) &&
            (generation < previous.Generation || epoch <= previous.Epoch)) return false;
        _fields[field] = (generation, epoch);
        return true;
    }

    internal void Leave(int field, long epoch)
    {
        _fields.TryGetValue(field, out var previous);
        _fields[field] = (previous.Generation, Math.Max(previous.Epoch, epoch));
    }

    internal void Clear() => _fields.Clear();
}
