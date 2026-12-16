using sMPGWM.Scripts.ItemSystem;

namespace sMPGWM.Scripts.WeaponSystem;

public sealed record WeaponExecutionPlan(WeaponItemDefinition Definition, int Profile,
    float ProjectileSpeed, double FlightDurationTicks);
