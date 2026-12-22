using System;
using sMPGWM.Scripts.MovementSystem;
using sMPGWM.Scripts.WeaponSystem;

namespace sMPGWM.Scripts.NetworkSystem;

public static class ProjectileEventCodec
{
    public const int HeaderBytes = 25, FlightBytes = 66, TerminalBytes = 75;
    public const int MaxFlights = (1200 - HeaderBytes) / FlightBytes;
    public const int MaxTerminals = (1200 - HeaderBytes) / TerminalBytes;
    public const int MaxEvents = MaxFlights > MaxTerminals ? MaxFlights : MaxTerminals;
    public const long Live = -1;

    internal static bool IsFlight(ProjectileEventKind kind) =>
        kind is ProjectileEventKind.Launch or ProjectileEventKind.Baseline or ProjectileEventKind.Correction;

    public static bool IsValid(in ProjectileEvent value, int profileCount)
    {
        if (profileCount is < 1 or > ShotEventCodec.MaxProfiles || (uint)value.Profile >= profileCount ||
            value.Session == Guid.Empty || value.Tick is < 0 or > SnapshotEnvelope.MaxTick ||
            value.Entity < 0 || value.Generation is < 0 or > SnapshotEnvelope.MaxTick ||
            value.TargetContact && value.Kind != ProjectileEventKind.Impact ||
            !value.ShieldImpact.IsValid(value.ShieldContact) ||
            !ProjectileEvent.ValidSource(value.Item, value.Sequence) || value.IsAbility && value.Muzzle != 0) return false;
        if (IsFlight(value.Kind))
            return (value.Entity > 0 || value.Kind != ProjectileEventKind.Launch) && value.Muzzle >= 0 &&
                value.Origin.IsFinite() && value.Velocity.LengthSquared() is > 0 and <= float.MaxValue &&
                value.DurationTicks is > 0 and < SnapshotEnvelope.MaxTick && !value.ShieldContact;
        if (!value.Position.IsFinite()) return false;
        return value.Kind switch
        {
            ProjectileEventKind.Impact => value.Normal.LengthSquared() is >= .99f and <= 1.01f,
            ProjectileEventKind.Expire => !value.ShieldContact && value.Normal == default,
            _ => false
        };
    }

    private static bool MatchesBatch(in ProjectileEvent value, Guid session, long cutoff, bool flight, int profileCount) =>
        value.Session == session && IsValid(value, profileCount) && IsFlight(value.Kind) == flight &&
        (cutoff == Live ? value.Kind != ProjectileEventKind.Baseline :
            value.Kind == ProjectileEventKind.Baseline && value.Tick <= cutoff && cutoff - value.Tick < value.DurationTicks);

    public static void EncodeInto(Guid session, long cutoff, ReadOnlySpan<ProjectileEvent> events, Span<byte> bytes, int profileCount)
    {
        var flight = events.IsEmpty || IsFlight(events[0].Kind);
        if (session == Guid.Empty || cutoff is < Live or > SnapshotEnvelope.MaxTick ||
            events.IsEmpty && cutoff == Live || events.Length > (flight ? MaxFlights : MaxTerminals) ||
            bytes.Length != HeaderBytes + events.Length * (flight ? FlightBytes : TerminalBytes))
            throw new ArgumentException("Invalid projectile batch.");
        var writer = new MovementWire.Writer(bytes);
        writer.Guid(session); writer.Long(cutoff); writer.Byte((byte)events.Length);
        foreach (ref readonly var value in events)
        {
            if (!MatchesBatch(value, session, cutoff, flight, profileCount))
                throw new ArgumentException("Invalid projectile event.");
            writer.Byte((byte)value.Kind); writer.Byte((byte)value.Profile);
            writer.Long(value.Tick); writer.Long(unchecked((long)value.Item)); writer.Long(value.Sequence);
            writer.Int(value.Entity); writer.Long(value.Generation);
            if (flight)
            {
                writer.Int(value.Muzzle); writer.Vector(value.Origin); writer.Vector(value.Velocity);
                writer.Long(BitConverter.DoubleToInt64Bits(value.DurationTicks));
            }
            else
            {
                writer.Vector(value.Position); writer.Vector(value.Normal);
                writer.Int(value.ShieldImpact.Entity); writer.Vector(value.ShieldImpact.LocalPoint);
                writer.Long(value.ShieldImpact.Revision);
                writer.Byte((byte)((value.ShieldContact ? 1 : 0) | (value.TargetContact ? 2 : 0)));
            }
        }
    }

    public static bool TryDecode(ReadOnlySpan<byte> bytes, Span<ProjectileEvent> destination, int profileCount,
        out Guid session, out long cutoff, out int count)
    {
        session = default; cutoff = Live; count = 0;
        if (bytes.Length is < HeaderBytes or > 1200) return false;
        var reader = new MovementWire.Reader(bytes);
        session = reader.Guid(); cutoff = reader.Long(); var length = reader.Byte();
        if (session == Guid.Empty || cutoff is < Live or > SnapshotEnvelope.MaxTick || length > destination.Length)
            return false;
        if (length == 0) return cutoff != Live && bytes.Length == HeaderBytes;
        var flight = bytes.Length == HeaderBytes + length * FlightBytes;
        if (!flight && bytes.Length != HeaderBytes + length * TerminalBytes) return false;
        for (var i = 0; i < length; i++)
        {
            var kind = (ProjectileEventKind)reader.Byte(); var profile = reader.Byte();
            var tick = reader.Long(); var item = unchecked((ulong)reader.Long()); var sequence = reader.Long();
            var entity = reader.Int(); var generation = reader.Long();
            ProjectileEvent value;
            if (flight)
            {
                var muzzle = reader.Int(); var origin = reader.Vector();
                value = new(session, tick, item, sequence, entity, generation, muzzle, profile,
                    origin, reader.Vector(), BitConverter.Int64BitsToDouble(reader.Long()),
                    origin, default, false, kind);
            }
            else
            {
                var position = reader.Vector(); var normal = reader.Vector();
                var impact = new ShieldImpact(reader.Int(), reader.Vector()) { Revision = reader.Long() };
                var flags = reader.Byte();
                if (flags > 3) return false;
                value = new(session, tick, item, sequence, entity, generation, 0, profile, default, default, 0,
                    position, normal, (flags & 1) != 0, kind) { TargetContact = (flags & 2) != 0, ShieldImpact = impact };
            }
            if (!MatchesBatch(value, session, cutoff, flight, profileCount)) return false;
            destination[i] = value;
        }
        count = length;
        return true;
    }
}
