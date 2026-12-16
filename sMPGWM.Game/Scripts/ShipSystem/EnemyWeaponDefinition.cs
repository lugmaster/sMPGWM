using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.VfxSystem;

namespace sMPGWM.Scripts.ShipSystem;

public sealed record EnemyWeaponDefinition(WeaponDeliveryType DeliveryType, EnemyWeaponSupplyMode SupplyMode,
    WeaponPresentationDefinition Presentation, string DamageSource, double Damage, double AttackSpeed, double Range,
    double SpreadDegrees, int AmmoCapacity = 0, double ReloadDuration = 0);
