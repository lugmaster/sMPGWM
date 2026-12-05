using System;
using sMPGWM.Scripts.MovementSystem;

namespace sMPGWM.Scripts.NetworkSystem;

public static class MiningHitCodec
{
    public const int HeaderBytes = 25, EventBytes = 44, MaxEvents = 32;

    public static void EncodeInto(Guid session, long batch, ReadOnlySpan<MiningHitEvent> hits, Span<byte> bytes)
    {
        if (session == Guid.Empty || batch <= 0 || hits.Length is < 1 or > MaxEvents ||
            bytes.Length != HeaderBytes + hits.Length * EventBytes) throw new ArgumentException("Invalid mining hit batch.");
        var writer = new MovementWire.Writer(bytes);
        writer.Guid(session); writer.Long(batch); writer.Byte((byte)hits.Length);
        foreach (var hit in hits)
        {
            if (!IsValid(hit)) throw new ArgumentException("Invalid mining hit.");
            writer.Long(hit.Tick); writer.Int(hit.Shooter); writer.Long((long)hit.Item);
            writer.Long(hit.Sequence); writer.Int(hit.Field); writer.Long(hit.Generation); writer.Int(hit.Slot);
        }
    }

    public static bool TryDecode(ReadOnlySpan<byte> bytes, Span<MiningHitEvent> hits, out Guid session, out long batch, out int count)
    {
        session = default; batch = 0; count = 0;
        if (bytes.Length < HeaderBytes || bytes.Length > HeaderBytes + MaxEvents * EventBytes) return false;
        var reader = new MovementWire.Reader(bytes);
        session = reader.Guid(); batch = reader.Long(); var length = reader.Byte();
        if (session == Guid.Empty || batch <= 0 || length is < 1 or > MaxEvents || length > hits.Length ||
            bytes.Length != HeaderBytes + length * EventBytes) return false;
        for (var i = 0; i < length; i++)
        {
            var hit = new MiningHitEvent(reader.Long(), reader.Int(), unchecked((ulong)reader.Long()), reader.Long(), reader.Int(), reader.Long(), reader.Int());
            if (!IsValid(hit)) return false;
            hits[i] = hit;
        }
        count = length;
        return true;
    }

    public static bool IsValid(MiningHitEvent hit) => hit.Tick is >= 0 and <= SnapshotEnvelope.MaxTick && hit.Shooter > 0 &&
        hit.Item is > 0 and <= long.MaxValue && hit.Sequence is > 0 and < long.MaxValue && hit.Field > 0 && hit.Generation is > 0 and < long.MaxValue && hit.Slot >= 0 && hit.Slot < AsteroidSystem.AsteroidBaselineProtocol.MaxInstances;
}
