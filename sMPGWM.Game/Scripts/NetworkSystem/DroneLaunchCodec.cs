using System;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.MovementSystem;

namespace sMPGWM.Scripts.NetworkSystem;

internal static class DroneLaunchCodec
{
    internal const int HeaderBytes = 17, EventBytes = 36, MaxEvents = (1200 - HeaderBytes) / EventBytes;

    internal static bool IsValid(in AcceptedDroneLaunch launch, GameplayCatalogues data) =>
        launch.Session != Guid.Empty && launch.Tick is >= 0 and <= SnapshotEnvelope.MaxTick &&
        launch.Sequence is > 0 and < long.MaxValue && launch.Caster > 0 && launch.Target > 0 &&
        launch.Origin.IsFinite() && (uint)launch.ItemIndex < data.Items.All.Count &&
        data.Items.All[launch.ItemIndex] is ConsumableItemDefinition { CategoryId: "drone" };

    internal static void EncodeInto(Guid session, ReadOnlySpan<AcceptedDroneLaunch> launches, Span<byte> bytes,
        GameplayCatalogues data)
    {
        if (launches.Length is < 1 or > MaxEvents || bytes.Length != HeaderBytes + launches.Length * EventBytes)
            throw new ArgumentException("Invalid drone launch batch.");
        var writer = new MovementWire.Writer(bytes);
        writer.Guid(session);
        writer.Byte((byte)launches.Length);
        foreach (ref readonly var launch in launches)
        {
            if (launch.Session != session || !IsValid(launch, data)) throw new ArgumentException("Invalid drone launch.");
            writer.Long(launch.Tick);
            writer.Long(launch.Sequence);
            writer.Int(launch.Caster);
            writer.Int(launch.Target);
            writer.Int(launch.ItemIndex);
            writer.Vector(launch.Origin);
        }
    }

    internal static bool TryDecode(ReadOnlySpan<byte> bytes, Guid session, Span<AcceptedDroneLaunch> launches,
        GameplayCatalogues data, out int count)
    {
        count = 0;
        if (bytes.Length < HeaderBytes || session == Guid.Empty) return false;
        var reader = new MovementWire.Reader(bytes);
        if (reader.Guid() != session) return false;
        var length = reader.Byte();
        if (length is < 1 or > MaxEvents || length > launches.Length || bytes.Length != HeaderBytes + length * EventBytes)
            return false;
        for (var i = 0; i < length; i++)
        {
            var launch = new AcceptedDroneLaunch(session, reader.Long(), reader.Long(), reader.Int(), reader.Int(),
                reader.Int(), reader.Vector());
            if (!IsValid(launch, data)) return false;
            launches[i] = launch;
        }
        count = length;
        return true;
    }
}
