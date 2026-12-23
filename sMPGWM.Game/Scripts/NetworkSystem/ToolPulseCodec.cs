using System;
using sMPGWM.Scripts.MovementSystem;
using sMPGWM.Scripts.ToolSystem;

namespace sMPGWM.Scripts.NetworkSystem;

public static class ToolPulseCodec
{
    public const int HeaderBytes = 17, EventBytes = 58, MaxEvents = (1200 - HeaderBytes) / EventBytes;
    public const int MaxProfiles = byte.MaxValue + 1;

    public static void EncodeInto(Guid session, ReadOnlySpan<AcceptedToolPulse> pulses, Span<byte> bytes, int profileCount)
    {
        if (session == Guid.Empty || pulses.Length is < 1 or > MaxEvents ||
            bytes.Length != HeaderBytes + pulses.Length * EventBytes) throw new ArgumentException("Invalid tool pulse batch.");
        var writer = new MovementWire.Writer(bytes);
        writer.Guid(session); writer.Byte((byte)pulses.Length);
        foreach (var pulse in pulses)
        {
            if (pulse.Session != session || !IsValid(pulse, profileCount)) throw new ArgumentException("Invalid tool pulse.");
            writer.Long(pulse.Tick); writer.Int(pulse.Shooter); writer.Long((long)pulse.Item);
            writer.Long(pulse.Sequence); writer.Byte((byte)pulse.Kind); writer.Byte((byte)pulse.Profile);
            writer.Int(pulse.DurationTicks);
            writer.Vector(pulse.Origin); writer.Vector(pulse.Endpoint); writer.Vector(pulse.StrokeEnd);
        }
    }

    public static bool TryDecode(ReadOnlySpan<byte> bytes, Span<AcceptedToolPulse> pulses, int profileCount,
        out Guid session, out int count)
    {
        session = default; count = 0;
        if (bytes.Length < HeaderBytes || bytes.Length > HeaderBytes + MaxEvents * EventBytes) return false;
        var reader = new MovementWire.Reader(bytes);
        session = reader.Guid(); var length = reader.Byte();
        if (session == Guid.Empty || length is < 1 or > MaxEvents || length > pulses.Length ||
            bytes.Length != HeaderBytes + length * EventBytes) return false;
        for (var i = 0; i < length; i++)
        {
            var pulse = new AcceptedToolPulse(session, reader.Long(), reader.Int(), unchecked((ulong)reader.Long()),
                reader.Long(), (ToolKind)reader.Byte(), reader.Byte(), reader.Int(), reader.Vector(), reader.Vector(), reader.Vector());
            if (!IsValid(pulse, profileCount)) return false;
            pulses[i] = pulse;
        }
        count = length;
        return true;
    }

    public static bool IsValid(in AcceptedToolPulse pulse, int profileCount) =>
        profileCount is > 0 and <= MaxProfiles && pulse.Profile >= 0 && pulse.Profile < profileCount &&
        pulse.Session != Guid.Empty &&
        pulse.Tick is >= 0 and <= SnapshotEnvelope.MaxTick && pulse.Shooter > 0 &&
        pulse.Item is > 0 and <= long.MaxValue && pulse.Sequence is > 0 and < long.MaxValue &&
        pulse.Kind is ToolKind.Mining or ToolKind.Repairing && pulse.DurationTicks is > 0 and <= 3600 &&
        pulse.Origin.IsFinite() && pulse.Endpoint.IsFinite() && pulse.StrokeEnd.IsFinite();
}
