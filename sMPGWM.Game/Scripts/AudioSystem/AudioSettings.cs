using System;
using Godot;
using sMPGWM.Scripts.GameConfigSystem;

namespace sMPGWM.Scripts.AudioSystem;

internal static class AudioSettings
{
    internal const string ConfigSection = "audio";
    private const string VolumeKey = "volumes";
    internal const string MusicBus = "Music";
    internal const string SoundBus = "Sound";
    internal static readonly StringName EnginesBus = new("Engines");
    internal static readonly StringName WeaponsBus = new("Weapons");
    internal static readonly StringName ExplosionsBus = new("Explosions");
    internal static readonly StringName ImpactsBus = new("Impacts");
    internal static readonly StringName AbilitiesBus = new("Abilities");

    internal static AudioVolumes Defaults { get; private set; }
    internal static AudioVolumes Current { get; private set; }
    internal static float EngineGainDb { get; private set; }
    internal static float PlayerEngineTrimDb { get; private set; }
    internal static float WeaponGainDb { get; private set; }
    internal static float CombatRadius { get; private set; }
    internal static double CombatReleaseSeconds { get; private set; }

    internal static void Load(ConfigLoader config)
    {
        Defaults = AudioVolumes.Parse(config.GetDefaultValue(ConfigSection, VolumeKey));
        Current = AudioVolumes.Parse(config.GetValue(ConfigSection, VolumeKey));
        EngineGainDb = (float)Number("engine_gain_db", -40, 12);
        PlayerEngineTrimDb = (float)Number("player_engine_trim_db", -40, 12);
        WeaponGainDb = (float)Number("weapon_gain_db", -40, 12);
        CombatRadius = (float)Number("combat_radius_px", 1, 100000);
        CombatReleaseSeconds = Number("combat_release_seconds", 0, 60);
        Preview(Current);

        double Number(string key, double min, double max)
        {
            var value = config.GetValue(ConfigSection, key);
            var number = value.VariantType is Variant.Type.Float or Variant.Type.Int ? value.AsDouble() : double.NaN;
            if (!double.IsFinite(number) || number < min || number > max)
                throw new InvalidOperationException($"[audio] {key} must be within {min}..{max}.");
            return number;
        }
    }

    internal static Error Save(AudioVolumes volumes)
    {
        if (!volumes.IsValid) return Error.InvalidData;
        using var values = volumes.Serialize();
        var result = ConfigLoader.Instance.SaveValue(ConfigSection, VolumeKey, values);
        if (result == Error.Ok) Current = volumes;
        Preview(Current);
        return result;
    }

    internal static void Preview(AudioVolumes volumes)
    {
        if (!volumes.IsValid) throw new ArgumentOutOfRangeException(nameof(volumes));
        Apply("Master", volumes.Master);
        Apply(MusicBus, volumes.Music);
        Apply(SoundBus, volumes.Sound);
    }

    private static void Apply(string bus, int percent)
    {
        var index = AudioServer.GetBusIndex(bus);
        if (index < 0) throw new InvalidOperationException($"Missing audio bus '{bus}' in default_bus_layout.tres.");
        if (percent > 0) AudioServer.SetBusVolumeLinear(index, percent / 100f);
        AudioServer.SetBusMute(index, percent == 0);
    }
}
