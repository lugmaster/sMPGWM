using System;
using Godot;
using Newtonsoft.Json.Linq;

namespace sMPGWM.Scripts.ShipSystem;

internal static class ShipDefinitionParser
{
    internal static ShipDefinition Parse(JToken row, Func<string, bool> textureAvailable)
    {
        if (row is not JObject) throw new ArgumentException("Ship definition must be an object.");
        var name = row["Name"]?.Type == JTokenType.String ? (string)row["Name"]! : "";
        void Require(bool condition, string field)
        {
            if (!condition) throw new ArgumentException($"Ship '{name}': invalid {field}.");
        }
        string Text(string field)
        {
            var token = row[field];
            Require(token?.Type == JTokenType.String && !string.IsNullOrWhiteSpace((string?)token), field);
            return (string)token!;
        }
        double Number(JToken? token, string field, bool fitsFloat = true)
        {
            Require(token?.Type is JTokenType.Integer or JTokenType.Float, field);
            var value = (double)token!;
            Require(double.IsFinite(value) && (!fitsFloat || value >= -float.MaxValue && value <= float.MaxValue), field);
            return value;
        }
        Vector2[] Points(string field, int minimum)
        {
            Require(row[field] is JArray array && array.Count >= minimum, field);
            var pairs = (JArray)row[field]!;
            var points = new Vector2[pairs.Count];
            for (var i = 0; i < points.Length; i++)
            {
                Require(pairs[i] is JArray { Count: 2 }, field);
                points[i] = new Vector2((float)Number(pairs[i][0], field), (float)Number(pairs[i][1], field));
            }
            return points;
        }
        foreach (var property in ((JObject)row).Properties())
            Require(property.Name is "Name" or "Description" or "TexturePath" or "Explosion" or "ColliderPoints" or "ColliderType" or
                "WeaponFixturePoints" or "ToolFixturePoint" or "Mass" or "Health" or "StatModifiers", property.Name);
        name = Text("Name");
        var description = Text("Description");
        var texturePath = Text("TexturePath");
        Require(textureAvailable(texturePath), "TexturePath (unavailable texture)");
        var colliderType = Text("ColliderType");
        Require(colliderType is "provided" or "generated", "ColliderType");
        var colliderPoints = colliderType == "provided" ? Points("ColliderPoints", 3) : Array.Empty<Vector2>();
        Require(colliderType == "generated" || IsUsablePolygon(colliderPoints), "ColliderPoints (duplicate, degenerate or intersecting polygon)");
        var weaponFixturePoints = Points("WeaponFixturePoints", 1);
        Require(row["ToolFixturePoint"] is JArray { Count: 2 }, "ToolFixturePoint");
        var toolFixturePoint = new Vector2((float)Number(row["ToolFixturePoint"]![0], "ToolFixturePoint"),
            (float)Number(row["ToolFixturePoint"]![1], "ToolFixturePoint"));
        var mass = Number(row["Mass"], "Mass");
        Require(mass >= 0 && mass <= float.MaxValue / 2, "Mass");
        var health = Number(row["Health"], "Health", false);
        Require(health > 0, "Health");
        Require(row["StatModifiers"] is JObject, "StatModifiers");
        var modifiers = (JObject)row["StatModifiers"]!;
        foreach (var property in modifiers.Properties())
            Require(property.Name is "ShieldCapacity" or "Speed" or "AfterBurnerSpeed" or "RotationSpeed" or
                "Acceleration" or "AfterBurnerAcceleration" or "Armor" or "RechargeTime" or "DownTime" or
                "EnergyProduction" or "EnergyStorage", "StatModifiers." + property.Name);
        double Modifier(string field) => modifiers.TryGetValue(field, out var value) ? Number(value, field) : 0;
        var stats = new ShipStatModifiersDefinition
        {
            ShieldCapacity = Modifier("ShieldCapacity"), Speed = Modifier("Speed"),
            AfterBurnerSpeed = Modifier("AfterBurnerSpeed"), RotationSpeed = Modifier("RotationSpeed"),
            Acceleration = Modifier("Acceleration"), AfterBurnerAcceleration = Modifier("AfterBurnerAcceleration"),
            Armor = Modifier("Armor"), RechargeTime = Modifier("RechargeTime"), DownTime = Modifier("DownTime"),
            EnergyProduction = Modifier("EnergyProduction"), EnergyStorage = Modifier("EnergyStorage")
        };
        return new ShipDefinition(name, description, texturePath, colliderPoints, weaponFixturePoints, stats, mass, health)
        { ColliderType = colliderType, ToolFixturePoint = toolFixturePoint, Explosion = sMPGWM.Scripts.VfxSystem.ExplosionDefinition.Parse(row["Explosion"], textureAvailable) };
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
