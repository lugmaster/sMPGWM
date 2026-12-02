using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.NetworkSystem;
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
        var category = tools ? "tool_fixture" : "weapon_fixture";
        var capacity = GetNode<Control>("Capacity");
        capacity.TooltipText = tools ? "Free tool slots / fixture capacity" : "Free weapon slots / fixture capacity";
        capacity.GetNode<TextureRect>("Icon").Texture = ItemIconResolver.Category(GameplayDefinitions.Current.ItemCategories.GetById(category));
        GetNode<Label>("Groups/Header/ItemLabel").Text = tools ? "Tool" : "Weapon";
    }

    private bool Accepts(EquipmentSlotDefinition slot) => _tools ? slot.IsToolSlot : slot.IsWeaponSlot;

    internal void Render(IReadOnlyList<EquipmentSlotDefinition> definitions, EquipmentSnapshot snapshot)
    {
        var capacity = _tools ? snapshot.MaxToolSlots : snapshot.MaxWeaponSlots;
        var free = _tools ? snapshot.FreeToolSlots : snapshot.FreeWeaponSlots;
        _capacity.Text = $"{free}/{capacity}";
        BuildBindings(definitions, snapshot);
        var emptyShown = false;
        _slots.Render(_bindings, (icon, binding) =>
        {
            icon.Visible = capacity > 0 && (binding.Entity != null || !emptyShown && free > 0);
            if (icon.Visible && binding.Entity == null) emptyShown = true;
        });
        _slots.Visible = capacity > 0;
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
            row.First.Disabled = row.Second.Disabled = network == null || network.WeaponGroupRequestPending;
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
            First.Disabled = Second.Disabled = false;
            if (result is TransferResult.Success or TransferResult.NoChange) return;
            First.SetPressedNoSignal(Primary);
            Second.SetPressedNoSignal(Secondary);
            View.TooltipText = "Fire groups rejected: " + result;
        }
    }
}
