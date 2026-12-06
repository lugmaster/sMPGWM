using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Text;
using Godot;
using sMPGWM.Scripts.FileLoadingSystem;
using sMPGWM.Scripts.GameConfigSystem;
using sMPGWM.Scripts.GameFlowSystem;
using sMPGWM.Scripts.UtilitySystem.UiComponents;
using GodotAdvancedLogger.addons.godot_advanced_logger.core;

namespace sMPGWM.Scripts.GameplayDataSystem;

public static class GameplayDefinitions
{
    private static readonly ContextLogger Log = new(nameof(GameplayDefinitions));
    private sealed record PreparedData(GameplayCatalogues Catalogues, string Checksum,
        IReadOnlyDictionary<string, string> Inputs);

    private static PreparedData? Data;
    public static GameplayCatalogues Current => Data?.Catalogues ??
        throw new InvalidOperationException("Definitions have not been initialized. Complete definition startup before accessing them.");
    public static IReadOnlyList<string> PreparedCatalogues { get; private set; } = Array.Empty<string>();
    internal static string Checksum => Data?.Checksum ?? string.Empty;

    public static void Initialize()
    {
        if (Data != null) return;
        if (string.IsNullOrEmpty(GameConfig.ConfigDataChecksum))
            throw new InvalidOperationException("Configuration is not loaded.");
        var inputs = new Dictionary<string, string>(StringComparer.Ordinal);
        var preparedCatalogues = new List<string>();
        var copiedDefaults = 0;
        try
        {
            if (Godot.FileAccess.FileExists("user://config/ships/Ships.yml"))
                throw new InvalidOperationException("Legacy ship definitions found at user://config/ships/Ships.yml. " +
                    "Move custom definitions to user://config/ships/ship_definitions.yml and remove the legacy file before starting.");
            var result = GameplayCatalogueLoader.TryLoad(source =>
            {
                var document = FileLoader.LoadYaml(source.UserPath, source.DefaultPath, source.SchemaPath, inputs, out var copiedDefault);
                if (copiedDefault) copiedDefaults++;
                preparedCatalogues.Add(System.Text.RegularExpressions.Regex.Replace(source.RootKey, "(?<=[a-z])(?=[A-Z])", " "));
                return document;
            }, IconReferences.Get,
                path => ResourceLoader.Load<Texture2D>(path) is { } texture &&
                    texture.GetWidth() > 0 && texture.GetHeight() > 0);
            if (!result.IsSuccess) throw new InvalidOperationException(result.Error!.ToDisplayString());
            var catalogues = result.Value!;
            inputs.Add("GameplayProtocol", "16:station-transactions");
            var checksum = ChecksumGenerator.Compute(inputs);
            foreach (var diagnostic in catalogues.SupportDiagnostics) Log.Warning(diagnostic);
            if (Log.IsEnabled(LogLevel.Debug))
                Log.Debug($"Gameplay definitions ready: catalogues={preparedCatalogues.Count}, copiedDefaults={copiedDefaults}, " +
                    $"reused={preparedCatalogues.Count - copiedDefaults}, compatibilityInputs={inputs.Count}.");
#if DEBUG
            if (Log.IsEnabled(LogLevel.Trace))
            {
                var report = new StringBuilder();
                report.Append("Compatibility hashes: development=").Append(GameConfig.Development)
                    .Append(", config=").Append(GameConfig.ConfigDataChecksum).Append(", data=").Append(checksum);
                foreach (var input in inputs)
                    report.Append('\n').Append(input.Key).Append('=').Append(ChecksumGenerator.Hash(input.Value));
                Log.Trace(report.ToString());
            }
#endif
            PreparedCatalogues = preparedCatalogues.AsReadOnly();
            Data = new PreparedData(catalogues, checksum, new ReadOnlyDictionary<string, string>(inputs));
        }
        catch (ArgumentException error)
        {
            throw new InvalidOperationException(new DataLoadError("Invalid gameplay definitions", error.Message,
                Exception: error).ToDisplayString(), error);
        }
    }
}
