using System;
using System.Collections.Generic;
using System.Text;
using Godot;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.SpaceStationSystem;
using sMPGWM.Scripts.UiSystem.Items;
using sMPGWM.Scripts.UtilitySystem.UiComponents;

namespace sMPGWM.Scripts.UiSystem.OverlayMenuSystem;

public partial class StationUpgradingMenu : VBoxContainer
{
    private readonly ItemVisuals _visuals = new();
    private readonly List<ItemEntity> _candidates = new();
    private readonly List<ModifierRow> _rows = new();
    private PackedScene _slotScene = null!;
    private ClickableIcon _icon = null!;
    private Button _target = null!, _clear = null!, _apply = null!;
    private GridContainer _shards = null!, _dust = null!, _stats = null!;
    private VBoxContainer _modifiers = null!;
    private PopupMenu _picker = null!;
    private Label _status = null!;
    private IInventoryView? _inventory;
    private NetworkManager? _network;
    private SpaceStationInstance? _station;
    private UpgradeSelection? _selection;

    public override void _Ready()
    {
        _slotScene = GD.Load<PackedScene>("res://scenes/ui/base/clickable_icon_with_label.tscn");
        _icon = GetNode<ClickableIcon>("%TargetIcon");
        _target = GetNode<Button>("%SelectTarget");
        _clear = GetNode<Button>("%Clear");
        _apply = GetNode<Button>("%Apply");
        _status = GetNode<Label>("%Remaining");
        _shards = GetNode<GridContainer>("%ShardSlots");
        _dust = GetNode<GridContainer>("%StardustSlots");
        _stats = GetNode<GridContainer>("%Stats");
        _modifiers = GetNode<VBoxContainer>("%ModifierRows");
        _picker = GetNode<PopupMenu>("%Picker");
        _picker.IdPressed += Pick;
        _icon.Pressed += ChooseEquipment;
        _target.Pressed += ChooseEquipment;
        _clear.Pressed += () => Select(null);
        _apply.Pressed += Apply;
        VisibilityChanged += () => { if (!IsVisibleInTree()) _picker.Hide(); };
    }

    internal void Bind(IInventoryView inventory, NetworkManager network, SpaceStationInstance station)
    {
        Unbind();
        _inventory = inventory;
        _network = network;
        _station = station;
        inventory.Changed += CargoChanged;
        network.UpgradeFinished += Finished;
        Select(null);
    }

    internal void Unbind()
    {
        if (_inventory != null) _inventory.Changed -= CargoChanged;
        if (_network != null) _network.UpgradeFinished -= Finished;
        _inventory = null;
        _network = null;
        _station = null;
        _selection = null;
        _candidates.Clear();
        _picker?.Hide();
    }

    public override void _ExitTree() => Unbind();

    private void ChooseEquipment() => Choose(_target, null);

    private void Choose(Control anchor, bool? shard)
    {
        if (_inventory == null || _network?.UpgradePending != false) return;
        _picker.Clear();
        _candidates.Clear();
        foreach (var entry in _inventory.InventorySnapshot.Occupied)
        {
            var item = entry.Entity;
            var definition = item.BaseDefinition;
            string detail;
            if (shard == null)
            {
                if (!_station!.Definition.AllowsUpgrade(definition) || definition.Tier is not { } tier) continue;
                var slots = GameplayDefinitions.Current.EquipmentTiers.GetByTier(tier);
                var remaining = slots.ShardSlots + slots.StardustSlots - item.Upgrades.Count;
                detail = $"Tier {tier}  ·  {remaining} free";
            }
            else
            {
                if ((definition is ShardItemDefinition) != shard || _selection?.Accepts(item) != true) continue;
                detail = $"{item.Quality!.DisplayName}  ·  {EquipmentUpgradeRules.ModifierCount(item.Quality)} mods";
            }
            var index = _candidates.Count;
            _candidates.Add(item);
            _picker.AddIconItem(ItemIconResolver.Item(definition),
                $"{definition.DisplayName}    {detail}    #{entry.Address + 1}", index);
            _picker.SetItemIconMaxWidth(index, 24);
            _picker.SetItemTooltip(index, ItemDisplayFormatter.Create(item).Tooltip);
        }
        if (_candidates.Count == 0)
        {
            _status.Text = shard == null ? "Move eligible equipment into ship cargo first." :
                shard.Value ? "No compatible shards in ship cargo." : "No compatible stardust in ship cargo.";
            return;
        }
        _picker.ResetSize();
        _picker.Popup(new Rect2I((Vector2I)anchor.GetScreenPosition() + new Vector2I(0, (int)anchor.Size.Y), _picker.Size));
    }

