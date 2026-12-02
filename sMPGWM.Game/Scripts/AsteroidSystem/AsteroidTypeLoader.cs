using System;
using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.FileLoadingSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;

namespace sMPGWM.Scripts.AsteroidSystem;

public static class AsteroidTypeLoader
{
    public static void ValidateResourceItems(DefinitionSet<AsteroidTypeDefinition> types, DefinitionSet<ItemDefinition> items)
    {
        foreach (var type in types.All)
            if (type.ResourceItemId != null && (!items.TryGetById(type.ResourceItemId, out var item) || item is not ResourceItemDefinition))
                throw new ArgumentException($"Asteroid type '{type.Id}' references invalid resource_item_id '{type.ResourceItemId}'.");
    }
    public static CatalogueSource Source { get; } = new("asteroid_types.yml", "asteroid_types.schema.yml",
        "types", IdentityField: "id", DefaultDirectory: "world/asteroids/", UserDirectory: "asteroids/");

    public static DefinitionSet<AsteroidTypeDefinition> Load() => Load(source =>
        FileLoader.LoadYaml(source.UserPath, source.DefaultPath, source.SchemaPath));

    internal static DefinitionSet<AsteroidTypeDefinition> Load(Func<CatalogueSource, JObject> read) =>
        CatalogueParser.WithSource(Source, () =>
        {
            var document = read(Source);
            if ((string?)document["format"] != "smpgwm_asteroid_types" ||
                document["schema_version"]?.Type != JTokenType.Integer || (int)document["schema_version"]! != 1)
                throw new ArgumentException("Unsupported asteroid type format or schema_version.");
            var definitions = CatalogueParser.Parse(document, Source, Parse);
            if (definitions.Length < 2) throw new ArgumentException("Expected plain and at least one resource type.");
            Array.Sort(definitions, (left, right) => StringComparer.Ordinal.Compare(left.Id, right.Id));
            var result = new DefinitionSet<AsteroidTypeDefinition>(definitions, Source);
            if (!result.TryGetById("plain", out _)) throw new ArgumentException("Required type 'plain' is missing.");
            return result;
        });

    private static AsteroidTypeDefinition Parse(JToken row)
    {
        var id = (string)row["id"]!;
        var name = (string?)row["display_name"];
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("display_name is required.");
        var resources = Range(row, "resource_amount");
        if (id == "plain" && resources.Max != 0)
            throw new ArgumentException("plain must have resource_amount 0..0.");
        var resourceItem = (string?)row["resource_item_id"];
        if (id == "plain" ? resourceItem != null : string.IsNullOrWhiteSpace(resourceItem))
            throw new ArgumentException("resource_item_id must be null for plain and a resource item ID for other types.");
        var hardness = Range(row, "hardness");
        if (hardness.Min == 0) throw new ArgumentException("hardness must be positive.");
        return new AsteroidTypeDefinition(id, name, resources, hardness, resourceItem);
    }

    private static AsteroidIntegerRange Range(JToken row, string key)
    {
        var range = row[key];
        if (range?["min"]?.Type != JTokenType.Integer || range["max"]?.Type != JTokenType.Integer)
            throw new ArgumentException($"{key}: expected integer min and max.");
        try { return new AsteroidIntegerRange((int)range["min"]!, (int)range["max"]!); }
        catch (ArgumentException error) { throw new ArgumentException($"{key}: {error.Message}", error); }
    }
}
