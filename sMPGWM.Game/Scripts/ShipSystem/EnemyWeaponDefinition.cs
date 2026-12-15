using sMPGWM.Scripts.ItemSystem;

namespace sMPGWM.Scripts.ShipSystem;

public sealed record EnemyWeaponDefinition(WeaponDeliveryType DeliveryType, string PresentationId,
    string DamageSource, double Damage, double AttackSpeed, double Range, double SpreadDegrees,
    int AmmoCapacity, double ReloadDuration);
