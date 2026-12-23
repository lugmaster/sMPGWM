using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.UiSystem.HudSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.UiSystem.Items;
using sMPGWM.Scripts.UtilitySystem.UiComponents;

namespace sMPGWM.Scripts.UiSystem.OverlayMenuSystem.InventoryMenu;

public partial class FixtureEquipmentPanel : VBoxContainer
{
    private ItemGrid _slots = null!;
    private Label _capacity = null!;
    private VBoxContainer _groups = null!;
    private ItemCellBinding[] _bindings = Array.Empty<ItemCellBinding>();
    private readonly List<GroupRow> _groupRows = new();
    private bool _tools;
    private readonly List<ClickableIcon> _consumables = new();
    private Label _mounts = null!;
    private CheckBox _attackNeutral = null!, _attackAllied = null!;
    private Label _weaponPower = null!;
    private NetworkManager? _network;
    private ShipRuntime? _runtime;
    private TargetCategories? _shownPermissions;
    private bool? _shownPower;
    internal IReadOnlyList<ClickableIcon> ConsumableCells => _consumables;
    internal IReadOnlyList<ClickableIcon> Cells => _slots.Cells;

    public override void _Ready()
    {
        _slots = GetNode<ItemGrid>("Slots");
        _capacity = GetNode<Label>("Capacity/Value");
        _groups = GetNode<VBoxContainer>("Groups");
    }

    internal void Configure(bool tools)
    {
        _tools = tools;
        var category = tools ? "tool_fixture" : "medium_weapon";
        var capacity = GetNode<Control>("Capacity");
        capacity.TooltipText = tools ? "Free tool slots / fixture capacity" : "Free weapon mounts / total mounts";
        capacity.GetNode<TextureRect>("Icon").Texture = ItemIconResolver.Category(GameplayDefinitions.Current.ItemCategories.FirstForKind(category));
        _mounts = new Label { HorizontalAlignment = HorizontalAlignment.Center, ThemeTypeVariation = "Subheading" };
        AddChild(_mounts);
        MoveChild(_mounts, _slots.GetIndex());
        _slots.SizeFlagsHorizontal = SizeFlags.ShrinkCenter;
        _groups.Visible = !tools;
        if (!tools)
        {
            AddChild(new HSeparator());
            _weaponPower = new Label { Name = "WeaponPower", HorizontalAlignment = HorizontalAlignment.Center };
            AddChild(_weaponPower);
            var permissions = new HBoxContainer { Name = "Permissions", Alignment = BoxContainer.AlignmentMode.Center };
            AddChild(permissions);
            _attackNeutral = AddPermission(permissions, "AttackNeutral", "Attack neutral", TargetCategories.Neutral);
            _attackAllied = AddPermission(permissions, "AttackAllied", "Attack allied", TargetCategories.Allied);
            return;
        }
        AddChild(new Label { Text = "Consumables", ThemeTypeVariation = "SectionTitle", HorizontalAlignment = HorizontalAlignment.Center });
        var cells = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        cells.AddThemeConstantOverride("separation", 8);
        AddChild(cells);
        for (var i = 0; i < ToolSlotPolicy.MaxSlots; i++)
        {
            var cell = HudProvider.CreateClickableIcon();
            cell.IconSize = IconSize.Medium;
            cell.Visible = false;
            cells.AddChild(cell);
            _consumables.Add(cell);
        }
        AddChild(new Label
        {
            Text = "Drag a stack here to equip its type. Drag an equipped icon to the hotbar. Right-click to unequip.",
            HorizontalAlignment = HorizontalAlignment.Center,
            AutowrapMode = TextServer.AutowrapMode.WordSmart
        });
    }

    private CheckBox AddPermission(HBoxContainer parent, string name, string text, TargetCategories category)
    {
        var box = new CheckBox
        {
            Name = name, Text = text, Disabled = true,
            TooltipText = $"Allow direct fire and stray shots to damage {category.ToString().ToLowerInvariant()} ships and stations."
        };
        box.Toggled += enabled =>
        {
            _network?.SendWeaponSetting(category, enabled);
            // Only show a change of protection once the host confirms it.
            box.SetPressedNoSignal((_shownPermissions.GetValueOrDefault() & category) != 0);
        };
        parent.AddChild(box);
        return box;
    }

