using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using Godot;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.FileLoadingSystem;
using sMPGWM.Scripts.GameConfigSystem;

namespace sMPGWM.Scripts.UniverseSystem;

public sealed class UniversePreset
{
    public const string DefaultPath = "res://assets/game_data/entities/worlds/celestial_definitions.yml";
    public const int FormatVersion = 2;
    public const int MaximumBodies = 4096;
    public string Name { get; private init; } = "";
    public string Size { get; internal set; } = "";
    public long Seed { get; private init; }
    public string LayoutSeed { get; private init; } = "";
    public string Identity { get; private init; } = "";
    public string Layout { get; private init; } = "";
    public double Margin { get; private init; }
    public int[][] Systems { get; private init; } = Array.Empty<int[]>();
    public int[] Planets { get; private init; } = Array.Empty<int>();
    public int[] Sizes { get; private init; } = Array.Empty<int>();
    public int[][] Moons { get; private init; } = Array.Empty<int[]>();
    public UniverseCelestialDefinition[] Celestials { get; private init; } = Array.Empty<UniverseCelestialDefinition>();
    public string[] RequiredPlanetGameTypes { get; private init; } = Array.Empty<string>();
    public CelestialResourceCatalogue Resources { get; internal set; } = CelestialResourceCatalogue.Empty;

    public static UniversePreset LoadDefault()
    {
        var preset = UniverseSizeCatalog.Parse(FileAccess.GetFileAsString(UniverseSizeCatalog.DefaultPath),
            FileAccess.GetFileAsString(DefaultPath), GameConfig.UniverseSize);
        preset.Resources = CelestialResourceCatalogue.LoadDefault(preset.Celestials);
        return preset;
    }

