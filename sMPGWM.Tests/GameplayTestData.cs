using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.FileLoadingSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.SpaceStationSystem;
using sMPGWM.Scripts.VfxSystem;

namespace sMPGWM.Tests;

internal static class GameplayTestData
{
    internal const string SupportFighterId = "test_support_fighter";
    internal const string CappedStationId = "test_capped_station";

    private static readonly object DocumentLock = new();
    private static readonly Dictionary<(string File, string Schema), JObject> Documents = new();
    private static readonly Dictionary<(string File, string Schema, string Content), JObject> EditedDocuments = new();

    internal static void StageGameplayFixtures(string staging)
    {
        var document = Read("enemies.yml", "enemies.schema.yml");
        var enemies = (JArray)document["Enemies"]!;
        var support = (JObject)enemies.SelectToken("[?(@.Name == 'alien_fighter')]")!.DeepClone();
        support["Name"] = SupportFighterId;
        support["engage_range"] = 500;
        support["retreat_range"] = 950;
        support["ShieldCapacity"] = 100;
        support["EnergyStorage"] = 20;
        support["EnergyRegenerationPerSecond"] = 40;
        support["Abilities"] = new JArray(new JObject
        {
            ["AbilityId"] = "shieldCapacityBoost", ["CooldownMs"] = 30000,
            ["Costs"] = new JArray(new JObject { ["StatId"] = "energy_storage", ["Amount"] = 5 })
        });
        enemies.Add(support);
        File.WriteAllText(Path.Combine(staging, "assets/game_data/entities/enemies.yml"), document.ToString());

        var spawningDocument = Read("spawning_definition.yml", "spawning_definition.schema.yml");
        var definitions = (JArray)spawningDocument["SpawningDefinitions"]!;
        var capped = (JObject)Find(definitions, "pirate_t2").DeepClone();
        capped["Id"] = "test_capped";
        capped["MaxSpawned"] = 3;
        capped["Spawnings"]![0]!["Count"] = 2;
        definitions.Add(capped);
        File.WriteAllText(Path.Combine(staging, "assets/game_data/entities/spawning_definition.yml"), spawningDocument.ToString());

        var stationDocument = Read("space_station_definitions.yml", "space_station_schema.yml");
        var stations = (JArray)stationDocument["SpaceStations"]!;
        var station = (JObject)Find(stations, "pirate_station_t2").DeepClone();
        station["Id"] = CappedStationId;
        station["SpawningDefinitionId"] = "test_capped";
        stations.Add(station);
        File.WriteAllText(Path.Combine(staging, "assets/game_data/entities/space_station_definitions.yml"), stationDocument.ToString());
    }

    internal static GameplayCatalogues LoadWithProjectileAbility(Action<string, JObject>? edit = null) =>
        Load(edit: (file, document) =>
        {
            const string skill = "launchShockwave";
            switch (file)
            {
                case "ability_definitions.yml":
                    var abilities = (JArray)document["AbilityDefinitions"]!;
                    var ability = (JObject)Find(abilities, "disrupted").DeepClone();
                    ability["Id"] = ability["EffectId"] = skill;
                    ability["AffectedTargets"] = new JArray("Enemy");
                    abilities.Add(ability);
                    break;
                case "effect_definitions.yml":
                    ((JArray)document["EffectDefinitions"]!).Add(new JObject
                    {
                        ["Id"] = skill, ["DisplayName"] = "Launch Shockwave", ["Description"] = "Fire a shockwave.",
                        ["Kind"] = "LaunchProjectile", ["ProjectileId"] = "shockwave", ["PresentationId"] = "heavy_canon_standard"
                    });
                    break;
                case "projectile_definitions.yml":
                    ((JArray)document["ProjectileDefinitions"]!).Add(new JObject
                    {
                        ["Id"] = "shockwave", ["DisplayName"] = "Shockwave", ["Description"] = "Disrupt on impact.",
                        ["Speed"] = 800, ["MaxLifetimeMs"] = 5000,
                        ["Collision"] = "FirstTargetShipOrWorld", ["ExpireWithoutImpact"] = "Discard",
                        ["BlastRadius"] = 200,
                        ["Abilities"] = new JArray(new JObject
                        {
                            ["AbilityId"] = "disrupted", ["CooldownMs"] = 0, ["Costs"] = new JArray()
                        })
                    });
                    break;
            }
            edit?.Invoke(file, document);
        });

