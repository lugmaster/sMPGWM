using System;
using System.Collections.Generic;
using sMPGWM.Scripts.NetworkSystem;

namespace sMPGWM.Scripts.MovementSystem;

public static class MovementConfigurationWire
{
    public const int HeaderBytes = 17, StateBytes = 12 + MovementWire.ConfigurationBytes;

    public static void EncodeInto(Guid session, IReadOnlyList<MovementSample> samples, Func<string, int> entityIndex, Span<byte> bytes)
    {
        if (session == Guid.Empty || samples.Count is < 1 or > WorldTopology.MaxEntities || bytes.Length != HeaderBytes + samples.Count * StateBytes)
            throw new ArgumentException("Invalid movement configuration batch.");
        var writer = new MovementWire.Writer(bytes);
        writer.Guid(session); writer.Byte((byte)samples.Count);
        for (var i = 0; i < samples.Count; i++)
        {
            var sample = samples[i];
            var index = entityIndex(sample.Entity);
            if (index <= 0) throw new ArgumentException("Unknown movement configuration entity.");
            writer.Int(index); writer.Long(sample.ConfigurationRevision); writer.Configuration(sample.Configuration);
        }
    }

    public static bool TryDecode(ReadOnlySpan<byte> bytes, Func<int, string?> resolveEntity,
        Span<MovementConfigurationState> states, out Guid session, out int count)
    {
        session = default; count = 0;
        if (bytes.Length < HeaderBytes || bytes.Length > HeaderBytes + WorldTopology.MaxEntities * StateBytes) return false;
        var reader = new MovementWire.Reader(bytes);
        session = reader.Guid(); var length = reader.Byte();
        if (session == Guid.Empty || length is < 1 or > WorldTopology.MaxEntities || states.Length < length || bytes.Length != HeaderBytes + length * StateBytes) return false;
        for (var i = 0; i < length; i++)
        {
            var entity = resolveEntity(reader.Int()); var revision = reader.Long();
            var configuration = reader.Configuration(out var valid);
            if (entity == null || revision < 0 || !valid) return false;
            for (var j = 0; j < i; j++)
                if (states[j].Entity == entity) return false;
            states[i] = new(entity, revision, configuration);
        }
        count = length;
        return true;
    }
}
