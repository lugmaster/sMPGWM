using System;
using System.Collections.Generic;
using Godot;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Scripts.MovementSystem;

internal sealed class ShipNeighbourIndex
{
    private Entry[] _horizontal = new Entry[256];
    private Entry[] _vertical = new Entry[256];
    private int _count;
    internal float MaximumSpeed { get; private set; }

    internal void Clear()
    {
        Array.Clear(_horizontal, 0, _count);
        Array.Clear(_vertical, 0, _count);
        _count = 0;
        MaximumSpeed = 0;
    }

    internal void Rebuild(GameWorld world)
    {
        var previous = _count;
        _count = 0;
        MaximumSpeed = 0;
        if (_horizontal.Length < world.Entities.Count)
        {
            var capacity = Math.Max(world.Entities.Count, _horizontal.Length * 2);
            Array.Resize(ref _horizontal, capacity);
            Array.Resize(ref _vertical, capacity);
        }
        foreach (var ship in world.Ships)
        {
            if (!ship.ShipRuntime.IsAlive) continue;
            var entry = new Entry(ship, ship.GlobalPosition, ship.Velocity);
            _horizontal[_count] = _vertical[_count] = entry;
            _count++;
            MaximumSpeed = Math.Max(MaximumSpeed, entry.Velocity.Length());
        }
        if (previous > _count)
        {
            Array.Clear(_horizontal, _count, previous - _count);
            Array.Clear(_vertical, _count, previous - _count);
        }
        _horizontal.AsSpan(0, _count).Sort(AxisComparer.HorizontalComparison);
        _vertical.AsSpan(0, _count).Sort(AxisComparer.VerticalComparison);
    }

    internal ReadOnlySpan<Entry> Query(Vector2 position, float radius)
    {
        var left = Bound(_horizontal, position.X - radius, false, false);
        var right = Bound(_horizontal, position.X + radius, false, true);
        var top = Bound(_vertical, position.Y - radius, true, false);
        var bottom = Bound(_vertical, position.Y + radius, true, true);
        return right - left <= bottom - top ? _horizontal.AsSpan(left, right - left) : _vertical.AsSpan(top, bottom - top);
    }

    private int Bound(Entry[] entries, float value, bool vertical, bool upper)
    {
        var low = 0;
        var high = _count;
        while (low < high)
        {
            var middle = low + (high - low) / 2;
            var coordinate = vertical ? entries[middle].Position.Y : entries[middle].Position.X;
            if (coordinate < value || upper && coordinate == value) low = middle + 1;
            else high = middle;
        }
        return low;
    }

    internal readonly struct Entry(ShipController ship, Vector2 position, Vector2 velocity)
    {
        internal ShipController Ship { get; } = ship;
        internal Vector2 Position { get; } = position;
        internal Vector2 Velocity { get; } = velocity;
    }

    private sealed class AxisComparer(bool vertical) : IComparer<Entry>
    {
        internal static readonly AxisComparer Horizontal = new(false);
        internal static readonly AxisComparer Vertical = new(true);
        internal static readonly Comparison<Entry> HorizontalComparison = Horizontal.Compare;
        internal static readonly Comparison<Entry> VerticalComparison = Vertical.Compare;
        public int Compare(Entry left, Entry right) => vertical
            ? left.Position.Y.CompareTo(right.Position.Y)
            : left.Position.X.CompareTo(right.Position.X);
    }
}
