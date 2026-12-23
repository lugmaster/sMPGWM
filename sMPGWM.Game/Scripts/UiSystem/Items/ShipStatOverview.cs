using System.Collections.Generic;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.StatSystem;
using sMPGWM.Scripts.UtilitySystem.UiComponents;
using static sMPGWM.Scripts.UiSystem.Items.ItemDisplayFormatter;

namespace sMPGWM.Scripts.UiSystem.Items;

internal sealed class ShipStatOverview
{
    private readonly List<ShipStatRow> _rows = new(48);
    private ShipDefinition? _ship;
    private ShipRuntime? _runtime;
    private EquipmentSnapshot? _equipment;
    private EquipmentStatContribution[] _baseEquipment = [];
    private ResolvedShipStats _stats;
    private InstalledShipConfiguration _configuration;
    private long _sourceRevision;
    private double _energyDemand;
    private double _shieldRegeneration;
    private bool _shieldRecovering;
    private double _shieldEnergyPerPoint;
    private double _shieldDraw;
    private double _firingDemand;
    private bool _boosting;
    private bool _docked;
    private bool _weaponsEnabled;

    internal IReadOnlyList<ShipStatRow> Rows => _rows;
    internal long TooltipSecond => _runtime is { ActiveBehaviours.Count: > 0 }
        ? _runtime.AuthoritativeTick / SimulationTiming.StepsPerSecond : -1;

    internal void Clear()
    {
        _ship = null;
        _runtime = null;
        _equipment = null;
        _baseEquipment = [];
        _rows.Clear();
    }

    internal bool Refresh(ShipDefinition definition, ShipRuntime runtime, EquipmentSnapshot equipment, ShipInputState input)
    {
        var firingDemand = ShipEnergyUsage.FiringDemand(runtime, equipment, input);
        var shieldRegeneration = runtime.ShieldRegenerationPerSecond;
        var shieldDraw = runtime.ShieldRechargeEnergyPerSecond;
        var sameEquipment = ReferenceEquals(_equipment, equipment);
        if (sameEquipment && ReferenceEquals(_ship, definition) && ReferenceEquals(_runtime, runtime) &&
            _stats == runtime.ResolvedShipStats && _configuration == runtime.InstalledShipConfiguration &&
            _sourceRevision == runtime.StatSourceRevision && _energyDemand == runtime.EnergyConsumption &&
            _shieldRegeneration == shieldRegeneration && _shieldDraw == shieldDraw && _shieldEnergyPerPoint == runtime.ShieldEnergyPerPoint &&
            _shieldRecovering == runtime.ShieldRecoveryRestored.HasValue &&
            _firingDemand == firingDemand && _boosting == runtime.AfterburnerActive && _docked == runtime.StationDocked &&
            _weaponsEnabled == runtime.WeaponSystemsEnabled) return false;

        if (!sameEquipment)
            _baseEquipment = EquipmentStatCalculator.CaptureContributions(equipment.Slots, baseValues: true, modifiers: definition.StatModifiers);
        _equipment = equipment;
        _ship = definition;
        _runtime = runtime;
        _stats = runtime.ResolvedShipStats;
        _configuration = runtime.InstalledShipConfiguration;
        _sourceRevision = runtime.StatSourceRevision;
        _energyDemand = runtime.EnergyConsumption;
        _shieldRegeneration = shieldRegeneration;
        _shieldRecovering = runtime.ShieldRecoveryRestored.HasValue;
        _shieldEnergyPerPoint = runtime.ShieldEnergyPerPoint;
        _shieldDraw = shieldDraw;
        _firingDemand = firingDemand;
        _boosting = runtime.AfterburnerActive;
        _docked = runtime.StationDocked;
        _weaponsEnabled = runtime.WeaponSystemsEnabled;
        _rows.Clear();

        ItemEntity? tools = null, radar = null;
        foreach (var item in equipment.Slots)
        {
            switch (item?.ItemDefinition)
            {
                case ToolFixtureItemDefinition: tools = item; break;
                case RadarScannerItemDefinition: radar = item; break;
            }
        }
        var mass = (float)_stats.Mass;
        var massClass = GameplayDefinitions.Current.MassClasses.Resolve(mass, out var next);
        AddShipStat("Ship", ShipStat.HealthCapacity, "health", label: "Max health");
        AddShipStat("Ship", ShipStat.Speed, "speed");
        AddShipStat("Ship", ShipStat.Acceleration, "acceleration", factor: massClass.AccelerationFactor);
        AddShipStat("Ship", ShipStat.RotationSpeed, "rotation_speed", label: "Rotation speed", factor: massClass.RotationFactor);
        AddShipStat("Ship", ShipStat.Mass, "mass", label: "Combined mass");
        if (radar == null)
            _rows.Add(new("Ship", "Radar range", "0", true, "radar_range", ""));
        else
            AddItem("Ship", radar, "radar_range", ((RadarScannerItemDefinition)radar.BaseDefinition).Range,
                ((RadarScannerItemDefinition)radar.ItemDefinition).Range, label: "Radar range");
        _rows.Add(new("Ship", "Mass class", massClass.DisplayName, true, "mass_class", ""));
        _rows.Add(new("Ship", "Next class", next?.DisplayName ?? "—", true, "next_mass_class", ""));
        _rows.Add(new("Ship", "Mass to next class", next == null ? "—" : FormatStat(next.MinMass - mass),
            true, "mass_to_next_class", ""));

        AddShipStat("Defense", ShipStat.Armor, "armor");
        AddShipStat("Defense", ShipStat.ShieldCapacity, "shield", label: "Max shield");
        AddShipStat("Defense", ShipStat.ShieldRegenerationPerSecond, "shield_regeneration_per_second", "/s", "Shield regen");
        AddShipStat("Defense", ShipStat.ShieldRecoveryPerSecond, "shield_recovery_per_second", "/s", "Shield recovery");
        AddShipStat("Defense", ShipStat.EnergyPerShieldPoint, "energy_per_shield_point", label: "Energy per point");
        AddShipStat("Defense", ShipStat.DownTime, "shield_down_time", " ms", "Down time");

        AddShipStat("Energy", ShipStat.EnergyStorage, "energy_storage", label: "Storage");
        AddShipStat("Energy", ShipStat.EnergyProduction, "energy_production", "/s", "Production");
        var current = (_docked ? 0 : _energyDemand + firingDemand) + _shieldDraw;
        _rows.Add(new("Energy", "Consumption", FormatStat(current) + "/s", true, "energy_consumption", "/s", ShipStat.EnergyConsumption));

        AddItem("Fixtures", tools, "tool_slots", (tools?.BaseDefinition as ToolFixtureItemDefinition)?.ToolSlots ?? 0, equipment.MaxToolSlots);

        for (var i = 0; i < equipment.Slots.Count; i++)
        {
            if (equipment.Slots[i] is not { ItemDefinition: WeaponItemDefinition or ToolItemDefinition } item) continue;
            var section = $"{MountLabel(i, equipment)} · {item.ItemDefinition.DisplayName}";
            if (item.ItemDefinition is WeaponItemDefinition weapon)
                AddWeapon(section, item, (WeaponItemDefinition)item.BaseDefinition, weapon, runtime);
            else
                AddTool(section, item, (ToolItemDefinition)item.BaseDefinition, (ToolItemDefinition)item.ItemDefinition);
        }
        return true;
    }

