using System;
using Godot;
using sMPGWM.Scripts.AudioSystem;
using sMPGWM.Scripts.FileLoadingSystem;
using sMPGWM.Scripts.GameFlowSystem;
using sMPGWM.Scripts.InputSystem;
using sMPGWM.Scripts.UtilitySystem;
using GodotAdvancedLogger.addons.godot_advanced_logger.core;

namespace sMPGWM.Scripts.GameConfigSystem;

public partial class ConfigLoader : AbstractSingleton<ConfigLoader>
{
    private static readonly ContextLogger Log = new(nameof(ConfigLoader));
    private string _loadFailure = string.Empty;
    private const string ConfigSection = "config";
    private const string ReloadConfigOnStartKey = "reload_config_on_start";

    private readonly ConfigFile _userConfig = new();
    private readonly ConfigFile _defaultConfig = new();

    protected override void OnReady()
    {
        var (error, source) = Load();
        if (error != Error.Ok)
        {
            var message = $"Failed to load config on startup: {error}. {_loadFailure}";
            GameFlowManager.Instance.QuitWithOsError(message);
            return;
        }

        if (Log.IsEnabled(LogLevel.Debug)) Log.Debug($"Config startup load completed from {source}.");
        GameConfig.Load();
    }

    public (Error error, ConfigSource source) Load()
    {
        _loadFailure = string.Empty;
        Log.Debug("Loading config files...");
        
        // Load default config
        if (!FileAccess.FileExists(FilePaths.SystemConfigPath))
        {
            _loadFailure = $"Default config missing at {FilePaths.SystemConfigPath}";
            return (Error.CantOpen, ConfigSource.None);
        }
        
        var defaultError = _defaultConfig.Load(FilePaths.SystemConfigPath);
        if (defaultError != Error.Ok)
        {
            _loadFailure = $"Failed to load {FilePaths.SystemConfigPath}: {defaultError}";
            return (defaultError, ConfigSource.None);
        }
        
        Log.Debug("Default config loaded.");
        
        // Check for reload_config_on_start
        var reloadOnStart = false;
        if (_defaultConfig.HasSectionKey(ConfigSection, ReloadConfigOnStartKey))
        {
            reloadOnStart = _defaultConfig.GetValue(ConfigSection, ReloadConfigOnStartKey).AsBool();
        }
        
        if (reloadOnStart)
        {
            Log.Debug("reload_config_on_start = true - resetting user config to default.");
            return CopyDefaultToUserConfig();
        }
        
        // If user config doesn't exist, copy from default
        if (!AtomicTextFile.Exists(ProjectSettings.GlobalizePath(FilePaths.UserConfigPath)))
        {
            Log.Debug("User config not found. Copying default to user://");
            return CopyDefaultToUserConfig();
        }
        
        // Load user config
        var userError = LoadUserConfig();
        if (userError != Error.Ok)
        {
            if (_loadFailure.Length == 0) _loadFailure = $"Failed to parse {FilePaths.UserConfigPath}: {userError}";
            return (userError, ConfigSource.None);
        }
        
        ValidateUserKeys();
        
        Log.Debug("User config loaded successfully.");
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
                if (_loadFailure.Length == 0) _loadFailure = $"Failed to parse copied config at {FilePaths.UserConfigPath}: {loaded}";
                return (loaded, ConfigSource.CopiedDefaultToUser);
            }
            
            Log.Debug("Copied and loaded default config into user://");
            return (Error.Ok, ConfigSource.CopiedDefaultToUser);
        }
        catch (Exception e)
        {
            _loadFailure = $"Failed to copy default config: {e}";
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
            _loadFailure = $"Failed to read {FilePaths.UserConfigPath}: {error}";
            return Error.CantOpen;
        }
    }

    internal void ApplyLogLevel()
    {
        var value = GetValue("general", "log_level_value");
        var name = value.VariantType == Variant.Type.String ? value.AsString().Trim() : string.Empty;
        if (!Enum.TryParse<LogLevel>(name, true, out var level) || !Enum.IsDefined(level) ||
            !string.Equals(level.ToString(), name, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("[general] log_level_value must be Trace, Debug, Info, Warning, or Error.");

        if (LogManager.Instance == null)
            throw new InvalidOperationException("The logging autoload must initialize before game configuration.");
        LogManager.Instance.MinLogLevel = level;
    }

    internal System.Collections.Generic.Dictionary<string, string> CaptureValues()
    {
        var values = new System.Collections.Generic.Dictionary<string, string>();
        foreach (var config in new[] { _defaultConfig, _userConfig })
            foreach (var section in config.GetSections())
            {
                if (section is KeyBindingSettings.ConfigSection or AudioSettings.ConfigSection or RangeSettings.ConfigSection or "camera") continue;
                foreach (var key in config.GetSectionKeys(section))
                {
                    // The effective gameplay data is checked independently of local override loading.
                    if (section == ConfigSection && key == ReloadConfigOnStartKey) continue;
                    // Verbosity is local diagnostics, not multiplayer gameplay configuration.
                    if (section == "general" && key == "log_level_value") continue;
                    if (section == "shield" && key == "outline_padding_px") continue;
                    // The host synchronizes generated records; its seed override is a local preference.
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
            if (Log.IsEnabled(LogLevel.Debug)) Log.Debug($"Missing key in user config: [{section}] {key} - using default value.");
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
            if (Log.IsEnabled(LogLevel.Debug)) Log.Debug($"Config saved to {FilePaths.UserConfigPath}");
            return Error.Ok;
        }
        catch (Exception error) when (error is System.IO.IOException or UnauthorizedAccessException)
        {
            Log.Error($"Failed to save config to {FilePaths.UserConfigPath}.", error);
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
                    Log.Warning(
                        $"Unknown key in user config: [{section}] {key} - not present in default config.");
                }
            }
        }
    }
}
