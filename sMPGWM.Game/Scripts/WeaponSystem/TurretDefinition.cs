using sMPGWM.Scripts.CombatSystem;
using sMPGWM.Scripts.VfxSystem;

namespace sMPGWM.Scripts.WeaponSystem;

public sealed record TurretDefinition(TurretPresentationDefinition TurretPresentation, WeaponPresentationDefinition Presentation,
    string DamageSource, DamageRequest DamageRequest, bool AllowArmorPenetrationModifiers, double AttackSpeed,
    double Range, double EnergyPerShot, double SpreadDegrees = 0);
