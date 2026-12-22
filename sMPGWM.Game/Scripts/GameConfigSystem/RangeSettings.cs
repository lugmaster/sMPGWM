using System;
using Godot;
using Godot.Collections;

namespace sMPGWM.Scripts.GameConfigSystem;

internal readonly record struct RangeSettings(bool ShowPlayerWeaponRange, bool ShowPlayerRadarRange)
{
    internal const string ConfigSection = "ranges";
    private const string PlayerKey = "player";
    internal static RangeSettings Defaults { get; private set; }
    internal static RangeSettings Current { get; private set; }
    internal static EnemyWeaponRangeMode EnemyWeapons { get; private set; }

    internal static void Load(ConfigLoader config)
    {
        Defaults = ReadPlayer(config.GetDefaultValue(ConfigSection, PlayerKey));
        Current = ReadPlayer(config.GetValue(ConfigSection, PlayerKey));
        EnemyWeapons = config.GetValue(ConfigSection, "enemy_weapons").AsString() switch
        {
            "off" => EnemyWeaponRangeMode.Off,
            "selected_only" => EnemyWeaponRangeMode.SelectedOnly,
            "all" => EnemyWeaponRangeMode.All,
            _ => throw new InvalidOperationException("[ranges] enemy_weapons must be off, selected_only or all.")
        };
    }

    private static RangeSettings ReadPlayer(Variant value)
    {
        if (value.VariantType != Variant.Type.Dictionary)
            throw new InvalidOperationException("[ranges] player must contain weapons and radar settings.");
        using var settings = value.AsGodotDictionary();
        return new(Read("weapons"), Read("radar"));

        bool Read(string key)
        {
            if (!settings.TryGetValue(key, out var item) || item.VariantType != Variant.Type.Bool)
                throw new InvalidOperationException($"[ranges] player.{key} must be true or false.");
            return item.AsBool();
        }
    }

    internal Error Save()
    {
        using var settings = new Dictionary { ["weapons"] = ShowPlayerWeaponRange, ["radar"] = ShowPlayerRadarRange };
        var result = ConfigLoader.Instance.SaveValue(ConfigSection, PlayerKey, settings);
        if (result == Error.Ok) Current = this;
        return result;
    }
}