    internal static string MountLabel(int index, EquipmentSnapshot equipment)
    {
        var slot = EquipmentSlotDefinition.Defaults[index];
        return slot.Key == "weapon_2" && WeaponSlotPolicy.HasHeavyUpgrade(equipment.Slots) ? "Heavy weapon" : slot.DisplayName;
    }

    internal string Tooltip(int index, List<TooltipHighlight>? highlights = null) =>
        ShipStatTooltip.Format(_rows[index], GameplayDefinitions.Current, _ship!, _runtime!, _equipment!, _baseEquipment, _firingDemand, highlights);

    private void AddShipStat(string section, ShipStat stat, string id, string unit = "", string? label = null, float factor = 1)
    {
        var available = StatsController.IsAvailable(_stats, _configuration, stat);
        var value = StatsController.GetValue(_stats, stat);
        var display = !available ? "—" : stat switch
        {
            ShipStat.Armor => FormatArmor(value),
            ShipStat.ShieldRegenerationPerSecond => FormatStat(_shieldRegeneration) + unit,
            ShipStat.EnergyPerShieldPoint => FormatStat(_shieldEnergyPerPoint),
            ShipStat.Speed => $"{FormatStat(value)} ({FormatStat(_stats.AfterBurnerSpeed)})",
            ShipStat.Acceleration => $"{FormatStat(_stats.Acceleration * factor)} ({FormatStat(_stats.AfterBurnerAcceleration * factor)})",
            ShipStat.RotationSpeed => FormatStat(_stats.RotationSpeed * factor),
            _ => FormatStat(value) + unit
        };
        _rows.Add(new(section, label ?? GameplayDefinitions.Current.Stats.GetById(id).DisplayName, display, available, id, unit, stat));
    }

    private void AddItem(string section, ItemEntity? item, string id, double baseline, double value,
        string unit = "", ShipStat? stat = null, string? label = null) =>
        _rows.Add(new(section, label ?? GameplayDefinitions.Current.Stats.GetById(id).DisplayName, item == null ? "—" : FormatStat(value) + unit,
            item != null, id, unit, stat, item, baseline));

