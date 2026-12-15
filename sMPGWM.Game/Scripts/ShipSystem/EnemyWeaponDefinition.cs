using sMPGWM.Scripts.ItemSystem;

namespace sMPGWM.Scripts.ShipSystem;

public sealed record EnemyWeaponDefinition(WeaponDeliveryType DeliveryType, EnemyWeaponSupplyMode SupplyMode,
    string PresentationId, string DamageSource, double Damage, double AttackSpeed, double Range,
    double SpreadDegrees, int AmmoCapacity = 0, double ReloadDuration = 0);
