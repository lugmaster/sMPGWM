using System;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.FileLoadingSystem;

namespace sMPGWM.Scripts.UniverseSystem;

public static class UniverseSizeCatalog
{
    public const string DefaultPath = "res://assets/game_data/world/universe.yml";
    private static readonly string[] SizeNames = ["small", "medium", "large"];

    public static UniversePreset Parse(string universeText, string celestialText, string size)
        => Read(universeText, celestialText, size, out _);

    public static UniversePreset LoadSelection(long seed, string size, string layout)
    {
        var document = ParseObject(Godot.FileAccess.GetFileAsString(DefaultPath), DefaultPath);
        document["seed"] = seed;
        document["layout"] = layout;
        var preset = Parse(document.ToString(Formatting.None),
            Godot.FileAccess.GetFileAsString(UniversePreset.DefaultPath), size);
        preset.Resources = CelestialResourceCatalogue.LoadDefault(preset.Celestials);
        return preset;
    }

    // TEST-SUPPORT: UNIVERSE-CATALOG-COMPOSITION-001
    // Tests: sMPGWM.Tests.UniverseSystem.UniverseGenerationTests
    // Tests: sMPGWM.Tests.UniverseSystem.ProjectedCelestialIndexTests
    // Tests: sMPGWM.Tests.UniverseSystem.CelestialOverlapTests
    // Tests: sMPGWM.Tests.UniverseSystem.UniverseScaleExplorationTests
    // Tests: sMPGWM.Tests.UniverseSystem.UniverseCameraBorderExplorationTests
    // Tests: sMPGWM.Tests.UniverseSystem.ProposedUniverseSizeTests
    public static string ComposePresetDocument(string universeText, string celestialText, string size)
    {
        Read(universeText, celestialText, size, out var document);
        return document;
    }

    private static UniversePreset Read(string universeText, string celestialText, string size, out string selectedDocument)
    {
        if (size is not ("small" or "medium" or "large"))
            throw new ArgumentException("Universe size must be small, medium, or large.", nameof(size));
        var universe = ParseObject(universeText, DefaultPath);
        var celestials = ParseObject(celestialText, UniversePreset.DefaultPath);
        RequireKeys(universe, "version", "seed", "layout", "margin", "planets", "required_planets", "sizes");
        RequireKeys(celestials, "version", "celestials");
        RequireVersion(universe, "universe.yml");
        if (universe["sizes"] is not JObject profiles)
            throw new ArgumentException("Universe sizes must contain small, medium, and large profiles.");
        RequireKeys(profiles, SizeNames);
        UniversePreset? selected = null;
        selectedDocument = string.Empty;
        foreach (var name in SizeNames)
        {
            if (profiles[name] is not JObject profile)
                throw new ArgumentException("Invalid universe size profile: " + name);
            RequireKeys(profile, "name", "systems", "allowed_planet_sizes", "moons");
            var document = new JObject
            {
                ["version"] = UniversePreset.FormatVersion,
                ["celestial_version"] = celestials["version"]!.DeepClone(),
                ["name"] = profile["name"]!.DeepClone(),
                ["seed"] = universe["seed"]!.DeepClone(),
                ["layout"] = universe["layout"]!.DeepClone(),
                ["margin"] = universe["margin"]!.DeepClone(),
                ["systems"] = profile["systems"]!.DeepClone(),
                ["required_planets"] = universe["required_planets"]!.DeepClone(),
                ["planets"] = universe["planets"]!.DeepClone(),
                ["sizes"] = profile["allowed_planet_sizes"]!.DeepClone(),
                ["moons"] = profile["moons"]!.DeepClone(),
                ["celestials"] = celestials["celestials"]!.DeepClone()
            };
            var text = document.ToString(Formatting.None);
            UniversePreset preset;
            try { preset = UniversePreset.Parse(text); }
            catch (ArgumentException error)
            {
                throw new ArgumentException("Invalid universe size profile " + name + ": " + error.Message, error);
            }
            if (name != size) continue;
            preset.Size = name;
            selected = preset;
            selectedDocument = text;
        }
        return selected!;
    }

    private static JObject ParseObject(string text, string source)
    {
        var parsed = YamlParser.ParseToken(text, source);
        if (!parsed.IsSuccess || parsed.Value is not JObject document)
            throw new ArgumentException("Invalid universe data in " + source + ": " + parsed.Error);
        return document;
    }

    private static void RequireVersion(JObject document, string source)
    {
        if (document["version"]?.Type != JTokenType.Integer || (long)document["version"]! != 1)
            throw new ArgumentException("Unsupported " + source + " version.");
    }

    private static void RequireKeys(JObject document, params string[] keys)
    {
        if (document.Count != keys.Length)
            throw new ArgumentException("Unexpected or missing universe catalog fields.");
        foreach (var key in keys)
            if (!document.ContainsKey(key)) throw new ArgumentException("Missing universe catalog field: " + key);
    }
}
