using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using Godot;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.UiSystem.HudSystem;
using sMPGWM.Scripts.UiSystem.Items;
using sMPGWM.Scripts.UtilitySystem.UiComponents;

namespace sMPGWM.Scripts.UiSystem.OverlayMenuSystem.InventoryMenu;

public partial class EquipmentContainer : TabContainer
{
    private readonly List<ClickableIcon> _cells = new();
    private GridContainer _shipSlots = null!;
    private FixtureEquipmentPanel _weapons = null!;
    private FixtureEquipmentPanel _tools = null!;
    internal ShipStatsPanel Stats { get; private set; } = null!;
    internal IReadOnlyList<ClickableIcon> Cells => _cells;
    internal IReadOnlyList<ClickableIcon> ConsumableCells => _tools.ConsumableCells;

    internal void RenderConsumables(EquipmentSnapshot snapshot, InventorySystem.InventorySnapshot inventory) =>
        _tools.RenderConsumables(snapshot, inventory);
    internal event Action<ClickableIcon>? CellCreated;
    internal event Action? ViewChanging;

    internal bool IsToolbarControl(Control control) => control == GetTabBar() || GetTabBar().IsAncestorOf(control);

    public override void _Ready()
    {
        _shipSlots = GetNode<GridContainer>("Ship");
        _weapons = GetNode<FixtureEquipmentPanel>("Weapons");
        _tools = GetNode<FixtureEquipmentPanel>("Tools");
        Stats = GetNode<ShipStatsPanel>("Stats");
        _weapons.Configure(false);
        _tools.Configure(true);
        SetTabIcon(0, IconsOne.Travel.SpaceshipJetShooter.IconTexture);
        SetTabIcon(1, ItemIconResolver.Category(GameplayDefinitions.Current.ItemCategories.GetById("light_weapon")));
        SetTabIcon(2, ItemIconResolver.Category(GameplayDefinitions.Current.ItemCategories.GetById("mining_lasers")));
        SetTabIcon(3, IconsOne.Travel.PersonPeopleThree.IconTexture);
        SetTabIcon(4, IconsOne.Software.StatisticsStatsGraphsBars.IconTexture);
        for (var index = 0; index < GetTabCount(); index++) SetTabIconMaxWidth(index, 14);
        TabChanged += OnTabChanged;
    }

    internal void RenderGroups(IReadOnlyList<EquipmentSlotDefinition> definitions, EquipmentSnapshot snapshot, NetworkManager? network)
    {
        _weapons.RenderGroups(definitions, snapshot, network);

    }

    private void OnTabChanged(long index)
    {
        ViewChanging?.Invoke();
        foreach (var cell in _cells) cell.DismissTooltip();
    }

    internal void Render(IReadOnlyList<EquipmentSlotDefinition> definitions, EquipmentSnapshot snapshot, ItemVisuals visuals)
    {
        _weapons.Render(definitions, snapshot);
        _tools.Render(definitions, snapshot);
        var weaponIndex = 0;
        var toolIndex = 0;
        var upgraded = WeaponSlotPolicy.HasHeavyUpgrade(snapshot.Slots);
        for (var index = 0; index < definitions.Count; index++)
        {
            var definition = definitions[index];
            EnsureCell(definition, index, weaponIndex, toolIndex);
            var icon = _cells[index];
            icon.IconSize = IconSize.Compact;
            if (!definition.IsFixtureSlot)
                icon.Binding = ItemCellBinding.Equipment(definition.Key, snapshot.Slots[index], snapshot.Revision);
            var heavy = definition.Key == "weapon_2" && upgraded;
            var label = heavy ? "Heavy weapon" : definition.DisplayName;
            visuals.Apply(icon, snapshot.Slots[index], label);
            if (snapshot.Slots[index] == null && (definition.IsFixtureSlot || definition.AcceptedCategory == "hightech_slot"))
            {
                var category = definition.IsWeaponSlot
                    ? weaponIndex == 0 ? "medium_weapon" : heavy ? "heavy_weapon" : "light_weapon"
                    : definition.AcceptedCategory;
                var texture = ItemIconResolver.Category(GameplayDefinitions.Current.ItemCategories.GetById(category));
                icon.SetDisplay(texture, new IconDisplayData(label));
                icon.DisplayModulate = icon.Modulate = new Color(.65f, .8f, 1f, .5f);
            }
            if (definition.IsWeaponSlot) weaponIndex++;
            else if (definition.IsToolSlot) toolIndex++;
        }
    }

    internal async Task PrepareAsync(IReadOnlyList<EquipmentSlotDefinition> definitions, EquipmentSnapshot snapshot,
        ItemVisuals visuals, Func<Task> yield)
    {
        await _weapons.PrepareAsync(definitions, snapshot, yield);
        await yield();
        await _tools.PrepareAsync(definitions, snapshot, yield);
        await yield();
        var weaponIndex = 0;
        var toolIndex = 0;
        var slice = Stopwatch.GetTimestamp();
        for (var index = 0; index < definitions.Count; index++)
        {
            var definition = definitions[index];
            EnsureCell(definition, index, weaponIndex, toolIndex);
            if (definition.IsWeaponSlot) weaponIndex++;
            else if (definition.IsToolSlot) toolIndex++;
            if (Stopwatch.GetElapsedTime(slice).TotalMilliseconds < 4) continue;
            await yield();
            slice = Stopwatch.GetTimestamp();
        }
        Render(definitions, snapshot, visuals);
    }

    private void EnsureCell(EquipmentSlotDefinition definition, int index, int weaponIndex, int toolIndex)
    {
        if (index != _cells.Count) return;
        if (definition.IsWeaponSlot) _cells.Add(_weapons.Cells[weaponIndex]);
        else if (definition.IsToolSlot) _cells.Add(_tools.Cells[toolIndex]);
        else
        {
            var cell = HudProvider.CreateClickableIconWithLabel();
            cell.LabelText = definition.DisplayName;
            _cells.Add(cell.Cell);
            _shipSlots.AddChild(cell);
            if (definition.AcceptedCategory == "hightech_slot")
            {
                cell.GetNode<Label>("%Label").AddThemeColorOverride("font_color", new Color(.45f, .92f, 1f));
                _shipSlots.MoveChild(cell, definition.Key == "hightech_slot_1" ? 0 : 1);
            }
        }
        CellCreated?.Invoke(_cells[index]);
    }
}
