using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Godot;
using sMPGWM.Scripts.GameConfigSystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.VfxSystem;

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
            using var image = texture.GetImage();
            if (image.IsCompressed() && image.Decompress() != Error.Ok)
                throw new InvalidOperationException("Cannot read ship texture: " + definition.TexturePath);
            var bounds = new Rect2(Vector2.Zero, image.GetSize());
            void ValidateThrusters(IReadOnlyList<(Vector2 Start, Vector2 End)> spans)
            {
                foreach (var (start, end) in spans)
                    if (!bounds.HasPoint(start) || !bounds.HasPoint(end))
                        throw new InvalidOperationException("Thruster outside ship texture: " + definition.Id);
            }
            ValidateThrusters(definition.Thrusters);
            ValidateThrusters(definition.ReverseThrusters);
            ValidateThrusters(definition.NorthYawThrusters);
            ValidateThrusters(definition.SouthYawThrusters);
            ValidateThrusters(definition.NorthThrusters);
            ValidateThrusters(definition.SouthThrusters);
            Vector2[] collider;
            if (definition.ColliderType == "generated")
            {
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
            var shield = ShieldMask.Create(image, GameConfig.ShieldOutlinePadding);
            Assets.Add(definition, new PreparedShipAssets(texture, collider, shield, image));
        }
    }

    internal static PreparedShipAssets Get(ShipPresentationDefinition definition) =>
        Assets.TryGetValue(definition, out var assets) ? assets :
            throw new InvalidOperationException("Ship assets have not been prepared: " + definition.Id);

    internal static float MaximumHullRadius(IReadOnlyList<ShipDefinition> ships)
    {
        var radiusSquared = 0f;
        for (var i = 0; i < ships.Count; i++)
            radiusSquared = Math.Max(radiusSquared, Get(ships[i].Presentation).ColliderRadiusSquared);
        return Mathf.Sqrt(radiusSquared);
    }
}
