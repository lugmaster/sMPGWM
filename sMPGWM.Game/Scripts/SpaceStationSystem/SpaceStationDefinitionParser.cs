using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.UtilitySystem.UiComponents;
using sMPGWM.Scripts.WeaponSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Scripts.SpaceStationSystem;

internal static class SpaceStationDefinitionParser
{
    internal static SpaceStationDefinition Parse(JToken token, Func<string, IconDefinition> resolveIcon,
        DefinitionSet<SpaceStationPresentationDefinition> presentations,
        DefinitionSet<ItemDefinition>? items = null, DefinitionSet<AgentSpawnerDefinition>? spawners = null)
    {
        if (token is not JObject row) throw new ArgumentException("Expected station object.");
        foreach (var property in row.Properties())
            if (property.Name is not ("Id" or "Name" or "Description" or "PresentationId" or "Icon" or
                "Mass" or "Health" or "HealthRegeneration" or "FactionId" or "ToleratedHits" or "HitResetTime" or "LandingFine" or
                "EnergyProduction" or "EnergyConsumption" or "EnergyStorage" or "SpawnerIds" or "TurretIds" or
                "ShieldCapacity" or "RechargeTime" or "DownTime" or "CraftingRecipeIds" or "UpgradeEquipmentCategoryIds"))
                throw new ArgumentException("Unknown station field: " + property.Name);
        string Text(string field) => row[field]?.Type == JTokenType.String &&
            !string.IsNullOrWhiteSpace((string?)row[field]) ? (string)row[field]! :
            throw new ArgumentException("Invalid station " + field);
        double Number(JToken? value, string field)
        {
            if (value?.Type is not (JTokenType.Integer or JTokenType.Float))
                throw new ArgumentException("Invalid station " + field);
            var number = (double)value;
            if (!double.IsFinite(number) || number < 0)
                throw new ArgumentException("Invalid station " + field);
            return number;
        }
        int Integer(string field, int minimum, int maximum = int.MaxValue)
        {
            var value = Number(row[field], field);
            if (row[field]!.Type != JTokenType.Integer || value < minimum || value > maximum)
                throw new ArgumentException("Invalid station " + field);
            return (int)value;
        }
        var presentationId = Text("PresentationId");
        if (!presentations.TryGetById(presentationId, out var presentation))
            throw new ArgumentException($"Station '{Text("Id")}': unknown PresentationId '{presentationId}'.");
        var health = Number(row["Health"], "Health");
        if (row["CraftingRecipeIds"] is not JArray recipeRows)
            throw new ArgumentException("Invalid station CraftingRecipeIds.");
        var recipeIds = new string[recipeRows.Count];
        var seenRecipes = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < recipeIds.Length; i++)
        {
            if (recipeRows[i].Type != JTokenType.String || string.IsNullOrWhiteSpace((string?)recipeRows[i]))
                throw new ArgumentException("Invalid station CraftingRecipeIds entry.");
            var recipeId = (string)recipeRows[i]!;
            if (!seenRecipes.Add(recipeId))
                throw new ArgumentException($"Station '{Text("Id")}' has duplicate CraftingRecipeIds entry '{recipeId}'.");
            recipeIds[i] = recipeId;
        }
        var shield = Number(row["ShieldCapacity"], "ShieldCapacity");
        var recharge = Number(row["RechargeTime"], "RechargeTime");
        var reset = Number(row["HitResetTime"], "HitResetTime");
        if (reset <= 0) throw new ArgumentException("Invalid station HitResetTime");
        if (health <= 0 || shield > 0 && recharge <= 0) throw new ArgumentException("Invalid station capacity or recharge time.");
        return new SpaceStationDefinition(Text("Id"), Text("Name"), Text("Description"), resolveIcon(Text("Icon")),
            presentation, Number(row["Mass"], "Mass"), health,
            Number(row["HealthRegeneration"], "HealthRegeneration"), shield, recharge, Number(row["DownTime"], "DownTime"), recipeIds)
        {
            FactionId = Integer("FactionId", 0),
            EnergyProduction = Number(row["EnergyProduction"], "EnergyProduction"),
            EnergyConsumption = Number(row["EnergyConsumption"], "EnergyConsumption"),
            EnergyStorage = Number(row["EnergyStorage"], "EnergyStorage"),
            Spawners = ParseSpawners(row, spawners),
            Turrets = TurretLoadout.Parse(row, presentation.TurretPoints.Count, items),
            ToleratedHits = Integer("ToleratedHits", 0, int.MaxValue - 1),
            HitResetTime = reset,
            LandingFine = Integer("LandingFine", 1),
            UpgradeEquipmentCategoryIds = EquipmentCatalogueLoader.Strings(row, "UpgradeEquipmentCategoryIds")
        };
    }

    private static IReadOnlyList<AgentSpawnerDefinition> ParseSpawners(JObject row, DefinitionSet<AgentSpawnerDefinition>? spawners)
    {
        if (row["SpawnerIds"] is null or JArray { Count: 0 }) return Array.Empty<AgentSpawnerDefinition>();
        if (row["SpawnerIds"] is not JArray ids) throw new ArgumentException("Invalid station SpawnerIds.");
        var result = new AgentSpawnerDefinition[ids.Count];
        for (var i = 0; i < ids.Count; i++)
        {
            var id = ids[i].Type == JTokenType.String ? (string?)ids[i] : null;
            if (string.IsNullOrWhiteSpace(id) || spawners == null || !spawners.TryGetById(id, out result[i]))
                throw new ArgumentException($"Station '{row["Id"]}' has invalid SpawnerIds[{i}] '{ids[i]}'.");
        }
        return Array.AsReadOnly(result);
    }
}