    private void Pick(long index)
    {
        if ((ulong)index >= (ulong)_candidates.Count || _network?.UpgradePending != false) return;
        var item = _candidates[(int)index];
        if (item.BaseDefinition is IngredientItemDefinition)
        {
            if (_selection?.Add(item) == true) Rebuild();
        }
        else if (_selection?.Target.Id != item.Id) Select(item);
    }

    private void CargoChanged(InventorySnapshot snapshot)
    {
        if (_inventory == null) return;
        _picker.Hide();
        _candidates.Clear();
        if (_selection == null) return;
        ItemEntity? Find(ItemEntityId id)
        {
            foreach (var item in snapshot.Slots) if (item?.Id == id) return item;
            return null;
        }
        var target = Find(_selection.Target.Id);
        if (target != _selection.Target) { Select(target); return; }
        var removed = false;
        for (var i = _selection.Ingredients.Count - 1; i >= 0; i--)
        {
            var item = _selection.Ingredients[i];
            if (Find(item.Id) == item) continue;
            _selection.Remove(item);
            removed = true;
        }
        if (removed) Rebuild();
    }

    private void Select(ItemEntity? item)
    {
        _selection = item == null ? null : new UpgradeSelection(item);
        _visuals.Apply(_icon, item, "Choose equipment from ship cargo");
        _icon.Text = item == null ? "+" : "";
        _target.Text = item?.ItemDefinition.DisplayName ?? "Choose from cargo";
        _target.TooltipText = item == null ? "Choose equipment from ship cargo" : _icon.TooltipText;
        GetNode<Label>("%Category").Text = item == null ? "" : $"{item.ItemDefinition.CategoryName}  ·  Tier {item.ItemDefinition.Tier}";
        GetNode<Label>("%TargetName").Text = item?.ItemDefinition.DisplayName ?? "No equipment selected";
        Rebuild();
    }

    private static void ClearChildren(Node parent)
    {
        for (var i = parent.GetChildCount() - 1; i >= 0; i--)
        {
            var child = parent.GetChild(i);
            parent.RemoveChild(child);
            child.QueueFree();
        }
    }

    private void Rebuild()
    {
        RenderSlots(_shards, true, _selection?.Tier.ShardSlots ?? 0);
        RenderSlots(_dust, false, _selection?.Tier.StardustSlots ?? 0);
        ClearChildren(_modifiers);
        _rows.Clear();
        if (_selection != null)
            foreach (var option in _selection.Options)
            {
                var row = new ModifierRow(_modifiers, option);
                _rows.Add(row);
                row.Plus.Pressed += () => { _selection.Increment(option); Refresh(); };
                row.Minus.Pressed += () => { _selection.Decrement(option); Refresh(); };
            }
        Refresh();
    }

