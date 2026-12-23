using System;
using System.Collections.Generic;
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
    internal static readonly StringName TargetHitsBus = new("TargetHits");
    internal static readonly StringName AbilitiesBus = new("Abilities");
    private static readonly Dictionary<string, float> MusicTrims = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, float> FireTrims = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, float> ImpactTrims = new(StringComparer.Ordinal);

    internal static AudioVolumes Defaults { get; private set; }
    internal static AudioVolumes Current { get; private set; }
    internal static float MusicGainLinear { get; private set; }
    internal static float EngineGainDb { get; private set; }
    internal static float PlayerEngineTrimDb { get; private set; }
    internal static float ItemPickupGainDb { get; private set; }
    private static float WeaponGainDb { get; set; }
    internal static float CombatRadius { get; private set; }
    internal static double CombatReleaseSeconds { get; private set; }

    internal static float GetMusicTrimDb(string path) => MusicTrims.GetValueOrDefault(path);

    internal static (float Fire, float Impact) GetWeaponGainsDb(string presentationId) =>
        (WeaponGainDb + FireTrims.GetValueOrDefault(presentationId),
            WeaponGainDb + ImpactTrims.GetValueOrDefault(presentationId));

    internal static void Load(ConfigLoader config)
    {
        Defaults = AudioVolumes.Parse(config.GetDefaultValue(ConfigSection, VolumeKey));
        Current = AudioVolumes.Parse(config.GetValue(ConfigSection, VolumeKey));
        MusicGainLinear = (float)Number("music_gain_linear", 0, 1);
        LoadTrims("music_track_trim_db", MusicTrims, "track path");
        EngineGainDb = (float)Number("engine_gain_db", -40, 12);
        PlayerEngineTrimDb = (float)Number("player_engine_trim_db", -40, 12);
        ItemPickupGainDb = (float)Number("item_pickup_gain_db", -40, 12);
        WeaponGainDb = (float)Number("weapon_gain_db", -40, 12);
        LoadTrims("weapon_fire_trim_db", FireTrims, "weapon presentation ID");
        LoadTrims("weapon_impact_trim_db", ImpactTrims, "weapon presentation ID");
        CombatRadius = (float)Number("combat_radius_px", 1, 100000);
        CombatReleaseSeconds = Number("combat_release_seconds", 0, 60);
        Preview(Current);

        double Number(string key, double min, double max) =>
            ReadNumber(config.GetValue(ConfigSection, key), key, min, max);

        void LoadTrims(string key, Dictionary<string, float> trims, string entryName)
        {
            var value = config.GetValue(ConfigSection, key);
            if (value.VariantType != Variant.Type.Dictionary)
                throw new InvalidOperationException($"[audio] {key} must map {entryName}s to dB.");
            using var entries = value.AsGodotDictionary();
            trims.Clear();
            foreach (var (name, gain) in entries)
            {
                var id = name.VariantType == Variant.Type.String ? name.AsString() : null;
                if (string.IsNullOrWhiteSpace(id))
                    throw new InvalidOperationException($"[audio] {key} requires a {entryName}.");
                trims.Add(id, (float)ReadNumber(gain, $"{key}.{id}", -40, 12));
            }
        }

        static double ReadNumber(Variant value, string key, double min, double max)
        {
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
