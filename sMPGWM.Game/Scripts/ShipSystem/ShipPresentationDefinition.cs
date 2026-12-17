using System;
using System.Collections.Generic;
using Godot;
using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.VfxSystem;

namespace sMPGWM.Scripts.ShipSystem;

public sealed record ShipPresentationDefinition : GameplayDefinition
{
    public string TexturePath { get; }
    public ExplosionDefinition? Explosion { get; init; }
    public string ColliderType { get; }
    public IReadOnlyList<Vector2> ColliderPoints { get; }
    public IReadOnlyList<Vector2> WeaponFixturePoints { get; }
    public IReadOnlyList<Vector2> TurretPoints { get; private init; } = Array.Empty<Vector2>();
    public Vector2 ToolFixturePoint { get; }

    private ShipPresentationDefinition(string id, string texturePath, string colliderType, Vector2[] colliderPoints,
        Vector2[] weaponFixturePoints, Vector2 toolFixturePoint) : base(id, id, "", null)
    {
        TexturePath = texturePath;
        ColliderType = colliderType;
        ColliderPoints = Array.AsReadOnly(colliderPoints);
        WeaponFixturePoints = Array.AsReadOnly(weaponFixturePoints);
        ToolFixturePoint = toolFixturePoint;
    }

    internal static ShipPresentationDefinition Parse(JToken token, Func<string, bool> textureAvailable,
        DefinitionSet<ExplosionDefinition> explosions)
    {
        if (token is not JObject row) throw new ArgumentException("Expected a ship presentation object.");
        foreach (var property in row.Properties())
            if (property.Name is not ("Id" or "TexturePath" or "ExplosionId" or "ColliderType" or "ColliderPoints" or
                "WeaponFixturePoints" or "ToolFixturePoint" or "TurretPoints"))
                throw new ArgumentException("Unknown ship presentation field: " + property.Name);

        string Text(string field) => row[field]?.Type == JTokenType.String &&
            !string.IsNullOrWhiteSpace((string?)row[field]) ? (string)row[field]! :
            throw new ArgumentException("Invalid ship presentation " + field);

        var texturePath = Text("TexturePath");
        if (!texturePath.StartsWith("res://", StringComparison.Ordinal) || !textureAvailable(texturePath))
            throw new ArgumentException("Unavailable ship TexturePath: " + texturePath);
        var colliderType = Text("ColliderType");
        if (colliderType is not ("provided" or "generated")) throw new ArgumentException("Invalid ColliderType.");
        var colliderPoints = colliderType == "provided" ? GameplayDefinitionParser.Points(row, "ColliderPoints", 3) : Array.Empty<Vector2>();
        if (colliderType == "provided" && !IsUsablePolygon(colliderPoints))
            throw new ArgumentException("Invalid ColliderPoints (duplicate, degenerate or intersecting polygon).");
        return new ShipPresentationDefinition(Text("Id"), texturePath, colliderType, colliderPoints,
            GameplayDefinitionParser.Points(row, "WeaponFixturePoints", 1),
            GameplayDefinitionParser.Point(row["ToolFixturePoint"], "ToolFixturePoint"))
        {
            Explosion = GameplayDefinitionParser.OptionalReference(row, "ExplosionId", explosions),
            TurretPoints = row.ContainsKey("TurretPoints")
                ? Array.AsReadOnly(GameplayDefinitionParser.Points(row, "TurretPoints", 0)) : Array.Empty<Vector2>()
        };
    }

    internal static bool IsUsablePolygon(Vector2[] points)
    {
        if (points.Length < 3) return false;
        for (var i = 0; i < points.Length; i++)
            for (var j = i + 1; j < points.Length; j++)
                if (points[i] == points[j]) return false;
        static double Cross(Vector2 a, Vector2 b, Vector2 c) =>
            ((double)b.X - a.X) * ((double)c.Y - a.Y) - ((double)b.Y - a.Y) * ((double)c.X - a.X);
        static bool On(Vector2 a, Vector2 b, Vector2 c) =>
            c.X >= Math.Min(a.X, b.X) && c.X <= Math.Max(a.X, b.X) &&
            c.Y >= Math.Min(a.Y, b.Y) && c.Y <= Math.Max(a.Y, b.Y);
        double area = 0;
        for (var i = 0; i < points.Length; i++)
        {
            var a = points[i]; var b = points[(i + 1) % points.Length];
            area += (double)a.X * b.Y - (double)b.X * a.Y;
            var previous = points[(i + points.Length - 1) % points.Length];
            if (Cross(previous, a, b) == 0 && (On(previous, a, b) || On(a, b, previous))) return false;
            for (var j = i + 1; j < points.Length; j++)
            {
                if (j == i + 1 || i == 0 && j == points.Length - 1) continue;
                var c = points[j]; var d = points[(j + 1) % points.Length];
                var abC = Cross(a, b, c); var abD = Cross(a, b, d);
                var cdA = Cross(c, d, a); var cdB = Cross(c, d, b);
                if (abC == 0 && On(a, b, c) || abD == 0 && On(a, b, d) ||
                    cdA == 0 && On(c, d, a) || cdB == 0 && On(c, d, b) ||
                    Math.Sign(abC) != Math.Sign(abD) && Math.Sign(cdA) != Math.Sign(cdB)) return false;
            }
        }
        return area != 0 && double.IsFinite(area);
    }
}
