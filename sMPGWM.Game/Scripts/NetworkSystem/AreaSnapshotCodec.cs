using System;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.MovementSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Scripts.NetworkSystem;

internal static class AreaSnapshotCodec
{
    internal const int HeaderBytes = 34;
    internal const int RowBytes = 42;
    internal const int OrbBytes = 61;

    internal static void EncodeInto(Guid session, long tick, long revision, ReadOnlySpan<TemporaryArea> areas,
        ReadOnlySpan<DeployedOrb> orbs, GameplayCatalogues data, Func<string, int> entityIndex, Span<byte> bytes)
    {
        if (session == Guid.Empty || tick is < 0 or > SnapshotEnvelope.MaxTick || revision < areas.Length + orbs.Length ||
            revision == long.MaxValue || areas.Length > GameWorld.MaximumAreas ||
            orbs.Length > GameWorld.MaximumOrbs || bytes.Length != HeaderBytes + areas.Length * RowBytes + orbs.Length * OrbBytes)
            throw new ArgumentException("Invalid area snapshot.");
        var writer = new MovementWire.Writer(bytes);
        writer.Guid(session);
        writer.Long(tick);
        writer.Long(revision);
        writer.Byte((byte)areas.Length);
        writer.Byte((byte)orbs.Length);
        foreach (ref readonly var area in areas)
        {
            writer.Long(area.Id);
            writer.Int(area.Effect);
            writer.Vector(area.Centre);
            writer.Long(area.Deadline);
            writer.Int(area.Faction);
            writer.Int(area.CasterId == null ? 0 : entityIndex(area.CasterId));
            writer.Byte((byte)area.AffectedTargets);
            writer.Int(area.Ability == null ? 0 : data.AbilityDefinitions.GetIndexById(area.Ability.Id) + 1);
            writer.Byte((byte)area.SourceId);
        }
        foreach (ref readonly var orb in orbs)
        {
            writer.Long(orb.Id);
            writer.Int(orb.Ability);
            writer.Long(orb.Owner);
            writer.Int(orb.CasterId == null ? 0 : entityIndex(orb.CasterId));
            writer.Int(orb.Faction);
            writer.Vector(orb.CasterPosition);
            writer.Vector(orb.Destination);
            writer.Long(orb.LaunchTick);
            writer.Long(orb.DetonationTick);
            writer.Byte((byte)orb.SourceId);
        }
    }

    internal static bool TryDecode(ReadOnlySpan<byte> bytes, Guid session, long previousTick, long previousRevision,
        GameplayCatalogues data, Func<int, string?> resolveEntity, Span<TemporaryArea> destination,
        Span<DeployedOrb> orbs, out long tick, out long revision, out int count, out int orbCount)
    {
        tick = revision = count = orbCount = 0;
        if (bytes.Length < HeaderBytes || session == Guid.Empty) return false;
        var reader = new MovementWire.Reader(bytes);
        if (reader.Guid() != session) return false;
        tick = reader.Long();
        revision = reader.Long();
        var length = reader.Byte();
        var orbLength = reader.Byte();
        if (tick < previousTick || tick is < 0 or > SnapshotEnvelope.MaxTick ||
            revision <= previousRevision || revision < length + orbLength || revision == long.MaxValue ||
            length > GameWorld.MaximumAreas || length > destination.Length ||
            orbLength > GameWorld.MaximumOrbs || orbLength > orbs.Length ||
            bytes.Length != HeaderBytes + length * RowBytes + orbLength * OrbBytes) return false;
        for (var i = 0; i < length; i++)
        {
            var id = reader.Long();
            var effectIndex = reader.Int();
            var centre = reader.Vector();
            var deadline = reader.Long();
            var faction = reader.Int();
            var casterIndex = reader.Int();
            var caster = casterIndex > 0 ? resolveEntity(casterIndex) : null;
            var targets = (TargetCategories)reader.Byte();
            var ability = reader.Int();
            var sourceId = (EffectSource)reader.Byte();
            if (ability < 0 || ability > data.AbilityDefinitions.All.Count ||
                casterIndex < 0 || casterIndex != 0 && caster == null ||
                (uint)effectIndex >= data.Effects.All.Count || data.Effects.All[effectIndex] is not CreateAreaEffect effect)
                return false;
            var radius = (float)data.Targeting.GetById(effect.TargetingId).Radius!.Value;
            var area = new TemporaryArea(id, effectIndex, centre, radius, deadline, faction, caster, targets)
                { SourceId = sourceId, Ability = ability == 0 ? null : data.AbilityDefinitions.All[ability - 1] };
            if (!area.IsValid(data, tick)) return false;
            for (var j = 0; j < i; j++)
                if (destination[j].Id == id) return false;
            destination[i] = area;
        }
        for (var i = 0; i < orbLength; i++)
        {
            var id = reader.Long();
            var ability = reader.Int();
            var owner = reader.Long();
            var casterIndex = reader.Int();
            var caster = casterIndex > 0 ? resolveEntity(casterIndex) : null;
            if (casterIndex < 0 || casterIndex != 0 && caster == null) return false;
            var orb = new DeployedOrb(id, ability, owner, caster, reader.Int(), reader.Vector(), reader.Vector(),
                reader.Long(), reader.Long()) { SourceId = (EffectSource)reader.Byte() };
            if (!orb.IsValid(data, tick) || !orb.IsUnique(destination[..length], orbs[..i])) return false;
            orbs[i] = orb;
        }
        count = length;
        orbCount = orbLength;
        return true;
    }
}
