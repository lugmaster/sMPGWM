using GodotAdvancedLogger.addons.godot_advanced_logger.core;
using System;
using System.Collections.Generic;
using Godot;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem.Hotbar;
using sMPGWM.Scripts.InputSystem;
using sMPGWM.Scripts.UiSystem.Items;
using sMPGWM.Scripts.UiSystem.OverlayMenuSystem.InventoryMenu;
using sMPGWM.Scripts.UtilitySystem.UiComponents;
using ClickableIcon = sMPGWM.Scripts.UtilitySystem.UiComponents.ClickableIcon;


namespace sMPGWM.Scripts.UiSystem.HudSystem.Hotbar;

public partial class HotbarControl : PanelContainer
{
    private static readonly ContextLogger Log = new(nameof(HotbarControl));

    private GridContainer _buttonContainer = null!;
    private bool _isProcessingInput;
    private bool _canEdit;
    private ItemHotbarController? _controller;
    private ItemVisuals? _visuals;
    private readonly Dictionary<string, IconDefinition> _actions = new(StringComparer.Ordinal);
    private ClickableIcon[] _icons = Array.Empty<ClickableIcon>();
    internal ClickableIcon[] Icons => _icons;
    internal event Action<int>? SlotPressed;

    public override void _EnterTree()
    {
        if (Log.IsEnabled(LogLevel.Debug)) Log.Debug("Resolving scene controls.");
        _buttonContainer = GetNode<GridContainer>("%ButtonContainer");
        KeyBindingSettings.BindingsChanged += RefreshShortcuts;
    }

    public override void _Ready()
    {
        ClearButtons();

        if (Log.IsEnabled(LogLevel.Debug)) Log.Debug("Interface ready.");
    }

    internal void SetIcons(IReadOnlyList<IconDefinition> iconDefinitions)
    {
        if (Log.IsEnabled(LogLevel.Debug)) Log.Debug($"Rebuilding hotbar controls: icons={iconDefinitions.Count}.");
        ClearButtons();

        _icons = new ClickableIcon[_controller?.Entries.Count ?? iconDefinitions.Count];
        for (var i = 0; i < _icons.Length; i++)
        {
            var slotIndex = i;
            var icon = i < iconDefinitions.Count
                ? BaseFactory.CreateClickableIcon(iconDefinitions[i])
                : HudProvider.CreateClickableIcon();
            icon.IconSize = IconSize.Medium;

            icon.Pressed += () =>
            {
                if (!icon.Disabled && icon.IsInsideTree()) SlotPressed?.Invoke(slotIndex);
            };
            icon.Disabled = !_isProcessingInput && !_canEdit;

            _icons[i] = icon;
            _buttonContainer.AddChild(icon);
            var shortcut = new Label
            {
                Name = "Shortcut",
                MouseFilter = MouseFilterEnum.Ignore,
                Position = new Vector2(3, 0),
                Size = new Vector2(43, 16),
                ClipText = true
            };
            shortcut.AddThemeFontSizeOverride("font_size", 10);
            shortcut.AddThemeColorOverride("font_outline_color", Colors.Black);
            shortcut.AddThemeConstantOverride("outline_size", 3);
            icon.AddChild(shortcut);
            icon.AddChild(new AbilityCooldownLabel { Name = "Cooldown" });
        }
        RefreshShortcuts();
    }

    private void RefreshShortcuts()
    {
        for (var i = 0; i < _icons.Length && i < ItemHotbarState.PositionCount; i++)
        {
            var action = "Hotbar" + (i + 1);
            if (!InputMap.HasAction(action)) continue;
            var keys = InputMap.ActionGetEvents(action);
            _icons[i].GetNode<Label>("Shortcut").Text = keys.Count == 0 ? "" : KeyBindingSettings.Format(keys[0]);
        }
    }

    private void ClearButtons()
    {
        var children = _buttonContainer.GetChildren();
        _icons = Array.Empty<ClickableIcon>();
        for (var i = children.Count - 1; i >= 0; i--)
        {
            if (children[i] is ClickableIcon child)
            {
                child.Disabled = true;
                child.Binding = null;
                child.SetDisplay(null, new IconDisplayData());
                child.ReleaseFocus();
                _buttonContainer.RemoveChild(child);
                child.QueueFree();
            }
        }
    }
    
