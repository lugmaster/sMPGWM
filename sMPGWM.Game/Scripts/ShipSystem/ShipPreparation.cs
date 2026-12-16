using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Godot;
using sMPGWM.Scripts.GamePlaySystem;

namespace sMPGWM.Scripts.ShipSystem;

public static class ShipPreparation
{
    private static readonly ConditionalWeakTable<ShipPresentationDefinition, PreparedShipAssets> Assets = new();

    public static void Prepare(IReadOnlyList<ShipPresentationDefinition> definitions)
    {
        GamePlayProvider.PrepareShips();
        for (var index = 0; index < definitions.Count; index++)
        {
            var definition = definitions[index];
            if (Assets.TryGetValue(definition, out _)) continue;
            var texture = ResourceLoader.Load<Texture2D>(definition.TexturePath)
                ?? throw new InvalidOperationException("Texture unavailable: " + definition.TexturePath);
            Vector2[] collider;
            if (definition.ColliderType == "generated")
            {
                using var image = texture.GetImage();
                using var bitmap = new Bitmap();
                bitmap.CreateFromImageAlpha(image, 0.5f);
                var contours = bitmap.OpaqueToPolygons(new Rect2I(Vector2I.Zero, image.GetSize()), 1.5f);
                if (contours.Count != 1 || !ShipPresentationDefinition.IsUsablePolygon(contours[0]))
                    throw new InvalidOperationException("Ship texture must produce one usable collider: " + definition.Id);
                collider = contours[0];
                var center = (Vector2)image.GetSize() * 0.5f;
                for (var i = 0; i < collider.Length; i++) collider[i] -= center;
            }
            else
            {
                collider = new Vector2[definition.ColliderPoints.Count];
                for (var i = 0; i < collider.Length; i++) collider[i] = definition.ColliderPoints[i];
            }
            Assets.Add(definition, new PreparedShipAssets(texture, collider));
        }
    }

    internal static PreparedShipAssets Get(ShipPresentationDefinition definition) =>
        Assets.TryGetValue(definition, out var assets) ? assets :
            throw new InvalidOperationException("Ship assets have not been prepared: " + definition.Id);

    internal static float MaximumHullRadius(IReadOnlyList<ShipDefinition> ships)
    {
        var radius = 0f;
        for (var i = 0; i < ships.Count; i++)
            foreach (var point in Get(ships[i].Presentation).Collider)
                radius = Math.Max(radius, point.Length());
        return radius;
    }
}
