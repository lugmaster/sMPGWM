using System;
using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Scripts.GameplayDataSystem;

internal static class TargetCategoryParser
{
    internal static TargetCategories Read(JToken row, string field, bool allowEmpty = false)
    {
        if (row[field] is not JArray values || !allowEmpty && values.Count == 0)
            throw new ArgumentException($"{row.Path}.{field}: expected a list of target categories.");
        var result = TargetCategories.None;
        foreach (var value in values)
        {
            var category = value.Type == JTokenType.String ? (string?)value switch
            {
                "Self" => TargetCategories.Self,
                "Allied" => TargetCategories.Allied,
                "Neutral" => TargetCategories.Neutral,
                "Enemy" => TargetCategories.Enemy,
                _ => TargetCategories.None
            } : TargetCategories.None;
            if (category == TargetCategories.None || (result & category) != 0)
                throw new ArgumentException($"{value.Path}: unknown or repeated target category '{value}'.");
            result |= category;
        }
        return result;
    }
}