    internal static GameplayCatalogues Load(bool variants = false, Action<string, JObject>? edit = null)
    {
        return GameplayCatalogueLoader.Load(source =>
        {
            var document = Read(source.DefaultDirectory + source.FileName, source.DefaultDirectory + source.SchemaName);
            if (!variants && edit == null) return document;
            var originalDocument = document.DeepClone();
            if (variants)
            {
                if (source.RootKey == "AbilityDefinitions")
                {
                    var rows = (JArray)document[source.RootKey]!;
                    var original = Find(rows, "shieldCapacityBoost");
                    var variant = (JObject)original.DeepClone();
                    variant["Id"] = "shieldVariant"; variant["EffectId"] = "shieldVariant";
                    rows.Add(variant);
                    var alias = (JObject)original.DeepClone();
                    alias["Id"] = "shieldAlias";
                    rows.Add(alias);
                }
                if (source.RootKey == "EffectDefinitions" || source.RootKey == "BehaviourDefinitions")
                {
                    var rows = (JArray)document[source.RootKey]!;
                    var variant = (JObject)Find(rows, "shieldCapacityBoost").DeepClone();
                    variant["Id"] = "shieldVariant";
                    if (source.RootKey == "EffectDefinitions") variant["BehaviourId"] = "shieldVariant";
                    else
                    {
                        variant["Lifetime"]!["DurationMs"] = 10000;
                        variant["Modifiers"]![0]!["Value"] = 25;
                    }
                    rows.Add(variant);
                }
            }
            edit?.Invoke(source.FileName, document);
            if (JToken.DeepEquals(document, originalDocument)) return document;
            return ValidateEdited(source, document);
        }, _ => null!, _ => true);
    }
    private static JObject ValidateEdited(CatalogueSource source, JObject document)
    {
        var content = document.ToString(Newtonsoft.Json.Formatting.None);
        var file = source.DefaultDirectory + source.FileName;
        var schema = source.DefaultDirectory + source.SchemaName;
        lock (DocumentLock)
        {
            var key = (file, schema, content);
            if (!EditedDocuments.TryGetValue(key, out var validated))
            {
                var result = YamlParser.ValidateAndReturn(content, File.ReadAllText(Path.Combine(DirectoryPath, "schemas", schema)),
                    source.FileName, source.SchemaName);
                if (!result.IsSuccess) throw new ArgumentException(result.Error!.ToDisplayString());
                validated = (JObject)result.Value!;
                EditedDocuments.Add(key, validated);
            }
            return (JObject)validated.DeepClone();
        }
    }

    internal static string DirectoryPath => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(typeof(GameplayTestData).Assembly.Location)!,
        "../../../../sMPGWM.Game/assets/game_data"));

    internal static DefinitionSet<ShipDefinition> LoadShips(JObject? ships = null, JObject? presentations = null)
    {
        static JObject ReadSource(CatalogueSource source) =>
            Read(source.DefaultDirectory + source.FileName, source.DefaultDirectory + source.SchemaName);
        var (sounds, explosions) = LoadEffects();
        var weapons = GameplayCatalogueLoader.LoadWeapons(ReadSource, explosions, sounds, _ => true);
        var categories = ItemCatalogueLoader.LoadCategories(ReadSource, _ => null!, ItemCatalogueLoader.LoadDropPresentations(ReadSource));
        var items = ItemCatalogueLoader.LoadItems(ReadSource, categories, _ => null!, weapons);
        return GameplayCatalogueLoader.LoadShips(source =>
        {
            if (source == GameplayCatalogueLoader.ShipSource && ships != null) return ships;
            if (source == GameplayCatalogueLoader.ShipPresentationSource && presentations != null) return presentations;
            return ReadSource(source);
        }, _ => true, weapons, explosions, sounds, items).Ships;
    }

    internal static (SoundEffectDefinitions Sounds, DefinitionSet<ExplosionDefinition> Explosions) LoadEffects() =>
        GameplayCatalogueLoader.LoadExplosions(source => Read(source.FileName, source.SchemaName), _ => true);

    internal static DefinitionSet<ExplosionDefinition> LoadExplosions() => LoadEffects().Explosions;

    internal static DefinitionSet<SpaceStationPresentationDefinition> LoadStationPresentations() =>
        GameplayCatalogueLoader.LoadStationPresentations(source => Read(source.FileName, source.SchemaName), _ => true, LoadExplosions());

    internal static WeaponCatalogues LoadWeapons()
    {
        var (sounds, explosions) = LoadEffects();
        return GameplayCatalogueLoader.LoadWeapons(source => Read(source.FileName, source.SchemaName), explosions, sounds, _ => true);
    }

    internal static PresentationCatalogues LoadPresentations()
    {
        var (sounds, explosions) = LoadEffects();
        return new(Read(PresentationCatalogues.Source.FileName, PresentationCatalogues.Source.SchemaName), explosions, sounds);
    }

    internal static JObject ReadItems()
    {
        var rows = new JArray();
        foreach (var source in sMPGWM.Scripts.ItemSystem.ItemCatalogueLoader.ItemSources)
        {
            var part = Read(source.DefaultDirectory + source.FileName, source.DefaultDirectory + source.SchemaName);
            foreach (var row in (JArray)part[source.RootKey]!) rows.Add(row.DeepClone());
        }
        return new JObject { ["Version"] = "6.0", ["SchemaVersion"] = "6.0", ["Items"] = rows };
    }

    internal static JObject Read(string file, string schema)
    {
        lock (DocumentLock)
        {
            var key = (file, schema);
            if (!Documents.TryGetValue(key, out var document))
            {
                var result = YamlParser.ValidateAndReturn(File.ReadAllText(Path.Combine(DirectoryPath, "entities", file)),
                    File.ReadAllText(Path.Combine(DirectoryPath, "schemas", schema)), file, schema);
                if (!result.IsSuccess) throw new ArgumentException(result.Error!.ToDisplayString());
                document = (JObject)result.Value!;
                Documents.Add(key, document);
            }
            return (JObject)document.DeepClone();
        }
    }
    internal static JObject Find(JArray rows, string id)
    {
        foreach (JObject row in rows)
            if ((string?)row["Id"] == id) return row;
        throw new InvalidOperationException("Missing fixture definition: " + id);
    }
}
