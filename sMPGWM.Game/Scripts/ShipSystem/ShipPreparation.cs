using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Godot;
using sMPGWM.Scripts.GamePlaySystem;

namespace sMPGWM.Scripts.ShipSystem;

public static class ShipPreparation
{
    private static readonly ConditionalWeakTable<ShipDefinition, PreparedShipAssets> Assets = new();

    public static void Prepare(IReadOnlyList<ShipDefinition> definitions)
    {
        GamePlayProvider.PrepareShips();
        for (var index = 0; index < definitions.Count; index++)
        {
            var definition = definitions[index];
            if (Assets.TryGetValue(definition, out _)) continue;
            var texture = ResourceLoader.Load<Texture2D>(definition.TexturePath)
                ?? throw new InvalidOperationException("Texture unavailable: " + definition.TexturePath);
            var collider = new Vector2[definition.ColliderPoints.Count];
            for (var i = 0; i < collider.Length; i++) collider[i] = definition.ColliderPoints[i];
            Assets.Add(definition, new PreparedShipAssets(texture, collider));
        }
    }

    internal static PreparedShipAssets Get(ShipDefinition definition) =>
        Assets.TryGetValue(definition, out var assets) ? assets :
            throw new InvalidOperationException("Ship assets have not been prepared: " + definition.Name);
}
