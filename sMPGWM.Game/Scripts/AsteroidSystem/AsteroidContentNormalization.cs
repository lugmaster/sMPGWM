using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.GameFlowSystem;

namespace sMPGWM.Scripts.AsteroidSystem;

internal static class AsteroidContentNormalization
{
    internal static string Checksum(JObject document) => ChecksumGenerator.Hash(Normalize(document, string.Empty).ToString(Formatting.None));

    private static JToken Normalize(JToken token, string propertyName)
    {
        if (token is JObject obj)
        {
            var properties = new List<JProperty>();
            foreach (var property in obj.Properties()) properties.Add(property);
            properties.Sort((left, right) => StringComparer.Ordinal.Compare(left.Name, right.Name));
            var result = new JObject();
            foreach (var property in properties) result.Add(property.Name, Normalize(property.Value, property.Name));
            return result;
        }
        if (token is not JArray array) return token.DeepClone();
        var entries = new JToken[array.Count];
        for (var i = 0; i < entries.Length; i++) entries[i] = Normalize(array[i], string.Empty);
        var identity = propertyName switch
        {
            "types" or "fields" or "images" => "id",
            "archetypes" => "archetype_id",
            "families" => "type_id",
            "appearances" => "appearance_index",
            _ => null
        };
        if (identity == "appearance_index")
            Array.Sort(entries, (left, right) => ((int)left[identity]!).CompareTo((int)right[identity]!));
        else if (identity != null)
            Array.Sort(entries, (left, right) => StringComparer.Ordinal.Compare((string?)left[identity], (string?)right[identity]));
        else if (propertyName == "footprint_cells")
            Array.Sort(entries, (left, right) => (int)left[1]! != (int)right[1]!
                ? ((int)left[1]!).CompareTo((int)right[1]!) : ((int)left[0]!).CompareTo((int)right[0]!));
        return new JArray(entries);
    }
}
