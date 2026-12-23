using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.GamePlaySystem;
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
        DefinitionSet<ItemDefinition> items, DefinitionSet<SpawningDefinition> spawningDefinitions)
    {
        if (token is not JObject row) throw new ArgumentException("Expected station object.");
        foreach (var property in row.Properties())
            if (property.Name is not ("Id" or "Name" or "Description" or "PresentationId" or "Icon" or
                "Mass" or "Health" or "HealthRegeneration" or "FactionId" or "ToleratedHits" or "HitResetTime" or "LandingFine" or
                "EnergyRegenerationPerSecond" or "EnergyStorage" or "SpawningDefinitionId" or "TurretIds" or
                "ShieldCapacity" or "ShieldRegenerationPerSecond" or "ShieldRecoveryPerSecond" or "EnergyPerShieldPoint" or
                "DownTime" or "CraftingRecipeIds" or "UpgradeEquipmentCategoryIds"))
                throw new ArgumentException("Unknown station field: " + property.Name);
        string Text(string field) => row[field]?.Type == JTokenType.String &&
            !string.IsNullOrWhiteSpace((string?)row[field]) ? (string)row[field]! :
            throw new ArgumentException("Invalid station " + field);
        double Number(string field)
        {
            var value = row[field];
            if (value?.Type is not (JTokenType.Integer or JTokenType.Float))
                throw new ArgumentException("Invalid station " + field);
            var number = (double)value;
            if (!double.IsFinite(number) || number < 0)
                throw new ArgumentException("Invalid station " + field);
            return number;
        }
        int Integer(string field, int minimum, int maximum = int.MaxValue)
        {
            var value = Number(field);
            if (row[field]!.Type != JTokenType.Integer || value < minimum || value > maximum)
                throw new ArgumentException("Invalid station " + field);
            return (int)value;
        }
        var presentationId = Text("PresentationId");
        if (!presentations.TryGetById(presentationId, out var presentation))
            throw new ArgumentException($"Station '{Text("Id")}': unknown PresentationId '{presentationId}'.");
        var health = Number("Health");
        if (health <= 0) throw new ArgumentException("Invalid station Health");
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
        var shield = Number("ShieldCapacity");
        var regeneration = Number("ShieldRegenerationPerSecond");
        var recovery = Number("ShieldRecoveryPerSecond");
        var cost = Number("EnergyPerShieldPoint");
        var downTime = Number("DownTime");
        if (shield > 0 ? regeneration == 0 || recovery == 0 : regeneration != 0 || recovery != 0 || cost != 0 || downTime != 0)
            throw new ArgumentException("Invalid station shield regeneration settings.");
        if (!double.IsFinite(regeneration * cost)) throw new ArgumentException("Invalid station EnergyPerShieldPoint");
        if (downTime > long.MaxValue / (double)SimulationTiming.StepsPerSecond) throw new ArgumentException("Invalid station DownTime");
        var reset = Number("HitResetTime");
        if (reset <= 0) throw new ArgumentException("Invalid station HitResetTime");
        return new SpaceStationDefinition(Text("Id"), Text("Name"), Text("Description"), resolveIcon(Text("Icon")),
            presentation, Number("Mass"), health, Number("HealthRegeneration"), shield, regeneration, recovery, cost, downTime, recipeIds)
        {
            FactionId = Integer("FactionId", 0),
            EnergyRegenerationPerSecond = Number("EnergyRegenerationPerSecond"),
            EnergyStorage = Number("EnergyStorage"),
            SpawningDefinition = GameplayDefinitionParser.OptionalReference(row, "SpawningDefinitionId", spawningDefinitions),
            Turrets = TurretLoadout.Parse(row, presentation.TurretPoints.Count, items),
            ToleratedHits = Integer("ToleratedHits", 0, int.MaxValue - 1),
            HitResetTime = reset,
            LandingFine = Integer("LandingFine", 1),
            UpgradeEquipmentCategoryIds = EquipmentCatalogueLoader.Strings(row, "UpgradeEquipmentCategoryIds")
        };
    }
}
