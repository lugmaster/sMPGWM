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
    [Export] public PackedScene ShipSlotScene { get; set; } = null!;
    private readonly List<Label?> _itemNames = new();
    private readonly List<ClickableIcon> _cells = new();
    private readonly List<ClickableIcon> _runtimeCells = new();
    private readonly List<AbilityCooldownLabel> _runtimeTimers = new();
    private VBoxContainer _runtimes = null!;
    internal IReadOnlyList<ClickableIcon> RuntimeCells => _runtimeCells;
    private ItemSystem.Hotbar.ItemHotbarController? _runtimeHotbar;
    internal ItemSystem.Hotbar.ItemHotbarController? RuntimeHotbar
    {
        get => _runtimeHotbar;
        set
        {
            _runtimeHotbar = value;
            foreach (var timer in _runtimeTimers) timer.Controller = value;
        }
    }

    private GridContainer _shipSlots = null!;
    private FixtureEquipmentPanel _weapons = null!;
    private FixtureEquipmentPanel _tools = null!;
    private AbilityPanel _abilities = null!;
    internal ShipStatsPanel Stats { get; private set; } = null!;
    internal IReadOnlyList<ClickableIcon> Cells => _cells;
    internal IReadOnlyList<ClickableIcon> ConsumableCells => _tools.ConsumableCells;
    internal IReadOnlyList<ClickableIcon> AbilityCells => _abilities.Cells;

    internal void RenderConsumables(EquipmentSnapshot snapshot, InventorySystem.InventorySnapshot inventory)
    {
        _tools.RenderConsumables(snapshot, inventory);
        _abilities.RenderConsumables(snapshot, _tools.ConsumableCells);
    }

    internal event Action<ClickableIcon>? CellCreated;
    internal event Action? ViewChanging;

    internal bool IsToolbarControl(Control control) => control == GetTabBar() || GetTabBar().IsAncestorOf(control);

    public override void _Ready()
    {
        _shipSlots = GetNode<GridContainer>("Ship");
        _weapons = GetNode<FixtureEquipmentPanel>("Weapons");
        _tools = GetNode<FixtureEquipmentPanel>("Tools");
        Stats = GetNode<ShipStatsPanel>("Stats");
        _abilities = GetNode<AbilityPanel>("Abilities");
        _abilities.CellCreated += cell => CellCreated?.Invoke(cell);
        var scroll = new ScrollContainer { Name = "Runtimes", HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        AddChild(scroll);
        _runtimes = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        scroll.AddChild(_runtimes);
        _runtimes.AddChild(new Label
        {
            Text = "Install runtimes from cargo. Drag a skill to the hotbar or return a ready runtime to an empty cargo slot.",
            AutowrapMode = TextServer.AutowrapMode.WordSmart
        });
        SetTabHidden(GetTabCount() - 1, true);
        _weapons.Configure(false);
        _tools.Configure(true);
        SetTabIcon(0, IconsOne.Travel.SpaceshipJetShooter.IconTexture);
        SetTabIcon(1, ItemIconResolver.Category(GameplayDefinitions.Current.ItemCategories.FirstForKind("light_weapon")));
        SetTabIcon(2, ItemIconResolver.Category(GameplayDefinitions.Current.ItemCategories.FirstForKind("mining_lasers")));
        SetTabIcon(3, IconsOne.Travel.PersonPeopleThree.IconTexture);
        SetTabIcon(4, IconsOne.Software.StatisticsStatsGraphsBars.IconTexture);
        SetTabIcon(5, IconsOne.Software.PowerElectricityBatteryThunderLightningBoltZap.IconTexture);
        for (var index = 0; index < GetTabCount(); index++) SetTabIconMaxWidth(index, 14);
        TabChanged += OnTabChanged;
    }

    internal void BindWeaponSettings(NetworkManager? network) => _weapons.BindWeaponSettings(network);

    internal void RenderGroups(IReadOnlyList<EquipmentSlotDefinition> definitions, EquipmentSnapshot snapshot, NetworkManager? network) =>
        _weapons.RenderGroups(definitions, snapshot, network);

    private void OnTabChanged(long index)
    {
        ViewChanging?.Invoke();
        foreach (var cell in _cells) cell.DismissTooltip();
        foreach (var cell in AbilityCells) cell.DismissTooltip();
    }

    internal void Render(IReadOnlyList<EquipmentSlotDefinition> definitions, EquipmentSnapshot snapshot, ItemVisuals visuals)
    {
        RenderRuntimes(definitions, snapshot, visuals);
        _abilities.Render(definitions, snapshot);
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
            if (!definition.IsFixtureSlot)
            {
                icon.Binding = ItemCellBinding.Equipment(definition.Key, snapshot.Slots[index], snapshot.Revision);
                _itemNames[index]!.Text = snapshot.Slots[index]?.ItemDefinition.DisplayName ?? "Empty";
            }
            var heavy = definition.Key == "weapon_2" && upgraded;
            var label = heavy ? "Heavy weapon" : definition.DisplayName;
            visuals.Apply(icon, snapshot.Slots[index], label);
            if (snapshot.Slots[index] == null && (definition.IsFixtureSlot || definition.AcceptedKind == "hightech_slot"))
            {
                var category = definition.IsWeaponSlot
                    ? weaponIndex == 0 ? "medium_weapon" : heavy ? "heavy_weapon" : "light_weapon"
                    : definition.AcceptedKind;
                var texture = ItemIconResolver.Category(GameplayDefinitions.Current.ItemCategories.FirstForKind(category));
                icon.SetDisplay(texture, new IconDisplayData(label));
                icon.DisplayModulate = icon.Modulate = new Color(.65f, .8f, 1f, .5f);
            }
            if (definition.IsWeaponSlot) weaponIndex++;
            else if (definition.IsToolSlot) toolIndex++;
        }
    }

    private void RenderRuntimes(IReadOnlyList<EquipmentSlotDefinition> definitions, EquipmentSnapshot snapshot, ItemVisuals visuals)
    {
        var count = 0;
        for (var index = 0; index < definitions.Count; index++)
        {
            if (snapshot.Slots[index] is not { } module) continue;
            for (var slot = 0; slot < module.RuntimeSlots.Length; slot++)
            {
                if (count == _runtimeCells.Count)
                {
                    var row = new HBoxContainer();
                    var icon = HudProvider.CreateClickableIcon();
                    icon.IconSize = IconSize.Compact;
                    row.AddChild(icon);
                    row.AddChild(new Label { SizeFlagsHorizontal = SizeFlags.ExpandFill, AutowrapMode = TextServer.AutowrapMode.WordSmart });
                    _runtimes.AddChild(row);
                    var timer = new AbilityCooldownLabel { Controller = RuntimeHotbar };
                    icon.AddChild(timer);
                    _runtimeTimers.Add(timer);
                    _runtimeCells.Add(icon);
                    CellCreated?.Invoke(icon);
                }
                var cell = _runtimeCells[count];
                var runtime = module.RuntimeSlots[slot];
                var key = definitions[index].Key;
                cell.Binding = ItemCellBinding.Runtime(key, module, slot, snapshot.Revision);
                visuals.Apply(cell, runtime, "Install runtime from cargo");
                var parent = cell.GetParent<Control>();
                parent.GetChild<Label>(1).Text = $"{module.ItemDefinition.DisplayName} {slot + 1}\n{runtime?.ItemDefinition.DisplayName ?? "Empty"}";
                parent.Show();
                _runtimeTimers[count].BindRuntime(key, runtime);
                count++;
            }
        }
        for (var i = count; i < _runtimeCells.Count; i++)
        {
            _runtimeCells[i].Binding = null;
            _runtimeCells[i].GetParent<Control>().Hide();
            _runtimeTimers[i].BindRuntime("", null);
        }
        if (count == 0 && CurrentTab == GetTabCount() - 1) CurrentTab = 0;
        SetTabHidden(GetTabCount() - 1, count == 0);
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
        Label? itemName = null;
        if (definition.IsWeaponSlot) _cells.Add(_weapons.Cells[weaponIndex]);
        else if (definition.IsToolSlot) _cells.Add(_tools.Cells[toolIndex]);
        else
        {
            var slot = ShipSlotScene.Instantiate<PanelContainer>();
            slot.GetNode<Label>("Content/SlotName").Text = definition.DisplayName;
            itemName = slot.GetNode<Label>("Content/ItemName");
            _cells.Add(slot.GetNode<ClickableIcon>("Content/Icon"));
            _shipSlots.AddChild(slot);
            if (definition.AcceptedKind == "hightech_slot")
                _shipSlots.MoveChild(slot, definition.Key == "hightech_slot_1" ? 0 : 1);
        }
        _itemNames.Add(itemName);
        CellCreated?.Invoke(_cells[index]);
    }
}
