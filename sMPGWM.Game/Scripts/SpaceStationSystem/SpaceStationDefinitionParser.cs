using System;
using Godot;
using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.UtilitySystem.UiComponents;

namespace sMPGWM.Scripts.SpaceStationSystem;

internal static class SpaceStationDefinitionParser
{
    internal static SpaceStationDefinition Parse(JToken token, Func<string, IconDefinition> resolveIcon,
        Func<string, bool> textureAvailable)
    {
        if (token is not JObject row) throw new ArgumentException("Expected station object.");
        foreach (var property in row.Properties())
            if (property.Name is not ("Id" or "Name" or "Description" or "TexturePath" or "Explosion" or "Icon" or
                "HubPoints" or "Collider" or "Mass" or "Health" or "HealthRegeneration" or
                "ShieldCapacity" or "RechargeTime" or "DownTime"))
                throw new ArgumentException("Unknown station field: " + property.Name);
        string Text(string field) => row[field]?.Type == JTokenType.String &&
            !string.IsNullOrWhiteSpace((string?)row[field]) ? (string)row[field]! :
            throw new ArgumentException("Invalid station " + field);
        double Number(JToken? value, string field, double minimum = 0)
        {
            if (value?.Type is not (JTokenType.Integer or JTokenType.Float))
                throw new ArgumentException("Invalid station " + field);
            var number = (double)value;
            if (!double.IsFinite(number) || number < minimum)
                throw new ArgumentException("Invalid station " + field);
            return number;
        }
        var texture = Text("TexturePath");
        if (!texture.StartsWith("res://", StringComparison.Ordinal) || !textureAvailable(texture))
            throw new ArgumentException("Station texture unavailable: " + texture);
        if (Text("Collider") != "generated") throw new ArgumentException("Station collider must be generated.");
        var hubs = Array.Empty<Vector2>();
        if (row.TryGetValue("HubPoints", out var hubToken))
        {
            if (hubToken is not JArray points) throw new ArgumentException("Invalid HubPoints.");
            hubs = new Vector2[points.Count];
            for (var i = 0; i < hubs.Length; i++)
            {
                if (points[i] is not JArray { Count: 2 } pair) throw new ArgumentException("Invalid hub coordinate.");
                var x = Number(pair[0], "HubPoints", -float.MaxValue);
                var y = Number(pair[1], "HubPoints", -float.MaxValue);
                if (x > float.MaxValue || y > float.MaxValue) throw new ArgumentException("Hub coordinate overflow.");
                hubs[i] = new Vector2((float)x, (float)y);
            }
        }
        var health = Number(row["Health"], "Health");
        var shield = Number(row["ShieldCapacity"], "ShieldCapacity");
        var recharge = Number(row["RechargeTime"], "RechargeTime");
        if (health <= 0 || shield > 0 && recharge <= 0) throw new ArgumentException("Invalid station capacity or recharge time.");
        return new SpaceStationDefinition(Text("Id"), Text("Name"), Text("Description"), resolveIcon(Text("Icon")),
            texture, hubs, Number(row["Mass"], "Mass"), health,
            Number(row["HealthRegeneration"], "HealthRegeneration"), shield, recharge, Number(row["DownTime"], "DownTime"))
        { Explosion = sMPGWM.Scripts.VfxSystem.ExplosionDefinition.Parse(row["Explosion"], textureAvailable) };
    }
}
