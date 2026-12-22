using System;
using System.Collections.Generic;
using Godot;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.UiSystem.Items;
using sMPGWM.Scripts.UtilitySystem.UiComponents;

namespace sMPGWM.Scripts.UiSystem.OverlayMenuSystem.InventoryMenu;

public partial class AbilityPanel : ScrollContainer
{
    [Export] public PackedScene CellScene { get; set; } = null!;
    private readonly List<ClickableIcon> _cells = new();
    private Section _equipment = null!, _hightech = null!, _runtimes = null!, _tools = null!, _kits = null!, _drones = null!;
    private Label _hint = null!;
    internal IReadOnlyList<ClickableIcon> Cells => _cells;
    internal event Action<ClickableIcon>? CellCreated;

    public override void _Ready()
    {
        var sections = GetNode<VBoxContainer>("Sections");
        _hint = sections.GetNode<Label>("Hint");
        _equipment = new(sections, "Ship equipment");
        _hightech = new(sections, "High-tech");
        _runtimes = new(sections, "Runtimes");
        _tools = new(sections, "Tools");
        _kits = new(sections, "Kits");
        _drones = new(sections, "Drones");
    }

    internal void Render(IReadOnlyList<EquipmentSlotDefinition> definitions, EquipmentSnapshot snapshot)
    {
        for (var index = 0; index < definitions.Count; index++)
        {
            if (snapshot.Slots[index] is not { } module) continue;
            var slot = definitions[index];
            var item = module.ItemDefinition;
            if (item is ToolItemDefinition)
            {
                var binding = ItemCellBinding.Shortcut(slot.Key, module, snapshot.Revision, slot.DisplayName);
                var cell = AddCell(_tools, binding);
                cell.SetDisplay(ItemIconResolver.Item(item), ItemDisplayFormatter.Create(module));
            }
            var section = slot.IsToolSlot ? _tools : slot.AcceptedCategory == "hightech_slot" ? _hightech : _equipment;
            foreach (var entry in item.Abilities)
                AddAbility(section, slot, module, entry, snapshot.Revision);
            foreach (var runtime in module.RuntimeSlots)
                if (runtime != null) AddAbility(_runtimes, slot, module, runtime.GetAbility(0), snapshot.Revision);
        }
        _equipment.Finish();
        _hightech.Finish();
        _runtimes.Finish();
        _tools.Finish();
        UpdateHint();
    }

    private void AddAbility(Section section, EquipmentSlotDefinition slot, ItemEntity module, AbilitySourceEntry entry, long revision)
    {
        var abilities = GameplayDefinitions.Current.AbilityDefinitions;
        if (!abilities.IsSupported(entry.AbilityId, out _)) return;
        var ability = abilities.GetById(entry.AbilityId);
        var binding = ItemCellBinding.Shortcut(slot.Key, module, revision, ability.DisplayName, ability.Id);
        var cell = AddCell(section, binding);
        var tooltip = $"{ability.DisplayName}\n{slot.DisplayName}  ·  {module.ItemDefinition.DisplayName}\n{ability.Description}";
        if (ability.Activation != ActivationKind.Hold) tooltip += "\n" + ItemDisplayFormatter.AbilityCost(ability, entry);
        cell.SetDisplay(ItemIconResolver.Ability(ability), new IconDisplayData(tooltip));
    }

    internal void RenderConsumables(EquipmentSnapshot snapshot, IReadOnlyList<ClickableIcon> fixtureCells)
    {
        var data = GameplayDefinitions.Current;
        for (var i = 0; i < snapshot.EquippedConsumables.Count; i++)
        {
            var item = data.Items.GetById(snapshot.EquippedConsumables[i]);
            var entry = item.Abilities[0];
            if (!data.AbilityDefinitions.IsSupported(entry.AbilityId, out _)) continue;
            var fixture = fixtureCells[i];
            var section = item.CategoryId == "kit" ? _kits : _drones;
            var binding = ItemCellBinding.Consumable(item.Id, snapshot.Revision, item.DisplayName);
            var cell = AddCell(section, binding);
            var ability = data.AbilityDefinitions.GetById(entry.AbilityId);
            var tooltip = fixture.Display.Tooltip;
            if (ability.DisplayName != item.DisplayName) tooltip += "\n" + ability.DisplayName;
            cell.SetDisplay(fixture.IconTexture, new IconDisplayData(tooltip));
            cell.DisplayModulate = cell.Modulate = fixture.DisplayModulate;
        }
        _kits.Finish();
        _drones.Finish();
        UpdateHint();
    }

    private void UpdateHint()
    {
        _hint.Text = _equipment.Visible || _hightech.Visible || _runtimes.Visible || _tools.Visible || _kits.Visible || _drones.Visible
            ? "Drag an ability to the hotbar, or click it and then click a hotbar slot."
            : "Equip a tool or an item with an ability, install a runtime, or add a kit or drone to the tool fixture.";
    }

    private ClickableIcon AddCell(Section section, ItemCellBinding binding)
    {
        var index = section.Count++;
        if (index == section.Grid.GetChildCount())
        {
            var icon = CellScene.Instantiate<ClickableIcon>();
            section.Grid.AddChild(icon);
            _cells.Add(icon);
            CellCreated?.Invoke(icon);
        }
        var cell = section.Grid.GetChild<ClickableIcon>(index);
        cell.Binding = binding;
        cell.GetNode<Label>("Title").Text = binding.ShortcutName;
        cell.Show();
        return cell;
    }

    private sealed class Section
    {
        private readonly HBoxContainer _view = new() { Visible = false };
        internal readonly GridContainer Grid = new() { Columns = 4, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        internal int Count;
        internal bool Visible => _view.Visible;

        internal Section(VBoxContainer parent, string title)
        {
            parent.AddChild(_view);
            _view.AddChild(new Label
            {
                Text = title, ThemeTypeVariation = "Subheading", CustomMinimumSize = new Vector2(130, 0)
            });
            Grid.AddThemeConstantOverride("h_separation", 0);
            Grid.AddThemeConstantOverride("v_separation", 6);
            _view.AddChild(Grid);
        }

        internal void Finish()
        {
            _view.Visible = Count > 0;
            for (var i = Count; i < Grid.GetChildCount(); i++)
            {
                var cell = Grid.GetChild<ClickableIcon>(i);
                cell.DismissTooltip();
                cell.Binding = null;
                cell.Hide();
            }
            Count = 0;
        }
    }
}
