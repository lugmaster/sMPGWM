using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.FileLoadingSystem;

namespace sMPGWM.Scripts.UniverseSystem;

public sealed class CelestialResourceCatalogue
{
    public const string DefaultPath = "res://assets/game_data/entities/worlds/celestial_resources.yml";
    public const string SchemaPath = "res://assets/game_data/schemas/worlds/celestial_resources.schema.yml";
    public const string UserPath = "user://config/worlds/celestial_resources.yml";
    public static CelestialResourceCatalogue Empty { get; } = new(new(StringComparer.Ordinal), new(StringComparer.Ordinal));
    private readonly Dictionary<string, IReadOnlyList<string>> _resources;
    private readonly Dictionary<string, string> _names;
    public string Identity { get; }

    private CelestialResourceCatalogue(Dictionary<string, IReadOnlyList<string>> resources, Dictionary<string, string> names)
    {
        _resources = resources;
        _names = names;
        var ids = new string[resources.Count];
        resources.Keys.CopyTo(ids, 0);
        Array.Sort(ids, StringComparer.Ordinal);
        var canonical = new JArray();
        foreach (var id in ids)
        {
            var entries = resources[id];
            if (entries.Count == 0) continue;
            var row = new JArray(id);
            foreach (var resource in entries) row.Add(resource);
            canonical.Add(row);
        }
        Identity = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical.ToString(Formatting.None)))).ToLowerInvariant();
    }

    public IReadOnlyList<string> GetResources(string gameType) =>
        _resources.TryGetValue(gameType, out var resources) ? resources : Array.Empty<string>();

    public string ResourceDisplayName(string resourceId) => _names.TryGetValue(resourceId, out var name) ? name : resourceId;

    public static CelestialResourceCatalogue LoadDefault(IReadOnlyList<UniverseCelestialDefinition> celestials)
    {
        var items = FileLoader.LoadYaml("user://config/items/resources.yml", "res://assets/game_data/entities/items/resources.yml",
            "res://assets/game_data/schemas/items/resources.schema.yml");
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (JObject item in (JArray)items["Items"]!)
            names.Add((string)item["Id"]!, (string)item["DisplayName"]!);
        var document = FileLoader.LoadYaml(UserPath, DefaultPath, SchemaPath);
        return Parse(document.ToString(Formatting.None), celestials, names);
    }

    public static CelestialResourceCatalogue Parse(string text, IReadOnlyList<UniverseCelestialDefinition> celestials,
        IReadOnlyDictionary<string, string> resourceNames)
    {
        var parsed = YamlParser.ParseToken(text, DefaultPath);
        if (!parsed.IsSuccess || parsed.Value is not JObject document || document.Count != 3 ||
            (string?)document["SchemaVersion"] != "3.0" ||
            document["Celestials"] is not JArray rows)
            throw new ArgumentException("Expected celestial resource schema version 3.0 and a celestials array.");
        sMPGWM.Scripts.GameplayDataSystem.GameDataVersion.Require(document);
        var known = new HashSet<string>(StringComparer.Ordinal);
        foreach (var celestial in celestials) known.Add(celestial.GameType);
        var resources = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            if (row is not JObject entry || entry.Count != 2 || entry["GameType"]?.Type != JTokenType.String ||
                entry["Resources"] is not JArray resourceRows)
                throw new ArgumentException("Each resource entry requires GameType and a resources array.");
            var id = (string)entry["GameType"]!;
            if (!known.Contains(id)) throw new ArgumentException("Unknown GameType: " + id);
            if (resources.ContainsKey(id)) throw new ArgumentException("Duplicate GameType: " + id);
            var values = new string[resourceRows.Count];
            var unique = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < values.Length; i++)
            {
                if (resourceRows[i].Type != JTokenType.String ||
                    !resourceNames.TryGetValue((string)resourceRows[i]!, out var name))
                    throw new ArgumentException("Unknown resource in GameType: " + id);
                values[i] = (string)resourceRows[i]!;
                if (!unique.Add(values[i])) throw new ArgumentException("Duplicate resource in GameType: " + id);
                names[values[i]] = name;
            }
            Array.Sort(values, StringComparer.Ordinal);
            resources.Add(id, Array.AsReadOnly(values));
        }
        return new CelestialResourceCatalogue(resources, names);
    }
}