    internal void BindWeaponSettings(NetworkManager? network)
    {
        if (_runtime != null) _runtime.Changed -= RefreshWeaponSettings;
        _network = network;
        _runtime = network?.GameWorld?.LocalParticipant?.ControlledShip?.ShipRuntime;
        _attackNeutral.Disabled = _attackAllied.Disabled = _runtime == null;
        _shownPermissions = null;
        _shownPower = null;
        if (_runtime == null) return;
        _runtime.Changed += RefreshWeaponSettings;
        RefreshWeaponSettings();
    }

    private void RefreshWeaponSettings()
    {
        if (_runtime == null) return;
        var permissions = _runtime.AttackPermissions;
        if (_shownPermissions != permissions)
        {
            _shownPermissions = permissions;
            _attackNeutral.SetPressedNoSignal((permissions & TargetCategories.Neutral) != 0);
            _attackAllied.SetPressedNoSignal((permissions & TargetCategories.Allied) != 0);
        }
        if (_shownPower == _runtime.WeaponSystemsEnabled) return;
        _shownPower = _runtime.WeaponSystemsEnabled;
        _weaponPower.Text = _runtime.WeaponSystemsEnabled ? "Weapon systems on" : "Weapon systems off";
    }

    public override void _ExitTree()
    {
        if (_runtime != null) _runtime.Changed -= RefreshWeaponSettings;
    }

    internal void RenderConsumables(EquipmentSnapshot snapshot, InventorySnapshot inventory)
    {
        var count = snapshot.EquippedConsumables.Count;
        for (var i = 0; i < _consumables.Count; i++)
        {
            var cell = _consumables[i];
            cell.Visible = i < count + snapshot.FreeToolSlots;
            if (!cell.Visible) { cell.Binding = null; continue; }
            var id = i < count ? snapshot.EquippedConsumables[i] : "";
            cell.Binding = ItemCellBinding.Consumable(id, snapshot.Revision);
            cell.DisplayModulate = cell.Modulate = Colors.White;
            if (id == "")
            {
                cell.SetDisplay(null, new IconDisplayData("Equip a consumable type from cargo"));
                continue;
            }
            long quantity = 0;
            for (var slot = 0; slot < inventory.Slots.Count; slot++)
                if (inventory.Slots[slot] is { } item && item.DefinitionId == id) quantity += item.Count;
            var definition = GameplayDefinitions.Current.Items.GetById(id);
            cell.SetDisplay(ItemIconResolver.Item(definition), ItemDisplayFormatter.Create(id, quantity),
                ItemCellAppearance.For(definition));
            if (quantity == 0) cell.DisplayModulate = cell.Modulate = new Color(.6f, .6f, .6f);
        }
    }

    private bool Accepts(EquipmentSlotDefinition slot) => _tools ? slot.IsToolSlot : slot.IsWeaponSlot;

    internal void Render(IReadOnlyList<EquipmentSlotDefinition> definitions, EquipmentSnapshot snapshot)
    {
        var capacity = _tools ? snapshot.MaxToolSlots : snapshot.MaxWeaponSlots;
        var free = _tools ? snapshot.FreeToolSlots : snapshot.FreeWeaponSlots;
        _capacity.Text = $"{free}/{capacity}";
        BuildBindings(definitions, snapshot);
        _mounts.Text = _tools ? "Mining    Repair" :
            WeaponSlotPolicy.HasHeavyUpgrade(snapshot.Slots) ? "Medium    Heavy" : "Medium    Light";
        _slots.Render(_bindings, static (icon, _) => icon.Visible = true);
        _slots.Visible = true;
    }

    internal async Task PrepareAsync(IReadOnlyList<EquipmentSlotDefinition> definitions, EquipmentSnapshot snapshot, Func<Task> yield)
    {
        BuildBindings(definitions, snapshot);
        await _slots.PrepareAsync(_bindings, static (_, _) => { }, yield);
    }

