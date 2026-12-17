using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;

namespace sMPGWM.Scripts.WeaponSystem;

internal static class TurretLoadout
{
    internal const int MaxTurrets = 16;

    internal static IReadOnlyList<WeaponItemDefinition> Parse(JToken row, int pointCount, DefinitionSet<ItemDefinition>? items)
    {
        if (pointCount > MaxTurrets) throw new ArgumentException("Too many TurretPoints.");
        if (row["TurretIds"] is null or JArray { Count: 0 }) return Array.Empty<WeaponItemDefinition>();
        if (row["TurretIds"] is not JArray ids || ids.Count != pointCount)
            throw new ArgumentException("TurretIds must assign one turret per TurretPoint.");
        var turrets = new WeaponItemDefinition[ids.Count];
        for (var i = 0; i < ids.Count; i++)
        {
            if (ids[i].Type != JTokenType.String || items == null || !items.TryGetById((string)ids[i]!, out var item) ||
                item is not WeaponItemDefinition { TurretPresentation: not null } turret)
                throw new ArgumentException($"TurretIds[{i}]: unknown turret '{ids[i]}'.");
            turrets[i] = turret;
        }
        return Array.AsReadOnly(turrets);
    }
}