    internal void SetGameplayInputEnabled(bool enabled)
    {
        _isProcessingInput = enabled;
        var children = _buttonContainer.GetChildren();
        for (var i = 0; i < children.Count; i++)
        {
            if (children[i] is ClickableIcon child)
                child.Disabled = !_canEdit && (!_isProcessingInput || _controller?.Resolve(i).Available == false);
        }

    }

    internal void SetEditing(bool enabled)
    {
        _canEdit = enabled;
        RefreshRows();
        SetGameplayInputEnabled(_isProcessingInput);
    }

    internal void Bind(ItemHotbarController controller, IReadOnlyList<IconDefinition> actions)
    {
        var keyedActions = new Dictionary<string, IconDefinition>(StringComparer.Ordinal);
        for (var i = 0; i < actions.Count; i++)
            keyedActions.Add(i.ToString(System.Globalization.CultureInfo.InvariantCulture), actions[i]);
        Bind(controller, keyedActions);
    }

    internal void Bind(ItemHotbarController controller, IReadOnlyDictionary<string, IconDefinition> actions)
    {
        Unbind();
        _controller = controller;
        _visuals = new ItemVisuals();
        foreach (var action in actions) _actions.Add(action.Key, action.Value);
        SetIcons(Array.Empty<IconDefinition>());
        controller.Changed += Refresh;
        Refresh();
    }

    internal void Unbind()
    {
        if (_controller != null) _controller.Changed -= Refresh;
        _controller = null;
        _visuals = null;
        _actions.Clear();
        SetEditing(false);
        ClearButtons();
    }

    private void RefreshRows()
    {
        if (_controller == null) return;
        var secondRow = _canEdit;
        for (var i = ItemHotbarState.Columns; i < _icons.Length && !secondRow; i++)
            secondRow = _controller.Entries[i] != null;
        for (var i = ItemHotbarState.Columns; i < _icons.Length; i++)
            _icons[i].Visible = secondRow;
    }

    internal void Refresh()
    {
        if (_controller == null) return;
        RefreshRows();
        var icons = Icons;
        for (var position = 0; position < icons.Length; position++)
        {
            var icon = icons[position];
            icon.Binding = ItemCellBinding.Hotbar(position, _controller.Revision);
            var availability = _controller.Resolve(position);
            icon.GetNode<AbilityCooldownLabel>("Cooldown").BindHotbar(_controller, _controller.Entries[position]);
            icon.Disabled = !_canEdit && (!_isProcessingInput || !availability.Available);
            if (_controller.Entries[position] is ActionHotbarBinding action)
            {
                _actions.TryGetValue(action.ActionKey, out var definition);
                var label = availability.Label == action.ActionKey && int.TryParse(action.ActionKey, out var originalIndex)
                    ? $"Skill {originalIndex + 1}" : availability.Label;
                icon.SetDisplay(definition?.IconTexture, new IconDisplayData(label));
                icon.DisplayModulate = Colors.White;
                icon.Modulate = Colors.White;
            }
            else if (_controller.Entries[position] is EquipmentAbilityHotbarBinding ability)
            {
                var definition = GameplayDefinitions.Current.AbilityDefinitions.GetById(ability.AbilityId);
                var texture = (definition.Icon ?? UtilitySystem.UiComponents.IconsOne.Software.WarningSignCircleQuestionMarkHelp).IconTexture;
                var label = availability.Label;
                if (_controller.TrySource(ability, out var entry, out _))
                    label += $"\n{entry.EnergyCost:0.##} energy    {entry.CooldownMs / 1000:0.##} s";
                icon.SetDisplay(texture, new IconDisplayData(label));
                icon.DisplayModulate = Colors.White;
                icon.Modulate = availability.Available ? Colors.White : new Color(1, 1, 1, .35f);
            }
            else _visuals!.ApplyDefinition(icon, availability.DefinitionId, availability.Quantity, availability.Label,
                availability.Available, _controller.Entries[position] is WeaponHotbarBinding);
            if (_controller.Entries[position] is ToolHotbarBinding tool && _controller.IsToolActive(tool.SlotKey))
                icon.DisplayModulate = icon.Modulate = new Color(.35f, 1f, .72f);
        }
    }

    public override void _ExitTree()
    {
        KeyBindingSettings.BindingsChanged -= RefreshShortcuts;
        Unbind();
    }
    
}