    public static UniversePreset Parse(string text)
    {
        var parsed = YamlParser.ParseToken(text, DefaultPath);
        if (!parsed.IsSuccess || parsed.Value is not JObject document)
            throw new ArgumentException("Invalid universe preset: " + parsed.Error);
        RequireKeys(document, "Version", "CelestialVersion", "Name", "Seed", "Layout", "Margin", "Systems", "Planets", "Sizes", "Moons", "Celestials", "RequiredPlanets");
        if (Integer(document, "Version") != FormatVersion) throw new ArgumentException("Unsupported universe preset version.");
        if (document["CelestialVersion"]?.Type != JTokenType.String) throw new ArgumentException("Expected celestial version string.");
        var name = String(document, "Name");
        var seed = document["Seed"];
        if (seed?.Type != JTokenType.Integer || (long)seed <= -9007199254740992L || (long)seed >= 9007199254740992L)
            throw new ArgumentException("Universe seed must be a safe integer.");
        var layout = String(document, "Layout");
        if (layout is not ("disk" or "gaussian" or "spiral" or "ring")) throw new ArgumentException("Unknown universe layout.");
        var margin = Number(document, "Margin", 0, 100000);
        var systems = Ranges(document["Systems"], 100);
        var minSystems = 0;
        var maxSystems = 0;
        foreach (var range in systems) { minSystems += range[0]; maxSystems += range[1]; }
        if (minSystems < 1 || maxSystems > 100) throw new ArgumentException("Universe requires 1..100 systems.");
        var planets = Range(document["Planets"], 30);
        if (planets[0] < 1) throw new ArgumentException("A universe requires planets for its spawn anchor.");
        var sizes = SizeList(document["Sizes"]);
        for (var systemSize = 0; systemSize < systems.Length; systemSize++)
        {
            if (systems[systemSize][1] == 0) continue;
            var hasNormalSize = false;
            foreach (var size in sizes)
                if (size <= systemSize) { hasNormalSize = true; break; }
            if (!hasNormalSize)
                throw new ArgumentException("Each system requires an allowed planet size no larger than its sun.");
        }
        var moons = Ranges(document["Moons"], 10);
        var maxMoons = 0;
        foreach (var size in sizes) maxMoons = Math.Max(maxMoons, moons[size][1]);
        if (maxSystems * (1 + planets[1] * (1 + maxMoons)) > MaximumBodies)
            throw new ArgumentException("Universe count ranges exceed the supported body budget.");
        if (document["Celestials"] is not JArray rows || rows.Count == 0 || rows.Count > 256)
            throw new ArgumentException("Expected 1..256 celestial definitions.");
        var celestials = new UniverseCelestialDefinition[rows.Count];
        var ids = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < celestials.Length; i++)
        {
            if (rows[i] is not JObject row) throw new ArgumentException("Expected an celestial object.");
            RequireKeys(row, "Id", "Name", "GameType", "SupportsSpaceStation", "SceneType", "Scene", "Dither", "SourceResolution", "Layers", "PaletteGroups", "Colors", "Roles", "Sizes", "Weight");
            var id = String(row, "Id");
            if (!IsIdentifier(id) || !ids.Add(id)) throw new ArgumentException("Celestial IDs must be unique lowercase identifiers containing letters, digits, or underscores.");
            var gameType = String(row, "GameType");
            if (!IsIdentifier(gameType)) throw new ArgumentException("Game types must be lowercase identifiers.");
            if (row["SupportsSpaceStation"]?.Type != JTokenType.Boolean)
                throw new ArgumentException("Expected boolean SupportsSpaceStation setting.");
            var scene = String(row, "Scene");
            if (!scene.StartsWith("res://assets/world/celestial/PixelPlanets/Planets/", StringComparison.Ordinal) ||
                !scene.EndsWith(".tscn", StringComparison.Ordinal) || scene.Contains("..", StringComparison.Ordinal))
                throw new ArgumentException("Celestial scene must reference a bundled celestial scene.");
            if (row["Dither"]?.Type != JTokenType.Boolean) throw new ArgumentException("Expected boolean dither setting.");
            var sourceResolution = Integer(row, "SourceResolution");
            if (sourceResolution is < 16 or > 8192) throw new ArgumentException("Invalid source resolution.");
            if (row["Layers"] is not JObject layerObject || layerObject.Count == 0) throw new ArgumentException("Celestial layers are required.");
            var layers = new Dictionary<string, bool>(StringComparer.Ordinal);
            foreach (var layer in layerObject.Properties())
            {
                if (layer.Value.Type != JTokenType.Boolean) throw new ArgumentException("Expected a boolean layer setting.");
                layers.Add(layer.Name, (bool)layer.Value);
            }
            var colors = Strings(row["Colors"]);
            foreach (var color in colors)
            {
                if (color.Length != 9 || color[0] != '#') throw new ArgumentException("Expected RGBA hex colors.");
                try { _ = Convert.FromHexString(color[1..]); }
                catch (FormatException error) { throw new ArgumentException("Invalid celestial color.", error); }
            }
            if (row["PaletteGroups"] is not JArray groups) throw new ArgumentException("Celestial palette groups are required.");
            var palette = new UniversePaletteGroup[groups.Count];
            for (var g = 0; g < palette.Length; g++)
            {
                if (groups[g] is not JObject group) throw new ArgumentException("Expected palette group object.");
                RequireKeys(group, "Node", "Uniform", "Offset", "Count");
                var offset = Integer(group, "Offset");
                var count = Integer(group, "Count");
                if (offset < 0 || count < 1 || count > colors.Length || offset > colors.Length - count)
                    throw new ArgumentException("Palette group exceeds color bounds.");
                palette[g] = new UniversePaletteGroup(String(group, "Node"), String(group, "Uniform"), offset, count);
            }
            if (String(row, "SceneType") == "star" &&
                (layers.Count != 1 || !layers.TryGetValue("Star", out var visible) || !visible ||
                 colors.Length != 4 || palette.Length != 1 || palette[0].Node != "Star" ||
                 palette[0].Offset != 0 || palette[0].Count != 4 || palette[0].Uniform != "colors"))
                throw new ArgumentException("Stars require one visible surface and four surface colors.");
            var rolesText = Strings(row["Roles"]);
            var roles = new UniverseBodyRole[rolesText.Length];
            for (var r = 0; r < roles.Length; r++) roles[r] = rolesText[r] switch
            {
                "suns" => UniverseBodyRole.Sun, "planets" => UniverseBodyRole.Planet, "moons" => UniverseBodyRole.Moon,
                _ => throw new ArgumentException("Unknown celestial role.")
            };
            celestials[i] = new UniverseCelestialDefinition(id, String(row, "SceneType"), scene, (bool)row["Dither"]!, sourceResolution,
                layers, palette, colors, roles, SizeList(row["Sizes"], allowEmpty: true), Number(row, "Weight", double.Epsilon, 1000000))
                { Name = String(row, "Name"), GameType = gameType, SupportsSpaceStation = (bool)row["SupportsSpaceStation"]! };
        }
        Array.Sort(celestials, (a, b) => string.CompareOrdinal(a.Id, b.Id));
        var requiredPlanets = new[] { "", "", "" };
        if (document["RequiredPlanets"] is not JObject requirements)
            throw new ArgumentException("Expected required planets by system size.");
        foreach (var requirement in requirements.Properties())
        {
            var systemSize = requirement.Name switch
            {
                "small" => 0, "medium" => 1, "large" => 2,
                _ => throw new ArgumentException("Unknown required planet system size.")
            };
            if (systems[systemSize][0] == 0)
                throw new ArgumentException("A required planet needs a guaranteed system of its size.");
            var id = String(requirements, requirement.Name);
            var eligible = false;
            foreach (var celestial in celestials)
            {
                if (celestial.GameType != id || Array.IndexOf(celestial.Roles, UniverseBodyRole.Planet) < 0) continue;
                foreach (var size in sizes)
                    if (size <= systemSize && Array.IndexOf(celestial.Sizes, size) >= 0) { eligible = true; break; }
            }
            if (!eligible)
                throw new ArgumentException("Required planet game type needs an eligible planet no larger than its system's sun.");
            requiredPlanets[systemSize] = id;
        }
        var canonical = Canonical(document);
        var layoutDefinition = (JObject)canonical.DeepClone();
        // Catalogue metadata and station eligibility affect compatibility, not celestial generation.
        layoutDefinition.Remove("CelestialVersion");
        foreach (JObject celestial in (JArray)layoutDefinition["Celestials"]!)
        {
            celestial.Remove("Name");
            celestial.Remove("SupportsSpaceStation");
        }
        var layoutSeed = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(layoutDefinition.ToString(Formatting.None)))).ToLowerInvariant();
        var identity = new JArray("universe-generator-v6", canonical);
        return new UniversePreset
        {
            Name = name, Seed = (long)seed, LayoutSeed = layoutSeed, Layout = layout, Margin = margin,
            RequiredPlanetGameTypes = requiredPlanets,
            Systems = systems, Planets = planets, Sizes = sizes, Moons = moons, Celestials = celestials,
            Identity = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity.ToString(Formatting.None)))).ToLowerInvariant()
        };
    }

    private static JToken Canonical(JToken token)
    {
        if (token is JObject obj)
        {
            var names = new List<string>();
            foreach (var p in obj.Properties()) names.Add(p.Name);
            names.Sort(StringComparer.Ordinal);
            var result = new JObject();
            foreach (var name in names) result.Add(name, Canonical(obj[name]!));
            return result;
        }
        if (token is JArray array)
        {
            var result = new JArray();
            foreach (var item in array) result.Add(Canonical(item));
            return result;
        }
        return token.DeepClone();
    }

    private static void RequireKeys(JObject value, params string[] names)
    {
        if (value.Count != names.Length) throw new ArgumentException("Unexpected or missing universe preset fields.");
        foreach (var name in names) if (!value.ContainsKey(name)) throw new ArgumentException("Missing universe field: " + name);
    }

    private static int[][] Ranges(JToken? value, int maximum)
    {
        if (value is not JObject obj) throw new ArgumentException("Expected size ranges.");
        RequireKeys(obj, "small", "medium", "large");
        return new[] { Range(obj["small"], maximum), Range(obj["medium"], maximum), Range(obj["large"], maximum) };
    }

    private static int[] Range(JToken? token, int maximum)
    {
        if (token is not JArray array || array.Count != 2 || array[0].Type != JTokenType.Integer || array[1].Type != JTokenType.Integer ||
            (long)array[0] < 0 || (long)array[1] > maximum || (long)array[0] > (long)array[1]) throw new ArgumentException("Invalid generation count range.");
        return new[] { (int)array[0], (int)array[1] };
    }

    private static int[] SizeList(JToken? token, bool allowEmpty = false)
    {
        var names = Strings(token, allowEmpty);
        var result = new int[names.Length];
        var used = new HashSet<int>();
        for (var i = 0; i < names.Length; i++)
        {
            result[i] = names[i] switch { "small" => 0, "medium" => 1, "large" => 2, _ => throw new ArgumentException("Unknown size.") };
            if (!used.Add(result[i])) throw new ArgumentException("Duplicate size.");
        }
        Array.Sort(result);
        return result;
    }

    private static string[] Strings(JToken? token, bool allowEmpty = false)
    {
        if (token is not JArray values || (!allowEmpty && values.Count == 0)) throw new ArgumentException("Expected a string array.");
        var result = new string[values.Count];
        for (var i = 0; i < result.Length; i++)
        {
            if (values[i].Type != JTokenType.String || string.IsNullOrWhiteSpace((string?)values[i])) throw new ArgumentException("Expected nonempty strings.");
            result[i] = (string)values[i]!;
        }
        return result;
    }

    private static string String(JObject value, string key) => value[key]?.Type == JTokenType.String && !string.IsNullOrWhiteSpace((string?)value[key])
        ? (string)value[key]! : throw new ArgumentException("Expected string: " + key);
    private static int Integer(JObject value, string key) => value[key]?.Type == JTokenType.Integer && (long)value[key]! >= int.MinValue && (long)value[key]! <= int.MaxValue
        ? (int)value[key]! : throw new ArgumentException("Expected integer: " + key);
    private static double Number(JObject value, string key, double minimum, double maximum)
    {
        if (value[key]?.Type is not (JTokenType.Integer or JTokenType.Float)) throw new ArgumentException("Expected number: " + key);
        var result = (double)value[key]!;
        if (!double.IsFinite(result) || result < minimum || result > maximum) throw new ArgumentException("Number out of range: " + key);
        return result;
    }
    private static bool IsIdentifier(string id)
    {
        if (id.Length == 0) return false;
        foreach (var character in id)
            if (character is not (>= 'a' and <= 'z') and not (>= '0' and <= '9') and not '_')
                return false;
        return true;
    }

}
