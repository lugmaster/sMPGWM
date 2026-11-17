using sMPGWM.Scripts.WeaponSystem;

namespace sMPGWM.Scripts.ShipSystem;

internal readonly record struct PreparedShotAdmission(ShipWeaponController.Binding Binding, long Tick, double EnergyCost);
