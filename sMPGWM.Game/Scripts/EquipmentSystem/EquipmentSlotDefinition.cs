using System;
using System.Collections.Generic;
using sMPGWM.Scripts.ItemSystem;

namespace sMPGWM.Scripts.EquipmentSystem;

public sealed record EquipmentSlotDefinition(string Key, string DisplayName, string AcceptedCategory)
{
    public bool IsWeaponSlot => AcceptedCategory == "weapon" || WeaponSlotPolicy.IsWeaponCategory(AcceptedCategory);
    public bool IsToolSlot => ToolSlotPolicy.IsToolCategory(AcceptedCategory);
    public bool IsFixtureSlot => IsWeaponSlot || IsToolSlot;
    internal string ComponentCategory => HullItemDefinition.IsHullCategory(AcceptedCategory) ? "hull" : AcceptedCategory;
    public bool Accepts(string categoryId) => AcceptedCategory switch
    {
        "weapon" => WeaponSlotPolicy.IsWeaponCategory(categoryId),
        "hull" => HullItemDefinition.IsHullCategory(categoryId),
        _ => AcceptedCategory == categoryId
    };

    public static IReadOnlyList<EquipmentSlotDefinition> Defaults { get; } =
        Array.AsReadOnly(new[]
        {
            new EquipmentSlotDefinition("engine", "Engine", "engine"),
            new EquipmentSlotDefinition("hull", "Hull", "hull"),
            new EquipmentSlotDefinition("shield_generator", "Shield Generator", "shield_generator"),
            new EquipmentSlotDefinition("reactor", "Reactor", "reactor"),
            new EquipmentSlotDefinition("battery", "Battery", "battery"),
            new EquipmentSlotDefinition("hightech_slot_1", "High-tech 1", "hightech_slot"),
            new EquipmentSlotDefinition("hightech_slot_2", "High-tech 2", "hightech_slot"),
            new EquipmentSlotDefinition("weapon_1", "Medium weapon", "weapon"),
            new EquipmentSlotDefinition("weapon_2", "Light weapon", "weapon"),
            new EquipmentSlotDefinition("radar_scanner", "Radar Scanner", "radar_scanner"),
            new EquipmentSlotDefinition("tool_fixture", "Tool Fixture", "tool_fixture"),
            new EquipmentSlotDefinition("tool_1", "Mining Laser", "mining_lasers"),
            new EquipmentSlotDefinition("tool_2", "Repair Laser", "repairing_lasers")
        });
}
