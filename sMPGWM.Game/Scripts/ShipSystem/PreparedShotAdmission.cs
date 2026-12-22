using sMPGWM.Scripts.WeaponSystem;

namespace sMPGWM.Scripts.ShipSystem;

internal readonly struct PreparedShotAdmission(in ShipWeaponController.Binding binding, long tick, double energyCost)
{
    internal WeaponRuntimeState State { get; } = binding.State;
    internal long Tick { get; } = tick;
    internal double EnergyCost { get; } = energyCost;
    private readonly double _rate = binding.Values.AttackSpeed;
    private readonly long _reloadTicks = binding.Values.ReloadDurationTicks;

    internal bool CanCommit => State.CanAccept(Tick, _rate);
    internal bool Commit() => State.TryAccept(Tick, _rate, true, _reloadTicks);
}
