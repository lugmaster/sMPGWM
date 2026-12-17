using System;
using System.Collections.Generic;
using Godot;
using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.GameplayDataSystem;

namespace sMPGWM.Scripts.VfxSystem;

public sealed record TurretPresentationDefinition : GameplayDefinition
{
    public const int MaxMuzzles = 16;
    public string TexturePath { get; }
    public Vector2 Pivot { get; }
    public IReadOnlyList<Vector2> MuzzlePoints { get; }

    private TurretPresentationDefinition(string id, string texture, Vector2 pivot, Vector2[] muzzles)
        : base(id, id, "", null)
    {
        TexturePath = texture;
        Pivot = pivot;
        MuzzlePoints = Array.AsReadOnly(muzzles);
    }

    internal static TurretPresentationDefinition Parse(JToken row, Func<string, bool> textureAvailable)
    {
        var texture = GameplayDefinitionParser.Text(row, "TexturePath");
        if (!texture.StartsWith("res://", StringComparison.Ordinal) || !textureAvailable(texture))
            throw new ArgumentException("Unavailable turret texture: " + texture);
        var pivot = GameplayDefinitionParser.Point(row["Pivot"], "Pivot");
        var muzzles = GameplayDefinitionParser.Points(row, "MuzzlePoints", 1);
        if (muzzles.Length > MaxMuzzles) throw new ArgumentException("Too many turret MuzzlePoints.");
        return new(GameplayDefinitionParser.Text(row, "Id"), texture, pivot, muzzles);
    }
}
