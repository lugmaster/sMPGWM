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
    public const string DefaultPath = "res://assets/game_data/worlds/celestial_resources.yml";
    public const string SchemaPath = "res://assets/game_data/worlds/celestial_resources.schema.yml";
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

    public IReadOnlyList<string> GetResources(string celestialId) =>
        _resources.TryGetValue(celestialId, out var resources) ? resources : Array.Empty<string>();

    public string ResourceDisplayName(string resourceId) => _names.TryGetValue(resourceId, out var name) ? name : resourceId;

    public static CelestialResourceCatalogue LoadDefault(IReadOnlyList<UniverseCelestialDefinition> celestials)
    {
        var items = FileLoader.LoadYaml("user://config/items/resources.yml", "res://assets/game_data/items/resources.yml",
            "res://assets/game_data/items/resources.schema.yml");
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
        if (!parsed.IsSuccess || parsed.Value is not JObject document || document.Count != 2 ||
            document["version"]?.Type != JTokenType.Integer || (long)document["version"]! != 1 ||
            document["celestials"] is not JArray rows)
            throw new ArgumentException("Expected celestial resource version 1 and a celestials array.");
        var known = new HashSet<string>(StringComparer.Ordinal);
        foreach (var celestial in celestials) known.Add(celestial.Id);
        var resources = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            if (row is not JObject entry || entry.Count != 2 || entry["celestial_id"]?.Type != JTokenType.String ||
                entry["resources"] is not JArray resourceRows)
                throw new ArgumentException("Each resource entry requires celestial_id and a resources array.");
            var id = (string)entry["celestial_id"]!;
            if (!known.Contains(id)) throw new ArgumentException("Unknown celestial_id: " + id);
            if (resources.ContainsKey(id)) throw new ArgumentException("Duplicate celestial_id: " + id);
            var values = new string[resourceRows.Count];
            var unique = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < values.Length; i++)
            {
                if (resourceRows[i].Type != JTokenType.String ||
                    !resourceNames.TryGetValue((string)resourceRows[i]!, out var name))
                    throw new ArgumentException("Unknown resource in celestial_id: " + id);
                values[i] = (string)resourceRows[i]!;
                if (!unique.Add(values[i])) throw new ArgumentException("Duplicate resource in celestial_id: " + id);
                names[values[i]] = name;
            }
            Array.Sort(values, StringComparer.Ordinal);
            resources.Add(id, Array.AsReadOnly(values));
        }
        return new CelestialResourceCatalogue(resources, names);
    }
}
