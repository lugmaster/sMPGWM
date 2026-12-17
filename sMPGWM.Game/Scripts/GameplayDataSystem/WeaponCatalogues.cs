using System;
using sMPGWM.Scripts.CombatSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.ProjectileSystem;
using sMPGWM.Scripts.VfxSystem;

namespace sMPGWM.Scripts.GameplayDataSystem;

internal sealed record WeaponCatalogues(PresentationCatalogues Presentations,
    DefinitionSet<TurretPresentationDefinition> TurretPresentations,
    DefinitionSet<ProjectileDefinition> Projectiles, DefinitionSet<DamageSourceDefinition> DamageSources)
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

    internal ProjectileDefinition Projectile(string id) =>
        Projectiles.TryGetById(id, out var projectile) ? projectile :
            throw new ArgumentException($"ProjectileId: unknown reference '{id}'.");
}
