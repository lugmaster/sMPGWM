using System;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.MovementSystem;

namespace sMPGWM.Scripts.NetworkSystem;

internal static class ConsumableUseCodec
{
    internal const int HeaderBytes = 17, EventBytes = 36, MaxEvents = (1200 - HeaderBytes) / EventBytes;

    internal static bool IsValid(in AcceptedConsumableUse use, GameplayCatalogues data) =>
        use.Session != Guid.Empty && use.Tick is >= 0 and <= SnapshotEnvelope.MaxTick &&
        use.Sequence is > 0 and < long.MaxValue && use.Caster > 0 && use.Target > 0 &&
        use.Origin.IsFinite() && (uint)use.ItemIndex < data.Items.All.Count &&
        data.Items.All[use.ItemIndex] is ConsumableItemDefinition item &&
        (item.CategoryId == "drone" || item.CategoryId == "kit" && use.Caster == use.Target);

    internal static void EncodeInto(Guid session, ReadOnlySpan<AcceptedConsumableUse> uses, Span<byte> bytes,
        GameplayCatalogues data)
    {
        if (uses.Length is < 1 or > MaxEvents || bytes.Length != HeaderBytes + uses.Length * EventBytes)
            throw new ArgumentException("Invalid consumable use batch.");
        var writer = new MovementWire.Writer(bytes);
        writer.Guid(session);
        writer.Byte((byte)uses.Length);
        foreach (ref readonly var use in uses)
        {
            if (use.Session != session || !IsValid(use, data)) throw new ArgumentException("Invalid consumable use.");
            writer.Long(use.Tick);
            writer.Long(use.Sequence);
            writer.Int(use.Caster);
            writer.Int(use.Target);
            writer.Int(use.ItemIndex);
            writer.Vector(use.Origin);
        }
    }

    internal static bool TryDecode(ReadOnlySpan<byte> bytes, Guid session, Span<AcceptedConsumableUse> uses,
        GameplayCatalogues data, out int count)
    {
        count = 0;
        if (bytes.Length < HeaderBytes || session == Guid.Empty) return false;
        var reader = new MovementWire.Reader(bytes);
        if (reader.Guid() != session) return false;
        var length = reader.Byte();
        if (length is < 1 or > MaxEvents || length > uses.Length || bytes.Length != HeaderBytes + length * EventBytes)
            return false;
        for (var i = 0; i < length; i++)
        {
            var use = new AcceptedConsumableUse(session, reader.Long(), reader.Long(), reader.Int(), reader.Int(),
                reader.Int(), reader.Vector());
            if (!IsValid(use, data)) return false;
            uses[i] = use;
        }
        count = length;
        return true;
    }
}