    private void RenderSlots(GridContainer grid, bool shard, int capacity)
    {
        ClearChildren(grid);
        var title = GetNode<Label>(shard ? "%ShardTitle" : "%StardustTitle");
        title.Visible = _selection != null;
        if (_selection == null) return;
        var count = 0;
        foreach (var installed in _selection.Target.Upgrades)
        {
            if ((installed.Ingredient is ShardItemDefinition) != shard) continue;
            count++;
            var icon = AddSlot(grid, installed.Quality.DisplayName + "\nInstalled");
            icon.SetDisplay(ItemIconResolver.Item(installed.Ingredient),
                new IconDisplayData(ItemDisplayFormatter.InstalledIngredient(installed)),
                ItemCellAppearance.For(installed.Ingredient, installed.Quality));
            icon.Disabled = true;
        }
        foreach (var item in _selection.Ingredients)
        {
            if ((item.BaseDefinition is ShardItemDefinition) != shard) continue;
            count++;
            var quality = item.Quality!;
            var slots = EquipmentUpgradeRules.ModifierCount(quality);
            var icon = AddSlot(grid, $"{quality.DisplayName}\n{slots} {(slots == 1 ? "modifier" : "modifiers")}");
            icon.SetDisplay(ItemIconResolver.Item(item.ItemDefinition),
                new IconDisplayData(ItemDisplayFormatter.Create(item).Tooltip + "\nClick to remove from selection."),
                ItemCellAppearance.For(item));
            icon.Pressed += () =>
            {
                if (_network?.UpgradePending != false || _selection == null) return;
                _selection.Remove(item);
                Rebuild();
            };
            var remove = new Label
            {
                Text = "×", MouseFilter = MouseFilterEnum.Ignore, HorizontalAlignment = HorizontalAlignment.Right
            };
            icon.AddChild(remove);
            remove.SetAnchorsAndOffsetsPreset(LayoutPreset.TopWide);
            remove.OffsetRight = -4;
        }
        title.Text = $"{(shard ? "Shard" : "Stardust")} slots    {count} / {capacity}";
        for (var i = count; i < capacity; i++)
        {
            var icon = AddSlot(grid, shard ? "Add shard" : "Add stardust");
            icon.Text = "+";
            icon.SetDisplay(null, new IconDisplayData("Choose from ship cargo"));
            icon.Pressed += () => Choose(icon, shard);
        }
    }

    private ClickableIcon AddSlot(GridContainer grid, string label)
    {
        var slot = _slotScene.Instantiate<ClickableIconWithLabel>();
        slot.LabelText = label;
        slot.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        grid.AddChild(slot);
        slot.MoveChild(slot.Cell, 0);
        slot.Cell.CustomMinimumSize = new Vector2(76, 48);
        return slot.Cell;
    }

    private void Refresh()
    {
        var pending = _network?.UpgradePending == true;
        var capacity = _selection?.Capacity ?? 0;
        var used = _selection?.Allocated ?? 0;
        var count = $"{used} / {capacity}";
        GetNode<Label>("%Allocation").Text = $"Allocated modifiers    {count}";
        var progress = GetNode<ProgressBar>("%Progress");
        progress.MaxValue = Math.Max(1, capacity);
        progress.Value = used;
        _target.Disabled = _icon.Disabled = pending;
        _clear.Disabled = pending || _selection == null;
        _apply.Disabled = true;
        _apply.Text = pending ? "Applying upgrades..." : $"Apply upgrades ({count})";
        _stats.GetParent<Control>().Visible = _selection != null;
        var cost = GetNode<Label>("%Cost");
        var total = GetNode<Label>("%Capacity");
        if (_selection == null)
        {
            _status.Text = "Choose equipment from ship cargo to see its upgrade slots.";
            total.Text = "";
            cost.Text = "No ingredients selected";
            return;
        }
        total.Text = $"Total modifier capacity    {capacity}";
        var shards = _selection.Count(true);
        var dust = _selection.Ingredients.Count - shards;
        var after = _selection.Target.Upgrades.Count + shards + dust;
        var maximum = _selection.Tier.ShardSlots + _selection.Tier.StardustSlots;
        cost.Text = $"Consumes {shards} {(shards == 1 ? "shard" : "shards")} and {dust} stardust\nSlots after application    {after} / {maximum}";
        foreach (var row in _rows) row.Update(_selection, pending);
        var valid = _selection.TryPreview(out var preview);
        var current = _selection.Target.ItemDefinition;
        UpgradeStatPreview.Render(_stats, current, valid ? preview : current);
        GetNode<Label>("%Summary").Text = Summary(_selection);
        _apply.Disabled = pending || !valid || capacity == 0 || used != capacity;
        _status.Text = !valid ? "These modifiers exceed the item's limits. Adjust your selection." :
            maximum == 0 ? "This equipment tier has no upgrade slots." :
            capacity == 0 && after == maximum ? "All upgrade slots are filled." :
            capacity == 0 ? "Choose an empty slot to insert an ingredient from ship cargo." :
            used == capacity && preview == current ? "No stats change yet. Applying still consumes the ingredients and slots." :
            used == capacity ? "All modifiers allocated. Applying consumes the selected ingredients." :
            $"{capacity - used} modifier {(capacity - used == 1 ? "selection" : "selections")} remaining";
    }

