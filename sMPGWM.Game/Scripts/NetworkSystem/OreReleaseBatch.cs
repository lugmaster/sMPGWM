using System;
using Godot;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.MovementSystem;

namespace sMPGWM.Scripts.NetworkSystem;

internal sealed class OreReleaseBatch
{
    internal const int Capacity = MovementWire.MaxPlayers * SimulationTiming.StepsPerNetworkTick;
    private const int HeaderBytes = 17, PositionBytes = 8;
    private readonly byte[] _packet = new byte[HeaderBytes + Capacity * PositionBytes];
    private int _count;

    internal bool Pending => _count != 0;
    internal bool Full => _count == Capacity;

    internal void Add(Vector2 position)
    {
        var writer = new MovementWire.Writer(_packet.AsSpan(HeaderBytes + _count * PositionBytes));
        writer.Vector(position);
        _count++;
    }

    internal Span<byte> Take(Guid session)
    {
        var writer = new MovementWire.Writer(_packet);
        writer.Guid(session);
        writer.Byte((byte)_count);
        var length = HeaderBytes + _count * PositionBytes;
        Clear();
        return _packet.AsSpan(0, length);
    }

    internal void Clear() => _count = 0;

    internal static bool TryDecode(ReadOnlySpan<byte> packet, Guid session, Span<Vector2> positions, out int count)
    {
        count = 0;
        if (packet.Length < HeaderBytes || session == Guid.Empty) return false;
        var reader = new MovementWire.Reader(packet);
        if (reader.Guid() != session) return false;
        var length = reader.Byte();
        if (length is 0 or > Capacity || length > positions.Length ||
            packet.Length != HeaderBytes + length * PositionBytes) return false;
        for (var i = 0; i < length; i++)
        {
            positions[i] = reader.Vector();
            if (!positions[i].IsFinite()) return false;
        }
        count = length;
        return true;
    }
}
