using System;
using Godot;
using sMPGWM.Scripts.AudioSystem;
using sMPGWM.Scripts.GameFlowSystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.InputSystem;
using GodotAdvancedLogger.addons.godot_advanced_logger.core;

namespace sMPGWM.Scripts.GameConfigSystem;

public static class GameConfig
{
    private static readonly ContextLogger Log = new(nameof(GameConfig));
    public static bool RunSteamEx { get; private set; }
    public static string LobbyName { get; private set; } = string.Empty;
    public static string LobbyMode { get; private set; } = string.Empty;
    public static string LobbyGameId { get; private set; } = string.Empty;
    public static int MaxPlayers { get; private set; }
    public static int Port { get; private set; }
    public static string ServerIpAddress { get; set; } = string.Empty;
    public static string Version { get; private set; } = string.Empty;
    public static int ConnectionTimeout { get; private set; }
    /// <summary>Automatic player respawn delay, in milliseconds.</summary>
    public static double RespawnInterval { get; private set; } = 90000;
    public static float MinCameraZoom { get; private set; } = .5f;
    public static float DefaultCameraZoom { get; private set; } = 1f;
    public static float MaxCameraZoom { get; private set; } = 1f;
    public static float CameraVerticalOffsetFraction { get; private set; } = .08f;
    internal static float CameraVerticalLookAheadWeight { get; private set; } = LookAheadWeight(.28);
    public static long CloakDamageGraceTicks { get; private set; } = SimulationTiming.MillisecondsToTicks(1500);
    internal static int EnemyReactionTicks { get; private set; } = (int)SimulationTiming.MillisecondsToTicks(150);
    internal static int EnemyAimDelayTicks { get; private set; } = (int)SimulationTiming.MillisecondsToTicks(250);
    internal static int EnemyDamageAlertTicks { get; private set; } = 3 * SimulationTiming.StepsPerSecond;
    public static double UnpoweredShieldDrainPercentPerSecond { get; private set; } = 100;
    public static int ShieldOutlinePadding { get; private set; } = 10;
    public static long WeaponIdleReloadDelayTicks { get; private set; } = 2 * SimulationTiming.StepsPerSecond;
    public static long WeaponReactivationCooldownTicks { get; private set; } = SimulationTiming.StepsPerSecond;
    public static float MinCrosshairRangeFraction { get; private set; } = .30f;
    /// <summary>Normalized celestial projection ratio; the host config supplies a percentage (40 becomes 0.40).</summary>
    public static float CelestialParallaxFactor { get; private set; } = 0.60f;
    public static string UniverseSize { get; private set; } = "small";
    public static bool ReloadConfigOnStart { get; private set; }
    public static bool UseDevSpawningFixture { get; private set; }
    public static bool UseDevLoadout { get; private set; }
    public static bool UseDevMapReveal { get; internal set; }
    public static bool UseDevAsteroidReveal { get; internal set; }
    public static double AsteroidRegenerationDelaySeconds { get; private set; } = 600;
    public static double AsteroidPreparationBudgetMs { get; private set; } = 1;
    public static double AsteroidPoolRetentionSeconds { get; private set; } = 3;
    public static int AsteroidMaxBodies { get; private set; } = 212992;
    public static int AsteroidMaxInstancesPerField { get; private set; } = 4096;
    public static int AsteroidMaxShapes { get; private set; } = 3407872;
    public static long AsteroidLayoutMemoryBytes { get; private set; } = 268435456;
    public static int AsteroidAdmissionRowsPerFrame { get; private set; } = 128;
    public static int AsteroidTransferChunksPerTick { get; private set; } = 2;

    public static bool Development { get; private set; }
    public static string GameDataChecksum => GameplayDefinitions.Checksum;
    public static string ConfigDataChecksum { get; private set; } = string.Empty;
    
