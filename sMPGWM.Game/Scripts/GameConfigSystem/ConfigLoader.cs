using System;
using Godot;
using sMPGWM.Scripts.FileLoadingSystem;
using sMPGWM.Scripts.GameFlowSystem;
using sMPGWM.Scripts.InputSystem;
using sMPGWM.Scripts.UtilitySystem;
using Logger = sMPGWM.Scripts.LoggingSystem.Logger;

namespace sMPGWM.Scripts.GameConfigSystem;

public partial class ConfigLoader : AbstractSingleton<ConfigLoader>
{
    private const string ConfigSection = "config";
    private const string ReloadConfigOnStartKey = "reload_config_on_start";

    private readonly ConfigFile _userConfig = new();
    private readonly ConfigFile _defaultConfig = new();

    protected override void OnReady()
    {
        var (error, source) = Load();
        if (error != Error.Ok)
        {
            var message = $"Failed to load config on startup: {error}";
            Logger.Error(message);
            GameFlowManager.Instance.QuitWithOsError(message);
            return;
        }

        Logger.Info($"Config startup load completed from {source}.");
        GameConfig.Load();
    }

    public (Error error, ConfigSource source) Load()
    {
        Logger.Info("Loading config files...");
        
        // Load default config
        if (!FileAccess.FileExists(FilePaths.SystemConfigPath))
        {
            Logger.Error($"Default config missing at {FilePaths.SystemConfigPath}");
            return (Error.CantOpen, ConfigSource.None);
        }
        
        var defaultError = _defaultConfig.Load(FilePaths.SystemConfigPath);
        if (defaultError != Error.Ok)
        {
            Logger.Error($"Failed to load default config: {defaultError}");
            return (defaultError, ConfigSource.None);
        }
        
        Logger.Info("Default config loaded.");
        
        // Check for reload_config_on_start
        var reloadOnStart = false;
        if (_defaultConfig.HasSectionKey(ConfigSection, ReloadConfigOnStartKey))
        {
            reloadOnStart = _defaultConfig.GetValue(ConfigSection, ReloadConfigOnStartKey).AsBool();
        }
        
        if (reloadOnStart)
        {
            Logger.Info("reload_config_on_start = true - resetting user config to default.");
            return CopyDefaultToUserConfig();
        }
        
        // If user config doesn't exist, copy from default
        if (!AtomicTextFile.Exists(ProjectSettings.GlobalizePath(FilePaths.UserConfigPath)))
        {
            Logger.Info("User config not found. Copying default to user://");
            return CopyDefaultToUserConfig();
        }
        
        // Load user config
        var userError = LoadUserConfig();
        if (userError != Error.Ok)
        {
            Logger.Error($"Failed to load user config: {userError}");
            return (userError, ConfigSource.None);
        }
        
        ValidateUserKeys();
        
        Logger.Info("User config loaded successfully.");
        return (Error.Ok, ConfigSource.User);
    }

    private (Error, ConfigSource) CopyDefaultToUserConfig()
    {
        try
        {
            DirAccess.MakeDirRecursiveAbsolute(FilePaths.UserConfigDirectory);
            
            using var defaultFile = FileAccess.Open(FilePaths.SystemConfigPath, FileAccess.ModeFlags.Read);
            AtomicTextFile.WriteAllText(ProjectSettings.GlobalizePath(FilePaths.UserConfigPath), defaultFile.GetAsText());
            
            var loaded = LoadUserConfig();
            if (loaded != Error.Ok)
            {
                Logger.Error($"Failed to load copied user config: {loaded}");
                return (loaded, ConfigSource.CopiedDefaultToUser);
            }
            
            Logger.Info("Copied and loaded default config into user://");
            return (Error.Ok, ConfigSource.CopiedDefaultToUser);
        }
        catch (Exception e)
        {
            Logger.Error($"Error copying default config: {e.Message}");
            return (Error.CantOpen, ConfigSource.None);
        }
    }

