using System;
using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.CombatSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.ProjectileSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.VfxSystem;
using sMPGWM.Scripts.WeaponSystem;

namespace sMPGWM.Scripts.GameplayDataSystem;

internal sealed record WeaponCatalogues(PresentationCatalogues Presentations,
    DefinitionSet<TurretPresentationDefinition> TurretPresentations,
    DefinitionSet<ProjectileDefinition> Projectiles, DefinitionSet<DamageSourceDefinition> DamageSources,
    DefinitionSet<WeaponArchetypeDefinition> Archetypes)
{
    internal WeaponPresentationDefinition Presentation(string id, WeaponDeliveryType delivery)
    {
        var presentation = Presentations.Weapon(id);
        if (delivery != presentation.DeliveryType)
            throw new ArgumentException($"PresentationId: '{id}' does not support {delivery} delivery.");
        return presentation;
    }

    internal DamageSourceDefinition DamageSource(string id) =>
        DamageSources.TryGetById(id, out var source) ? source :
            throw new ArgumentException($"DamageSource: unknown reference '{id}'.");

    internal (ProjectileDefinition? Projectile, TargetCategories AffectedTargets) ReadProjectile(
        JToken row, WeaponDeliveryType delivery)
    {
        if (delivery == WeaponDeliveryType.HitScan && row["ProjectileId"] != null)
            throw new ArgumentException("ProjectileId: only valid for projectile delivery.");
        var projectile = delivery == WeaponDeliveryType.Projectile
            ? GameplayDefinitionParser.RequiredReference(row, "ProjectileId", Projectiles) : null;
        if (projectile is { BlastRadius: > 0 })
            return (projectile, TargetCategoryParser.Read(row, "AffectedTargets", allowEmpty: true));
        if (row["AffectedTargets"] != null)
            throw new ArgumentException("AffectedTargets: requires a projectile with a blast radius.");
        return (projectile, TargetCategories.None);
    }
}
