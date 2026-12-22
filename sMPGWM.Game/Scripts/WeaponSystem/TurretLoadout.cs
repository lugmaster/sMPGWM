using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.ItemSystem;
using static sMPGWM.Scripts.GameplayDataSystem.GameplayDefinitionParser;

namespace sMPGWM.Scripts.WeaponSystem;

internal static class TurretLoadout
{
    internal const int MaxTurrets = 16;

    internal static IReadOnlyList<TurretDefinition> ParseEnemy(JToken row, int pointCount, WeaponCatalogues weapons)
    {
        if (pointCount > MaxTurrets) throw new ArgumentException("Too many TurretPoints.");
        if (row["Turrets"] is null or JArray { Count: 0 }) return Array.Empty<TurretDefinition>();
        if (row["Turrets"] is not JArray entries || entries.Count != pointCount)
            throw new ArgumentException("Turrets must assign one turret per TurretPoint.");
        var turrets = new TurretDefinition[entries.Count];
        for (var i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            var source = weapons.DamageSource(Text(entry, "DamageSource"));
            var turret = new TurretDefinition(
                RequiredReference(entry, "TurretPresentationId", weapons.TurretPresentations),
                weapons.Presentation(Text(entry, "PresentationId"), WeaponDeliveryType.HitScan),
                source.Id, source.CreateRequest(Number(entry, "Damage")), source.AllowArmorPenetrationModifiers,
                Number(entry, "AttackSpeed"), Number(entry, "Range"), Number(entry, "EnergyPerShot"));
            if (turret.AttackSpeed is <= 0 or > SimulationTiming.StepsPerSecond ||
                turret.Range is <= 0 or > float.MaxValue || turret.EnergyPerShot < 0)
                throw new ArgumentException($"Turrets[{i}]: invalid AttackSpeed, Range or EnergyPerShot.");
            try { WeaponValueResolver.Resolve(turret); }
            catch (InvalidOperationException error) { throw new ArgumentException($"Turrets[{i}]: {error.Message}", error); }
            turrets[i] = turret;
        }
        return Array.AsReadOnly(turrets);
    }

    internal static IReadOnlyList<TurretDefinition> FromItems(IReadOnlyList<WeaponItemDefinition> items)
    {
        if (items.Count == 0) return Array.Empty<TurretDefinition>();
        var turrets = new TurretDefinition[items.Count];
        for (var i = 0; i < turrets.Length; i++)
        {
            var item = items[i];
            turrets[i] = new(item.TurretPresentation!, item.Presentation, item.DamageSource,
                new(item.Damage, item.ShieldDamageMultiplier, item.HullDamageMultiplier, item.ArmorPenetrationPercent),
                item.AllowArmorPenetrationModifiers, item.AttackSpeed, item.Range,
                ((EnergySupplyDefinition)item.Supply).EnergyPerShot, item.SpreadDegrees);
        }
        return Array.AsReadOnly(turrets);
    }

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