    private void AddWeapon(string section, ItemEntity item, WeaponItemDefinition basis, WeaponItemDefinition weapon, ShipRuntime runtime)
    {
        var values = runtime.ResolveEquippedWeaponValues(_equipment!, item);
        AddItem(section, item, "weapon_damage", basis.Damage, values.Damage, stat: ShipStat.WeaponDamage);
        AddItem(section, item, "shield_damage", basis.ShieldDamageMultiplier * 100, values.ShieldDamageMultiplier * 100,
            "%", ShipStat.WeaponShieldDamage);
        AddItem(section, item, "hull_damage", basis.HullDamageMultiplier * 100, values.HullDamageMultiplier * 100, "%");
        AddItem(section, item, "armor_penetration", basis.ArmorPenetrationPercent, values.ArmorPenetrationPercent,
            "%", weapon.AllowArmorPenetrationModifiers ? ShipStat.WeaponArmorPenetration : null);
        AddItem(section, item, "attack_speed", basis.AttackSpeed, values.AttackSpeed, "/s", ShipStat.WeaponAttackSpeed);
        AddItem(section, item, "dps", 0, values.SustainedDps, label: "Sustained DPS");
        if (basis.Supply is AmmunitionSupplyDefinition ammo)
        {
            AddItem(section, item, "ammo_capacity", ammo.AmmoCapacity, values.MagazineCapacity);
            AddItem(section, item, "reload_duration", ammo.ReloadDurationMs,
                values.ReloadDurationTicks * 1000d / SimulationTiming.StepsPerSecond, " ms", ShipStat.WeaponReloadDuration);
        }
        else if (basis.Supply is EnergySupplyDefinition energy && weapon.Supply is EnergySupplyDefinition supply)
        {
            AddItem(section, item, "energy_per_shot", energy.EnergyPerShot, supply.EnergyPerShot);
            AddItem(section, item, "firing", 0, supply.EnergyPerShot * values.AttackSpeed, "/s", label: "Firing draw");
        }
        if (weapon.DeliveryType == WeaponDeliveryType.HitScan)
            AddItem(section, item, "range", basis.Range, weapon.Range, label: "Range");
        AddItem(section, item, "spread", basis.SpreadDegrees, weapon.SpreadDegrees, "°", label: "Spread");
        if (basis.Projectile is { } original && weapon.Projectile is { } projectile)
        {
            AddItem(section, item, "projectile_speed", original.Flight.Speed, projectile.Flight.Speed, "/s");
            AddItem(section, item, "projectile_max_lifetime", original.Flight.MaxLifetimeMs, projectile.Flight.MaxLifetimeMs, " ms");
            if (original.BlastRadius > 0)
                AddItem(section, item, "blast_radius", original.BlastRadius, projectile.BlastRadius);
            if (original.Flight.Guidance is { } baseGuidance && projectile.Flight.Guidance is { } guidance)
            {
                AddItem(section, item, "projectile_mobility", baseGuidance.TurnRateDegreesPerSecond,
                    guidance.TurnRateDegreesPerSecond, "°/s", label: "Turn rate");
                AddItem(section, item, "projectile_mobility", baseGuidance.BreakAngleDegrees,
                    guidance.BreakAngleDegrees, "°", label: "Lock break angle");
            }
        }
        AddItem(section, item, "mass", basis.Mass, weapon.Mass);
    }

    private void AddTool(string section, ItemEntity item, ToolItemDefinition basis, ToolItemDefinition tool)
    {
        if (basis is MiningLaserItemDefinition mining && tool is MiningLaserItemDefinition current)
        {
            AddItem(section, item, "mining_impact", mining.Impact, current.Impact, "/s");
            AddItem(section, item, "mining_efficiency", mining.EfficiencyPercent, _runtime!.MiningEfficiency(current.EfficiencyPercent), "%", ShipStat.MiningEfficiency);
        }
        if (basis is RepairingLaserItemDefinition repair && tool is RepairingLaserItemDefinition repairing)
            AddItem(section, item, "repair_rate", repair.Repaired, repairing.Repaired, "/s");
        AddItem(section, item, "tool_energy_consumption", basis.EnergyPerSec, tool.EnergyPerSec, "/s");
        AddItem(section, item, "range", basis.Range, tool.Range, label: "Range");
        var pulseTicks = SimulationTiming.MillisecondsToTicks(tool.PulseInterval * 1000);
        AddItem(section, item, "pulse", basis.PulseInterval, pulseTicks / (double)SimulationTiming.StepsPerSecond, " s", label: "Pulse interval");
        AddItem(section, item, "mass", basis.Mass, tool.Mass);
    }
}
