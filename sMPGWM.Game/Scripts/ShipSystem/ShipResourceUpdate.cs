namespace sMPGWM.Scripts.ShipSystem;

public readonly record struct ShipResourceUpdate(long Revision, double Shield, double Energy,
    long ConfigurationRevision, long Tick, long ShieldDeadline, bool Depleted, bool Protected,
    bool Afterburner, double Health)
{
    public long LastHitRevision { get; init; }
    internal ShieldContact LatestShieldContact { get; init; }
    public TargetCategories AttackPermissions { get; init; }
    public long WeaponReactivationTick { get; init; }
    public double? ShieldRecoveryRestored { get; init; }
    public double ToolEnergyConsumption { get; init; }
    public HightechState Hightech { get; init; }
}
