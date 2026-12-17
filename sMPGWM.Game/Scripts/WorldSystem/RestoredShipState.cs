using System;
using System.Collections.Generic;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.SpaceStationSystem;

namespace sMPGWM.Scripts.WorldSystem;

public sealed record RestoredShipState(EntitySpawnRecord Entity, ItemContainerState? Inventory, ItemContainerState? Equipment,
    ShipRuntimeState Runtime, ShipMovementState Movement)
{
    internal Guid ShipInstanceId { get; init; }
    public StationDockingState Docking { get; init; }
    internal SensorSystem.CloakRadarSample? CloakPing { get; init; }
    public GamePlaySystem.HostileShipAgentState? HostileShipAgentState { get; init; }
    public WeaponGroupConfiguration WeaponGroupConfiguration { get; init; } = WeaponGroupConfiguration.Empty;
    public IReadOnlyList<string> EquippedConsumables { get; init; } = Array.Empty<string>();
    public IReadOnlyList<AbilitySelectionEntry> AbilitySelection { get; init; } = Array.Empty<AbilitySelectionEntry>();
}
