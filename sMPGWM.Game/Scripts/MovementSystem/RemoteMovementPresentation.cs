using System;
using System.Collections.Generic;
using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Scripts.MovementSystem;

public sealed class RemoteMovementPresentation
{
    private readonly Dictionary<int, List<(long Tick, MovementSample State)>> _buffers = new();
    private double _cursor;
    private readonly List<int> _removed = new();
    public void Reset(long tick) { _buffers.Clear(); _cursor = tick; }
    public void Apply(int peer, ShipController ship, long tick, MovementSample sample, bool baseline)
    {
        if (!ship.ShipRuntime.IsAlive || ship.Docking.IsDocked)
        {
            MovementStateAdapter.Restore(ship, sample, baseline);
            _buffers.Remove(peer);
            ship.ShipPresentation.Snap();
            return;
        }
        var oldPosition = ship.ShipPresentation.Position;
        var oldAngle = ship.ShipPresentation.Rotation;
        if (!_buffers.TryGetValue(peer, out var buffer)) _buffers[peer] = buffer = new(65);
        var reset = baseline || buffer.Count == 0 || buffer[^1].State.Revision != sample.Revision ||
            buffer[^1].State.Generation != sample.Generation || buffer[^1].State.Entity != sample.Entity;
        MovementStateAdapter.Restore(ship, sample, reset);
        ship.UpdateCloakPing(tick);
        if (reset) buffer.Clear();
        buffer.Add((tick, sample));
        if (buffer.Count > 64) buffer.RemoveAt(0);
        if (reset) ship.ShipPresentation.Snap();
        else ship.ShipPresentation.Present(oldPosition, oldAngle);
    }
    public void RenderEntities(double delta, double target, IReadOnlyDictionary<string, ShipController> entities)
    {
        _removed.Clear();
        _cursor += Math.Clamp(target - _cursor, 0, delta * 66);
        foreach (var (key, buffer) in _buffers)
        {
            if (buffer.Count == 0 || !entities.TryGetValue(buffer[^1].State.Entity, out var ship))
            {
                _removed.Add(key);
                continue;
            }
            if (!ship.ShipRuntime.IsAlive || ship.Docking.IsDocked)
            {
                _removed.Add(key);
                ship.ShipPresentation.Snap();
                continue;
            }
            while (buffer.Count > 2 && buffer[1].Tick <= _cursor) buffer.RemoveAt(0);
            var lower = buffer[0]; var upper = buffer.Count > 1 ? buffer[1] : lower;
            var presented = MovementPresentation.Sample(lower.Tick, lower.State, upper.Tick, upper.State, _cursor);
            ship.ShipPresentation.PresentRemote(presented);
        }
        foreach (var key in _removed) _buffers.Remove(key);
    }
}
