using System;
using System.Collections.Generic;
using Godot;
using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.VfxSystem;

namespace sMPGWM.Scripts.SpaceStationSystem;

public sealed record SpaceStationPresentationDefinition : GameplayDefinition
{
    public string TexturePath { get; }
    public IReadOnlyList<Vector2> HubPoints { get; }
    public IReadOnlyList<Vector2> TurretPoints { get; }
    public ExplosionDefinition? Explosion { get; }

    private SpaceStationPresentationDefinition(string id, string texturePath, Vector2[] hubs, Vector2[] turrets,
        ExplosionDefinition? explosion)
        : base(id, id, "", null)
    {
        TexturePath = texturePath;
        HubPoints = Array.AsReadOnly(hubs);
        TurretPoints = Array.AsReadOnly(turrets);
        Explosion = explosion;
    }

    internal static SpaceStationPresentationDefinition Parse(JToken token, Func<string, bool> textureAvailable,
        DefinitionSet<ExplosionDefinition> explosions)
    {
        if (token is not JObject row) throw new ArgumentException("Expected a station presentation object.");
        foreach (var property in row.Properties())
            if (property.Name is not ("Id" or "TexturePath" or "ExplosionId" or "HubPoints" or "TurretPoints" or "Collider"))
                throw new ArgumentException("Unknown station presentation field: " + property.Name);

        var texture = GameplayDefinitionParser.Text(row, "TexturePath");
        if (!texture.StartsWith("res://", StringComparison.Ordinal) || !textureAvailable(texture))
            throw new ArgumentException("Station texture unavailable: " + texture);
        if (GameplayDefinitionParser.Text(row, "Collider") != "generated") throw new ArgumentException("Station collider must be generated.");
        var hubs = row.ContainsKey("HubPoints") ? GameplayDefinitionParser.Points(row, "HubPoints", 0) : Array.Empty<Vector2>();
        var turrets = row.ContainsKey("TurretPoints") ? GameplayDefinitionParser.Points(row, "TurretPoints", 0) : Array.Empty<Vector2>();
        return new(GameplayDefinitionParser.Text(row, "Id"), texture, hubs, turrets,
            GameplayDefinitionParser.OptionalReference(row, "ExplosionId", explosions));
    }
}
