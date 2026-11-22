using System;
using System.Collections.Generic;

namespace sMPGWM.Scripts.EquipmentSystem;

public sealed record EquipmentSlotDefinition(string Key, string DisplayName, string AcceptedCategory)
{
    public bool IsWeaponSlot => AcceptedCategory == "weapon" || WeaponSlotPolicy.GetCost(AcceptedCategory) != 0;
    public bool IsToolSlot => AcceptedCategory == "tool" || ToolSlotPolicy.IsToolCategory(AcceptedCategory);
    public bool IsFixtureSlot => IsWeaponSlot || IsToolSlot;
    public bool Accepts(string categoryId) => AcceptedCategory switch
    {
        "weapon" => WeaponSlotPolicy.GetCost(categoryId) != 0,
        "tool" => ToolSlotPolicy.IsToolCategory(categoryId),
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
            new EquipmentSlotDefinition("weapon_fixture", "Weapon Fixture", "weapon_fixture"),
            new EquipmentSlotDefinition("weapon_1", "Weapon 1", "weapon"),
            new EquipmentSlotDefinition("weapon_2", "Weapon 2", "weapon"),
            new EquipmentSlotDefinition("weapon_3", "Weapon 3", "weapon"),
            new EquipmentSlotDefinition("weapon_4", "Weapon 4", "weapon"),
            new EquipmentSlotDefinition("weapon_5", "Weapon 5", "weapon"),
            new EquipmentSlotDefinition("weapon_6", "Weapon 6", "weapon"),
            new EquipmentSlotDefinition("weapon_7", "Weapon 7", "weapon"),
            new EquipmentSlotDefinition("weapon_8", "Weapon 8", "weapon"),
            new EquipmentSlotDefinition("weapon_9", "Weapon 9", "weapon"),
            new EquipmentSlotDefinition("radar", "Radar", "radar"),
            new EquipmentSlotDefinition("scanner", "Scanner", "scanner"),
            new EquipmentSlotDefinition("tool_fixture", "Tool Fixture", "tool_fixture"),
            new EquipmentSlotDefinition("tool_1", "Tool 1", "tool"),
            new EquipmentSlotDefinition("tool_2", "Tool 2", "tool"),
            new EquipmentSlotDefinition("tool_3", "Tool 3", "tool"),
            new EquipmentSlotDefinition("tool_4", "Tool 4", "tool"),
            new EquipmentSlotDefinition("tool_5", "Tool 5", "tool"),
            new EquipmentSlotDefinition("tool_6", "Tool 6", "tool"),
            new EquipmentSlotDefinition("tool_7", "Tool 7", "tool"),
            new EquipmentSlotDefinition("tool_8", "Tool 8", "tool"),
            new EquipmentSlotDefinition("tool_9", "Tool 9", "tool")
        });
}