    private Error LoadUserConfig()
    {
        try
        {
            var content = AtomicTextFile.ReadAllText(ProjectSettings.GlobalizePath(FilePaths.UserConfigPath));
            _userConfig.Clear();
            return _userConfig.Parse(content);
        }
        catch (Exception error) when (error is System.IO.IOException or UnauthorizedAccessException)
        {
            Logger.Error($"Failed to read {FilePaths.UserConfigPath}: {error.Message}");
            return Error.CantOpen;
        }
    }

    internal System.Collections.Generic.Dictionary<string, string> CaptureValues()
    {
        var values = new System.Collections.Generic.Dictionary<string, string>();
        foreach (var config in new[] { _defaultConfig, _userConfig })
            foreach (var section in config.GetSections())
            {
                // Local controls do not affect multiplayer compatibility.
                if (section == KeyBindingSettings.ConfigSection) continue;
                foreach (var key in config.GetSectionKeys(section))
                {
                    // The host synchronizes generated records; its seed override is a local preference.
                    if (section == "general" && key == "dev_resource_fixture_seed") continue;
                    // The host supplies the session's celestial projection in the universe manifest.
                    if (section == "universe" && key == "celestial_parallax_factor") continue;
                    var value = GetValue(section, key);
                    values[$"{section.Length}:{section}{key}"] = $"{value.VariantType}:{GD.VarToStr(value)}";
                }
            }
        return values;
    }

    public Variant GetValue(string section, string key)
    {
        if (_userConfig.HasSectionKey(section, key))
        {
            return _userConfig.GetValue(section, key);
        }
        
        if (_defaultConfig.HasSectionKey(section, key))
        {
            Logger.Warning($"[WARNING] Missing key in user config: [{section}] {key} - using default value.");
            return _defaultConfig.GetValue(section, key);
        }
        
        GameFlowManager.Instance.QuitWithOsError($"Missing required configuration key: [{section}] {key} (not in user:// or res://)");
        throw new Exception($"Missing required configuration key: [{section}] {key}");
    }

    public Variant GetDefaultValue(string section, string key)
    {
        if (!_defaultConfig.HasSectionKey(section, key))
            throw new InvalidOperationException($"{FilePaths.SystemConfigPath}: missing required configuration key [{section}] {key}.");
        return _defaultConfig.GetValue(section, key);
    }

    public string GetValueSource(string section, string key)
    {
        return _userConfig.HasSectionKey(section, key) ? FilePaths.UserConfigPath : FilePaths.SystemConfigPath;
    }

    public void SetValue(string section, string key, Variant value)
    {
        _userConfig.SetValue(section, key, value);
    }

    public void Save()
    {
        TrySave();
    }

    public Error SaveValue(string section, string key, Variant value)
    {
        var existed = _userConfig.HasSectionKey(section, key);
        var previous = existed ? _userConfig.GetValue(section, key) : default;
        _userConfig.SetValue(section, key, value);
        var error = TrySave();
        if (error != Error.Ok)
        {
            if (existed) _userConfig.SetValue(section, key, previous);
            else _userConfig.EraseSectionKey(section, key);
        }
        return error;
    }

    public Error TrySave()
    {
        try
        {
            AtomicTextFile.WriteAllText(ProjectSettings.GlobalizePath(FilePaths.UserConfigPath), _userConfig.EncodeToText());
            Logger.Info($"Config saved to {FilePaths.UserConfigPath}");
            return Error.Ok;
        }
        catch (Exception error) when (error is System.IO.IOException or UnauthorizedAccessException)
        {
            Logger.Error($"Failed to save config to {FilePaths.UserConfigPath}: {error.Message}");
            return Error.FileCantWrite;
        }
    }

    private void ValidateUserKeys()
    {
        foreach (var section in _userConfig.GetSections())
        {
            foreach (var key in _userConfig.GetSectionKeys(section))
            {
                if (!_defaultConfig.HasSectionKey(section, key))
                {
                    Logger.Warning(
                        $"[WARNING] Unknown key in user config: [{section}] {key} - not present in default config.");
                }
            }
        }
    }
}
