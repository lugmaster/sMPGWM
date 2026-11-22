using System;
using Godot;

namespace sMPGWM.Scripts.ShipSystem;

public sealed partial class ShipRuntime
{
    public Vector2 ToolFixturePoint { get; } = new(15, 0);
    public double ToolEnergyConsumption { get; private set; }

    internal void SetToolEnergyConsumption(double demand)
    {
        if (!double.IsFinite(demand) || demand < 0) throw new ArgumentOutOfRangeException(nameof(demand));
        if (_disposed) return;
        if (!IsAlive) demand = 0;
        if (ToolEnergyConsumption == demand) return;
        ValidateReloadCancellation();
        var movement = MovementAvailable;
        ToolEnergyConsumption = demand;
        RefreshPower();
        if (movement != MovementAvailable) ConfigurationRevision = checked(ConfigurationRevision + 1);
        Revision = checked(Revision + 1);
        PublishChanges();
    }

    public double Repair(double amount)
    {
        if (!double.IsFinite(amount) || amount < 0) throw new ArgumentOutOfRangeException(nameof(amount));
        if (!IsAlive || ShieldProtectionAvailable || amount == 0) return 0;
        var restored = Math.Min(amount, Health.Capacity - Health.Current);
        if (restored > 0) SetHealthCurrent(Health.Current + restored);
        return restored;
    }
}
