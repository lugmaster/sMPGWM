using System;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.MovementSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Scripts.NetworkSystem;

internal static class AreaSnapshotCodec
{
    internal const int HeaderBytes = 33;
    internal const int RowBytes = 37;

    internal static void EncodeInto(Guid session, long tick, long revision, ReadOnlySpan<TemporaryArea> areas,
        Func<string, int> entityIndex, Span<byte> bytes)
    {
        if (session == Guid.Empty || tick is < 0 or > SnapshotEnvelope.MaxTick || revision < areas.Length ||
            revision == long.MaxValue || areas.Length > GameWorld.MaximumAreas ||
            bytes.Length != HeaderBytes + areas.Length * RowBytes)
            throw new ArgumentException("Invalid area snapshot.");
        var writer = new MovementWire.Writer(bytes);
        writer.Guid(session);
        writer.Long(tick);
        writer.Long(revision);
        writer.Byte((byte)areas.Length);
        foreach (ref readonly var area in areas)
        {
            writer.Long(area.Id);
            writer.Int(area.Effect);
            writer.Vector(area.Centre);
            writer.Long(area.Deadline);
            writer.Int(area.Faction);
            writer.Int(area.CasterId == null ? 0 : entityIndex(area.CasterId));
            writer.Byte((byte)area.AffectedTargets);
        }
    }

    internal static bool TryDecode(ReadOnlySpan<byte> bytes, Guid session, long previousTick, long previousRevision,
        GameplayCatalogues data, Func<int, string?> resolveEntity, Span<TemporaryArea> destination,
        out long tick, out long revision, out int count)
    {
        tick = revision = count = 0;
        if (bytes.Length < HeaderBytes || session == Guid.Empty) return false;
        var reader = new MovementWire.Reader(bytes);
        if (reader.Guid() != session) return false;
        tick = reader.Long();
        revision = reader.Long();
        var length = reader.Byte();
        if (tick < previousTick || tick is < 0 or > SnapshotEnvelope.MaxTick ||
            revision <= previousRevision || revision < length || revision == long.MaxValue ||
            length > GameWorld.MaximumAreas || length > destination.Length ||
            bytes.Length != HeaderBytes + length * RowBytes) return false;
        for (var i = 0; i < length; i++)
        {
            var id = reader.Long();
            var effectIndex = reader.Int();
            var centre = reader.Vector();
            var deadline = reader.Long();
            var faction = reader.Int();
            var casterIndex = reader.Int();
            var caster = casterIndex > 0 ? resolveEntity(casterIndex) : null;
            if (casterIndex < 0 || casterIndex != 0 && caster == null ||
                (uint)effectIndex >= data.Effects.All.Count || data.Effects.All[effectIndex] is not CreateAreaEffect effect)
                return false;
            var radius = (float)data.Targeting.GetById(effect.TargetingId).Radius!.Value;
            var area = new TemporaryArea(id, effectIndex, centre, radius, deadline, faction, caster, (TargetCategories)reader.Byte());
            if (!area.IsValid(data, tick)) return false;
            for (var j = 0; j < i; j++)
                if (destination[j].Id == id) return false;
            destination[i] = area;
        }
        count = length;
        return true;
    }
}