    private static string Summary(UpgradeSelection selection)
    {
        if (selection.Allocated == 0) return "No modifiers selected";
        var totals = new Dictionary<EquipmentModifierDefinition, double>();
        foreach (var row in selection.Options)
        {
            if (row.Amount == 0) continue;
            totals.TryGetValue(row.Modifier, out var value);
            totals[row.Modifier] = value + row.Amount * row.Modifier.TierValues[row.Tier - 1];
        }
        var text = new StringBuilder();
        foreach (var (modifier, amount) in totals)
        {
            if (text.Length != 0) text.Append('\n');
            text.Append(FormatValue(modifier, amount)).Append("  ").Append(GameplayDefinitions.Current.Stats.GetById(modifier.StatId).DisplayName);
        }
        return text.ToString();
    }

    private static string FormatValue(EquipmentModifierDefinition modifier, double value)
    {
        var percent = modifier.Operation == EquipmentModifierOperation.Increased;
        var amount = percent ? value * 100 : value;
        var unit = percent ? "%" : modifier.StatId is "shield_damage" or "armor_penetration" ? " pp" : "";
        return ItemDisplayFormatter.FormatStat(amount, signed: true) + unit;
    }

    private void Apply()
    {
        if (_apply.Disabled || _selection == null || _station == null || _network == null) return;
        if (_network.RequestUpgrade(_station.Id, _selection.Target.Id, _selection.IngredientIds(), _selection.ModifierIndices()))
            Refresh();
        else _status.Text = "Upgrade unavailable. Check your cargo and try again.";
    }

    private void Finished(string error)
    {
        Refresh();
        _status.Text = error.Length == 0 ? "Upgrades applied." : error;
    }

    internal sealed class ModifierRow
    {
        private readonly UpgradeSelection.Option _option;
        private readonly Label _amount;
        internal Button Minus { get; }
        internal Button Plus { get; }

        internal ModifierRow(VBoxContainer parent, UpgradeSelection.Option option)
        {
            _option = option;
            var modifier = option.Modifier;
            var row = new HBoxContainer { Name = $"{modifier.Id}_T{option.Tier}" };
            var stat = GameplayDefinitions.Current.Stats.GetById(modifier.StatId);
            var label = new Label
            {
                Text = $"T{option.Tier}   {stat.DisplayName}",
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
                MouseFilter = MouseFilterEnum.Stop,
                TooltipText = ItemDisplayFormatter.ModifierDescription(modifier, option.Tier)
            };
            var value = new Label { Text = FormatValue(modifier, modifier.TierValues[option.Tier - 1]) };
            Minus = new Button { Name = "Minus", Text = "−", ThemeTypeVariation = "StepButton", CustomMinimumSize = new Vector2(28, 28) };
            Plus = new Button { Name = "Plus", Text = "+", ThemeTypeVariation = "StepButton", CustomMinimumSize = new Vector2(28, 28) };
            _amount = new Label { CustomMinimumSize = new Vector2(44, 0), HorizontalAlignment = HorizontalAlignment.Center };
            parent.AddChild(row);
            row.AddChild(label);
            row.AddChild(value);
            row.AddChild(Minus);
            row.AddChild(_amount);
            row.AddChild(Plus);
        }

        internal void Update(UpgradeSelection selection, bool pending)
        {
            _amount.Text = $"{_option.Amount} / {_option.Capacity}";
            Minus.Disabled = pending || _option.Amount == 0;
            Plus.Disabled = pending || !selection.CanAdd(_option);
        }
    }
}