    public static void Load()
    {
        try
        {
            ConfigLoader.Instance.ApplyLogLevel();
            Log.Debug("Loading game config values.");
            LobbyName = GetConfigValue("general", "lobby_name").AsString();
            LobbyMode = GetConfigValue("general", "lobby_mode").AsString();
            Port = GetConfigValue("general", "port").AsInt32();
            Version = GetConfigValue("general", "version").AsString();
            ConnectionTimeout = GetConfigValue("general", "connection_timeout").AsInt32();
            RespawnInterval = GetConfigValue("general", "respawn_interval").AsDouble();
            if (!double.IsFinite(RespawnInterval) || RespawnInterval <= 0 || RespawnInterval > 86400000)
                throw new InvalidOperationException("respawn_interval must be greater than 0 and at most 86400000 milliseconds.");
            (MinCameraZoom, DefaultCameraZoom, MaxCameraZoom) = ReadCameraZoom();
            CameraVerticalOffsetFraction = ReadCameraVerticalOffsetFraction();
            CameraVerticalLookAheadWeight = ReadCameraVerticalLookAheadWeight();
            CloakDamageGraceTicks = ParseCloakDamageGrace(GetConfigValue("cloak", "damage_grace_ms").AsDouble());
            EnemyReactionTicks = EnemyDelay("reaction_time_ms");
            EnemyAimDelayTicks = EnemyDelay("aim_delay_ms");
            EnemyDamageAlertTicks = EnemyDelay("damage_alert_ms");
            var padding = GetConfigValue("shield", "outline_padding_px");
            if (padding.VariantType != Variant.Type.Int || padding.AsInt64() is < 0 or > 32)
                throw new InvalidOperationException("[shield] outline_padding_px must be an integer within 0..32.");
            ShieldOutlinePadding = padding.AsInt32();
            var drain = GetConfigValue("shield", "unpowered_drain_percent_per_second");
            if (drain.VariantType is not (Variant.Type.Int or Variant.Type.Float) ||
                !double.IsFinite(drain.AsDouble()) || drain.AsDouble() <= 0)
                throw new InvalidOperationException("[shield] unpowered_drain_percent_per_second must be positive.");
            UnpoweredShieldDrainPercentPerSecond = drain.AsDouble();
            WeaponIdleReloadDelayTicks = WeaponDelay("idle_reload_delay_ms");
            WeaponReactivationCooldownTicks = WeaponDelay("reactivation_cooldown_ms");
            MinCrosshairRangeFraction = ReadMinCrosshairRangeFraction();
            CelestialParallaxFactor = ParseCelestialParallaxPercent(GetConfigValue("universe", "celestial_parallax_factor").AsDouble());
            UniverseSize = ParseUniverseSize(GetConfigValue("universe", "size").AsString());
            RunSteamEx = GetConfigValue("general", "run_steam_ex").AsBool();
            ServerIpAddress = GetConfigValue("general", "server_ip_address").AsString();
            ReloadConfigOnStart = GetConfigValue("config", "reload_config_on_start").AsBool();
            UseDevLoadout = GetConfigValue("general", "use_dev_loadout").AsBool();
            UseDevMapReveal = GetConfigValue("general", "use_dev_map_reveal").AsBool();
            UseDevAsteroidReveal = GetConfigValue("general", "use_dev_asteroid_reveal").AsBool();
            AsteroidRegenerationDelaySeconds = AsteroidNumber("regeneration_delay_seconds", 1, 86400);
            AsteroidPreparationBudgetMs = AsteroidNumber("preparation_budget_ms", 0.1, 16);
            AsteroidPoolRetentionSeconds = AsteroidNumber("pool_retention_seconds", 0, 60);
            AsteroidMaxBodies = AsteroidInteger("max_bodies", 1, 1000000);
            AsteroidMaxInstancesPerField = AsteroidInteger("max_instances_per_field", 2, 1000000);
            AsteroidMaxShapes = AsteroidInteger("max_shapes", 1, 4000000);
            AsteroidLayoutMemoryBytes = AsteroidInteger("layout_memory_bytes", 1024, 1073741824);
            AsteroidAdmissionRowsPerFrame = AsteroidInteger("admission_rows_per_frame", 1, 4096);
            AsteroidTransferChunksPerTick = AsteroidInteger("transfer_chunks_per_tick", 1, 32);
            UseDevSpawningFixture = GetConfigValue("general", "use_dev_spawning_fixture").AsBool();
            Development = GetConfigValue("general", "development").AsBool();
            LobbyGameId = GetConfigValue("general", "lobby_game_id").AsString();
            MaxPlayers = GetConfigValue("general", "max_players").AsInt32();
            AudioSettings.Load(ConfigLoader.Instance);
            RangeSettings.Load(ConfigLoader.Instance);
            KeyBindingSettings.LoadConfiguration(
                ConfigLoader.Instance.GetDefaultValue(KeyBindingSettings.ConfigSection, KeyBindingSettings.ConfigKey),
                GetConfigValue(KeyBindingSettings.ConfigSection, KeyBindingSettings.ConfigKey),
                ConfigLoader.Instance.GetValueSource(KeyBindingSettings.ConfigSection, KeyBindingSettings.ConfigKey));
            ConfigDataChecksum = ChecksumGenerator.Compute(ConfigLoader.Instance.CaptureValues());
            Log.Debug("Successfully loaded config values.");
        }
        catch (Exception ex)
        {
            GameFlowManager.Instance.QuitWithOsError($"Error while loading configuration values: {ex.Message}", ex);
        }
    }
    
    public static void EnsureCompatibilityData()
    {
        if (string.IsNullOrEmpty(ConfigDataChecksum))
            throw new InvalidOperationException("Configuration is not loaded.");
        if (string.IsNullOrEmpty(GameDataChecksum))
            throw new InvalidOperationException("Definitions have not been initialized. Complete definition startup before checking compatibility.");
    }

    public static Error SaveKeyBindings(InputEvent?[,] bindings)
    {
        if (!KeyBindingSettings.IsValid(bindings)) return Error.InvalidData;
        var error = ConfigLoader.Instance.SaveValue(KeyBindingSettings.ConfigSection,
            KeyBindingSettings.ConfigKey, KeyBindingSettings.Serialize(bindings));
        if (error == Error.Ok) KeyBindingSettings.Apply(bindings);
        return error;
    }

