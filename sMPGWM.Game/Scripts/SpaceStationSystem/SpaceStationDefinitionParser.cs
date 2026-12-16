using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.UtilitySystem.UiComponents;

namespace sMPGWM.Scripts.SpaceStationSystem;

internal static class SpaceStationDefinitionParser
{
    internal static SpaceStationDefinition Parse(JToken token, Func<string, IconDefinition> resolveIcon,
        DefinitionSet<SpaceStationPresentationDefinition> presentations)
    {
        if (token is not JObject row) throw new ArgumentException("Expected station object.");
        foreach (var property in row.Properties())
            if (property.Name is not ("Id" or "Name" or "Description" or "PresentationId" or "Icon" or
                "Mass" or "Health" or "HealthRegeneration" or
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
        if (health <= 0 || shield > 0 && recharge <= 0) throw new ArgumentException("Invalid station capacity or recharge time.");
        return new SpaceStationDefinition(Text("Id"), Text("Name"), Text("Description"), resolveIcon(Text("Icon")),
            presentation, Number(row["Mass"], "Mass"), health,
            Number(row["HealthRegeneration"], "HealthRegeneration"), shield, recharge, Number(row["DownTime"], "DownTime"), recipeIds)
        {
            UpgradeEquipmentCategoryIds = EquipmentCatalogueLoader.Strings(row, "UpgradeEquipmentCategoryIds")
        };
    }
}
