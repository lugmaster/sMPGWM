using System;
using System.Collections.Generic;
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
    private readonly List<HBoxContainer> _groupRows = new();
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
        var count = 0;
        foreach (var definition in definitions)
            if (Accepts(definition)) count++;
        if (_bindings.Length != count) _bindings = new ItemCellBinding[count];
        var index = 0;
        for (var slot = 0; slot < definitions.Count; slot++)
            if (Accepts(definitions[slot]))
                _bindings[index++] = ItemCellBinding.Equipment(definitions[slot].Key, snapshot.Slots[slot], snapshot.Revision);
        var emptyShown = false;
        _slots.Render(_bindings, (icon, binding) =>
        {
            icon.Visible = capacity > 0 && (binding.Entity != null || !emptyShown && free > 0);
            if (icon.Visible && binding.Entity == null) emptyShown = true;
        });
        _slots.Visible = capacity > 0;
    }

    internal void RenderGroups(IReadOnlyList<EquipmentSlotDefinition> definitions, EquipmentSnapshot snapshot, NetworkManager? network)
    {
        foreach (var row in _groupRows) { _groups.RemoveChild(row); row.QueueFree(); }
        _groupRows.Clear();
        var scene = GD.Load<PackedScene>("res://scenes/ui/base/labeled_button_pair.tscn");
        for (var i = 0; i < definitions.Count; i++)
        {
            if (!Accepts(definitions[i]) || snapshot.Slots[i] is not { } item) continue;
            if (!snapshot.WeaponGroupConfiguration.TryGetBinding(i, item.Id, out var membership)) continue;
            var slot = i;
            var row = scene.Instantiate<HBoxContainer>();
            _groups.AddChild(row);
            _groupRows.Add(row);
            row.GetNode<Label>("Label").Text = item.ItemDefinition.DisplayName;
            var first = row.GetNode<CheckButton>("FirstButton");
            var second = row.GetNode<CheckButton>("SecondButton");
            first.SetPressedNoSignal(membership.Primary);
            second.SetPressedNoSignal(membership.Secondary);
            first.Disabled = second.Disabled = network == null || network.WeaponGroupRequestPending;
            void Change(bool unused)
            {
                first.Disabled = second.Disabled = true;
                var result = network!.RequestWeaponGroups(slot, checked((long)item.Id.Value), snapshot.Revision, first.ButtonPressed, second.ButtonPressed);
                if (result != TransferResult.Pending && IsInstanceValid(row))
                {
                    first.Disabled = second.Disabled = false;
                    if (result is not (TransferResult.Success or TransferResult.NoChange))
                    {
                        first.SetPressedNoSignal(membership.Primary);
                        second.SetPressedNoSignal(membership.Secondary);
                        row.TooltipText = "Fire groups rejected: " + result;
                    }
                }
            }
            first.Toggled += Change;
            second.Toggled += Change;
        }
    }
}
