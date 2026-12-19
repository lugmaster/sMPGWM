using System;
using Godot;
using Dictionary = Godot.Collections.Dictionary;

namespace sMPGWM.Scripts.AudioSystem;

internal readonly record struct AudioVolumes(int Master, int Music, int Sound)
{
    internal bool IsValid => Master is >= 0 and <= 100 && Music is >= 0 and <= 100 && Sound is >= 0 and <= 100;

    internal Dictionary Serialize() => new() { ["master"] = Master, ["music"] = Music, ["sound"] = Sound };

    internal static AudioVolumes Parse(Variant value)
    {
        if (value.VariantType != Variant.Type.Dictionary)
            throw new InvalidOperationException("[audio] volumes must contain master, music and sound.");
        var values = value.AsGodotDictionary();
        return new(Read("master"), Read("music"), Read("sound"));

        int Read(string key)
        {
            if (!values.TryGetValue(key, out var level) || level.VariantType != Variant.Type.Int ||
                level.AsInt64() is < 0 or > 100)
                throw new InvalidOperationException($"[audio] volumes.{key} must be an integer within 0..100.");
            return level.AsInt32();
        }
    }
}