    private void BuildBindings(IReadOnlyList<EquipmentSlotDefinition> definitions, EquipmentSnapshot snapshot)
    {
        var count = 0;
        foreach (var definition in definitions)
            if (Accepts(definition)) count++;
        if (_bindings.Length != count) _bindings = new ItemCellBinding[count];
        var index = 0;
        for (var slot = 0; slot < definitions.Count; slot++)
            if (Accepts(definitions[slot]))
                _bindings[index++] = ItemCellBinding.Equipment(definitions[slot].Key, snapshot.Slots[slot], snapshot.Revision);
    }

    internal void RenderGroups(IReadOnlyList<EquipmentSlotDefinition> definitions, EquipmentSnapshot snapshot, NetworkManager? network)
    {
        var index = 0;
        for (var i = 0; i < definitions.Count; i++)
        {
            if (!Accepts(definitions[i]) || snapshot.Slots[i] is not { } item) continue;
            if (!snapshot.WeaponGroupConfiguration.TryGetBinding(i, item.Id, out var membership)) continue;
            if (index == _groupRows.Count)
            {
                var view = GD.Load<PackedScene>("res://scenes/ui/base/labeled_button_pair.tscn").Instantiate<HBoxContainer>();
                _groups.AddChild(view);
                _groupRows.Add(new GroupRow(view));
            }
            var row = _groupRows[index++];
            row.Network = network;
            row.Slot = i;
            row.ItemId = checked((long)item.Id.Value);
            row.Revision = snapshot.Revision;
            row.Primary = membership.Primary;
            row.Secondary = membership.Secondary;
            row.View.Show();
            row.View.TooltipText = "";
            row.Label.Text = item.ItemDefinition.DisplayName;
            row.First.SetPressedNoSignal(membership.Primary);
            row.Second.SetPressedNoSignal(membership.Secondary);
            row.Blocked = snapshot.WeaponGroupConfiguration.BlockedGroups(snapshot.Slots, i);
            row.RefreshButtons();
            var hint = snapshot.WeaponGroupConfiguration.SharedGroups != 0 && item.ItemDefinition is WeaponItemDefinition weapon
                ? $"Matching {weapon.Archetype} pair  +{ItemDisplayFormatter.FormatStat(weapon.SetBonusPercent)}% damage at the slower fire rate."
                : "Only light or medium weapons of the same archetype can share a fire group.";
            row.First.TooltipText = row.Second.TooltipText = hint;
        }
        for (; index < _groupRows.Count; index++)
        {
            _groupRows[index].Network = null;
            _groupRows[index].View.Hide();
        }
    }

    internal sealed class GroupRow
    {
        internal readonly HBoxContainer View;
        internal readonly Label Label;
        internal readonly CheckButton First;
        internal readonly CheckButton Second;
        internal NetworkManager? Network;
        internal int Slot;
        internal long ItemId;
        internal long Revision;
        internal bool Primary;
        internal bool Secondary;
        internal int Blocked;

        internal void RefreshButtons()
        {
            var unavailable = Network == null || Network.WeaponGroupRequestPending;
            First.Disabled = unavailable || (Blocked & 1) != 0;
            Second.Disabled = unavailable || (Blocked & 2) != 0;
        }

        internal GroupRow(HBoxContainer view)
        {
            View = view;
            Label = view.GetNode<Label>("Label");
            First = view.GetNode<CheckButton>("FirstButton");
            Second = view.GetNode<CheckButton>("SecondButton");
            First.Toggled += Change;
            Second.Toggled += Change;
        }

        private void Change(bool unused)
        {
            if (Network == null) return;
            First.Disabled = Second.Disabled = true;
            var result = Network.RequestWeaponGroups(Slot, ItemId, Revision, First.ButtonPressed, Second.ButtonPressed);
            if (result == TransferResult.Pending || !IsInstanceValid(View)) return;
            RefreshButtons();
            if (result is TransferResult.Success or TransferResult.NoChange) return;
            First.SetPressedNoSignal(Primary);
            Second.SetPressedNoSignal(Secondary);
            View.TooltipText = "Fire groups rejected: " + result;
        }
    }
}
