using System;
using System.Globalization;
using Godot;
using sMPGWM.Scripts.GameFlowSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.InputSystem;
using Logger = sMPGWM.Scripts.LoggingSystem.Logger;

namespace sMPGWM.Scripts.GameConfigSystem;

public static class GameConfig
{
    public static string LogLevelValue { get; private set; } = string.Empty;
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
    /// <summary>Normalized celestial projection ratio; the host config supplies a percentage (40 becomes 0.40).</summary>
    public static float CelestialParallaxFactor { get; private set; } = 0.60f;
    public static string UniverseSize { get; private set; } = "small";
    public static bool ReloadConfigOnStart { get; private set; }
    public static bool UseDevSpawningFixture { get; private set; }
    public static bool UseDevResourceFixture { get; private set; }
    public static ulong? DevResourceFixtureSeed { get; private set; }
    public static bool UseDevLoadout { get; private set; }
    public static bool UseDevMapReveal { get; private set; }
    public static bool Development { get; private set; }
    public static string GameDataChecksum => GameplayDefinitions.Checksum;
    public static string ConfigDataChecksum { get; private set; } = string.Empty;
    
    public static double RotationMassFactor { get; private set; }
    public static double FrictionMassFactor { get; private set; }
    
    public static void Load()
    {
        Logger.Info("Loading game config values.");
        try
        {
            LobbyName = GetConfigValue("general", "lobby_name").AsString();
            LobbyMode = GetConfigValue("general", "lobby_mode").AsString();
            Port = GetConfigValue("general", "port").AsInt32();
            LogLevelValue = GetConfigValue("general", "log_level_value").AsString();
            Version = GetConfigValue("general", "version").AsString();
            ConnectionTimeout = GetConfigValue("general", "connection_timeout").AsInt32();
            RespawnInterval = GetConfigValue("general", "respawn_interval").AsDouble();
            if (!double.IsFinite(RespawnInterval) || RespawnInterval <= 0 || RespawnInterval > 86400000)
                throw new InvalidOperationException("respawn_interval must be greater than 0 and at most 86400000 milliseconds.");
            CelestialParallaxFactor = ParseCelestialParallaxPercent(GetConfigValue("universe", "celestial_parallax_factor").AsDouble());
            UniverseSize = ParseUniverseSize(GetConfigValue("universe", "size").AsString());
            RunSteamEx = GetConfigValue("general", "run_steam_ex").AsBool();
            ServerIpAddress = GetConfigValue("general", "server_ip_address").AsString();
            ReloadConfigOnStart = GetConfigValue("config", "reload_config_on_start").AsBool();
            UseDevLoadout = GetConfigValue("general", "use_dev_loadout").AsBool();
            UseDevMapReveal = GetConfigValue("general", "use_dev_map_reveal").AsBool();
            UseDevSpawningFixture = GetConfigValue("general", "use_dev_spawning_fixture").AsBool();
            UseDevResourceFixture = GetConfigValue("general", "use_dev_resource_fixture").AsBool();
            var resourceSeed = GetConfigValue("general", "dev_resource_fixture_seed").AsString();
            if (resourceSeed.Length == 0) DevResourceFixtureSeed = null;
            else if (ulong.TryParse(resourceSeed, NumberStyles.None, CultureInfo.InvariantCulture, out var parsedSeed))
                DevResourceFixtureSeed = parsedSeed;
            else throw new InvalidOperationException("dev_resource_fixture_seed must be empty or an unsigned 64-bit decimal integer string.");
            Development = GetConfigValue("general", "development").AsBool();
            LobbyGameId = GetConfigValue("general", "lobby_game_id").AsString();
            MaxPlayers = GetConfigValue("general", "max_players").AsInt32();
            RotationMassFactor = GetConfigValue("general", "rotation_mass_factor").AsDouble();
            FrictionMassFactor = GetConfigValue("general", "friction_mass_factor").AsDouble();
            KeyBindingSettings.LoadConfiguration(
                ConfigLoader.Instance.GetDefaultValue(KeyBindingSettings.ConfigSection, KeyBindingSettings.ConfigKey),
                GetConfigValue(KeyBindingSettings.ConfigSection, KeyBindingSettings.ConfigKey),
                ConfigLoader.Instance.GetValueSource(KeyBindingSettings.ConfigSection, KeyBindingSettings.ConfigKey));
            ConfigDataChecksum = ChecksumGenerator.Compute(ConfigLoader.Instance.CaptureValues());
            Logger.Info("Successfully loaded config values.");
        }
        catch (Exception ex)
        {
            GameFlowManager.Instance.QuitWithOsError($"Error while loading configuration values: {ex.Message}");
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

    private static Variant GetConfigValue(string section, string key)
    {
        return ConfigLoader.Instance.GetValue(section, key);
    }
}