    internal static long ParseCloakDamageGrace(double milliseconds)
    {
        if (!double.IsFinite(milliseconds) || milliseconds < 0 || milliseconds > 60000)
            throw new InvalidOperationException("[cloak] damage_grace_ms must be within 0..60000.");
        return SimulationTiming.MillisecondsToTicks(milliseconds);
    }

    internal static float ParseCelestialParallaxPercent(double value)
    {
        if (!double.IsFinite(value) || value < 1 || value > 100)
            throw new InvalidOperationException("celestial_parallax_factor must be between 1 and 100 percent (100 disables parallax).");
        return (float)(value / 100);
    }

    internal static string ParseUniverseSize(string value)
    {
        if (value is not ("small" or "medium" or "large"))
            throw new InvalidOperationException("[universe] size must be small, medium, or large.");
        return value;
    }

    internal static (float Minimum, float Default, float Maximum) ReadCameraZoom()
    {
        var minimum = CameraZoom("min_zoom");
        var maximum = CameraZoom("max_zoom");
        if (minimum > maximum)
            throw new InvalidOperationException("[camera] min_zoom must not exceed max_zoom.");
        var initial = CameraZoom("default_zoom");
        if (initial < minimum || initial > maximum)
            throw new InvalidOperationException("[camera] default_zoom must be between min_zoom and max_zoom (inclusive).");
        return (minimum, initial, maximum);
    }

    internal static float ReadCameraVerticalOffsetFraction()
    {
        using var value = GetConfigValue("camera", "vertical_look_ahead_percent");
        var percent = value.VariantType is Variant.Type.Float or Variant.Type.Int ? value.AsDouble() : double.NaN;
        if (!double.IsFinite(percent) || percent is < 50 or >= 100)
            throw new InvalidOperationException("[camera] vertical_look_ahead_percent must be at least 50 and below 100.");
        return (float)((percent - 50) / 100);
    }

    internal static float ReadCameraVerticalLookAheadWeight()
    {
        using var value = GetConfigValue("camera", "vertical_look_ahead_smoothing_seconds");
        var seconds = value.VariantType is Variant.Type.Float or Variant.Type.Int ? value.AsDouble() : double.NaN;
        if (!double.IsFinite(seconds) || seconds is < 0 or > 60)
            throw new InvalidOperationException("[camera] vertical_look_ahead_smoothing_seconds must be within 0..60.");
        return LookAheadWeight(seconds);
    }

    private static float LookAheadWeight(double seconds) =>
        seconds == 0 ? 1f : (float)(1 - Math.Exp(-SimulationTiming.DeltaSeconds / seconds));

    private static float CameraZoom(string key)
    {
        using var value = GetConfigValue("camera", key);
        var zoom = value.VariantType is Variant.Type.Float or Variant.Type.Int ? value.AsSingle() : float.NaN;
        if (!float.IsFinite(zoom) || zoom <= 0)
            throw new InvalidOperationException($"[camera] {key} must be a positive finite number.");
        return zoom;
    }

    internal static int EnemyDelay(string key)
    {
        using var value = GetConfigValue("enemies", key);
        var milliseconds = value.VariantType is Variant.Type.Float or Variant.Type.Int ? value.AsDouble() : double.NaN;
        if (!double.IsFinite(milliseconds) || milliseconds is < 0 or > 60000)
            throw new InvalidOperationException($"[enemies] {key} must be within 0..60000 milliseconds.");
        return (int)SimulationTiming.MillisecondsToTicks(milliseconds);
    }

    private static long WeaponDelay(string key)
    {
        var milliseconds = GetConfigValue("weapons", key).AsDouble();
        if (!double.IsFinite(milliseconds) || milliseconds < 1 || milliseconds > 86400000)
            throw new InvalidOperationException($"[weapons] {key} must be within 1..86400000 milliseconds.");
        return SimulationTiming.MillisecondsToTicks(milliseconds);
    }

    internal static float ReadMinCrosshairRangeFraction()
    {
        using var value = GetConfigValue(RangeSettings.ConfigSection, "min_crosshair_range_fraction");
        var fraction = value.VariantType is Variant.Type.Float or Variant.Type.Int ? value.AsDouble() : double.NaN;
        if (!double.IsFinite(fraction) || fraction is < 0 or > 1)
            throw new InvalidOperationException("[ranges] min_crosshair_range_fraction must be within 0..1.");
        return (float)fraction;
    }

    private static double AsteroidNumber(string key, double minimum, double maximum)
    {
        var value = GetConfigValue("asteroids", key).AsDouble();
        if (!double.IsFinite(value) || value < minimum || value > maximum)
            throw new InvalidOperationException($"[asteroids] {key} must be within {minimum}..{maximum}.");
        return value;
    }

    private static int AsteroidInteger(string key, int minimum, int maximum)
    {
        var value = AsteroidNumber(key, minimum, maximum);
        if (value != Math.Truncate(value)) throw new InvalidOperationException($"[asteroids] {key} must be an integer.");
        return (int)value;
    }

    private static Variant GetConfigValue(string section, string key)
    {
        return ConfigLoader.Instance.GetValue(section, key);
    }
}

