using System;
using System.Collections.Generic;
using Godot;
using sMPGWM.Scripts.ItemSystem;

namespace sMPGWM.Scripts.ShipSystem;

public sealed partial class ShipRuntime
{
    public Vector2 ToolFixturePoint { get; } = new(15, 0);
    public double ToolEnergyConsumption { get; private set; }

    public bool MiningActive { get; private set; }
    public bool RepairActive { get; private set; }
    internal (long Id, long Generation, Transform2D ShipTransform) MiningTarget { get; set; }

    internal void ApplyReplicaTools(bool mining, bool repair)
    {
        MiningActive = mining;
        if (!mining) MiningTarget = default;
        RepairActive = repair;
    }

    internal void ShutDownTools() => SetTools(false, false, 0);

    private void ReconcileTools(ItemEntity?[] slots)
    {
        if (!MiningActive && !RepairActive) return;
        var active = ResolveTools(slots, MiningActive, RepairActive, _equipmentSourceItems);
        SetTools(active.Mining, active.Repair, active.Demand, publish: false);
    }

    internal static (bool Mining, bool Repair, double Demand) ResolveTools(IReadOnlyList<ItemEntity?> slots,
        bool requestMining, bool requestRepair, ItemEntityId?[]? previousItems = null)
    {
        var mining = false;
        var repair = false;
        var demand = 0d;
        for (var i = 0; i < slots.Count; i++)
        {
            if (slots[i] is not { ItemDefinition: ToolItemDefinition tool } item ||
                previousItems != null && previousItems[i] != item.Id) continue;
            if (requestMining && tool is MiningLaserItemDefinition) mining = true;
            else if (requestRepair && tool is RepairingLaserItemDefinition) repair = true;
            else continue;
            demand += tool.EnergyPerSec;
        }
        return (mining, repair, demand);
    }

    internal void SetTools(bool mining, bool repair, double demand, bool publish = true, long? activationTick = null)
    {
        if (!double.IsFinite(demand) || demand < 0) throw new ArgumentOutOfRangeException(nameof(demand));
        if (_disposed) return;
        if (!IsAlive)
        {
            mining = repair = false;
            demand = 0;
        }
        if (ToolEnergyConsumption == demand && MiningActive == mining && RepairActive == repair) return;
        ValidateReloadCancellation();
        var movement = MovementAvailable;
        if (IsCloaked && (mining || repair)) EndCloak(activationTick ?? AuthoritativeTick);
        ApplyReplicaTools(mining, repair);
        ToolEnergyConsumption = demand;
        RefreshPower();
        if (movement != MovementAvailable) ConfigurationRevision = checked(ConfigurationRevision + 1);
        Revision = checked(Revision + 1);
        if (publish) PublishChanges();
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
