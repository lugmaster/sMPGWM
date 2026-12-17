using System;
using Godot;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.UtilitySystem.UiComponents;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Scripts.UiSystem.HudSystem;

internal sealed class ActiveEffectList
{
    private readonly VBoxContainer _section;
    private readonly GridContainer _grid;
    private readonly GameplayCatalogues _data;
    private readonly AbilityDefinition? _cloak;
    private readonly AbilityDefinition? _block;
    private readonly Slot[] _slots = new Slot[ShipRuntime.MaxBehaviours + 2];
    private int _count;

    internal ActiveEffectList(VBoxContainer section, GameplayCatalogues data)
    {
        _section = section;
        _grid = section.GetNode<GridContainer>("ActiveEffects");
        _data = data;
        foreach (var ability in data.AbilityDefinitions.All)
        {
            var effect = data.Effects.GetById(ability.EffectId);
            if (effect is CloakEffect) _cloak ??= ability;
            if (effect is ShieldBlockEffect) _block ??= ability;
        }
    }

    internal void Refresh(NetworkManager? network, ShipController? ship)
    {
        var previous = _count;
        _count = 0;
        if (network != null && ship?.ShipRuntime is { IsAlive: true } state)
        {
            var tick = network.AbilityPresentationTick(state.AuthoritativeTick);
            var active = state.ActiveBehaviours;
            for (var i = 0; i < active.Count; i++)
            {
                var instance = active[i];
                if (instance.Suppressed) continue;
                var deadline = instance.IsSourceBound ? instance.FadeDeadline : instance.Deadline;
                if (deadline > 0 && deadline <= tick) continue;
                if (instance.Source.Kind == BehaviourSourceKind.Cloud && deadline == 0)
                    deadline = CloudDeadline(network.GameWorld, ship, instance.DefinitionId, tick);
                Add(_data.Behaviours.GetById(instance.DefinitionId), deadline, instance.IsSourceBound, instance.FadeDeadline > 0);
            }

            if (state.IsCloaked && _cloak != null) Add(_cloak, 0);
            if (state.Hightech.BlockDeadline > tick && _block != null) Add(_block, state.Hightech.BlockDeadline);
            for (var i = 0; i < _count; i++) _slots[i].UpdateLabel(tick);
        }
        for (var i = _count; i < previous; i++) _slots[i].View.Hide();
        for (var i = previous; i < _count; i++) _slots[i].View.Show();
        if (previous != _count) _section.Visible = _count > 0;
    }

    private long CloudDeadline(GameWorld world, ShipController ship, string id, long tick)
    {
        // Overlapping clouds grant one behaviour until the last covering field ends.
        var deadline = 0L;
        foreach (var area in world.Areas)
        {
            if (area.Deadline <= tick || area.Deadline <= deadline) continue;
            var effect = (CreateAreaEffect)_data.Effects.All[area.Effect];
            if (effect.BehaviourId == id && AreaEffectSimulation.Covers(ship, area, _data.Targeting.GetById(effect.TargetingId)))
                deadline = area.Deadline;
        }
        return deadline;
    }

    private void Add(GameplayDefinition definition, long deadline, bool area = false, bool fading = false)
    {
        for (var i = 0; i < _count; i++)
        {
            var current = _slots[i];
            if (!ReferenceEquals(current.Definition, definition)) continue;
            current.Stacks++;
            current.Deadline = Math.Min(current.Deadline, deadline);
            return;
        }
        var slot = _slots[_count] ??= new Slot(_grid);
        _count++;
        slot.Bind(definition, area, fading);
        slot.Stacks = 1;
        slot.Deadline = deadline;
    }

    private sealed class Slot
    {
        internal readonly IconWithLabel View = HudProvider.CreateIconWithLabel();
        internal GameplayDefinition? Definition { get; private set; }
        internal long Deadline;
        internal int Stacks;
        private readonly TextureRect _icon;
        private readonly Label _label;
        private bool _area;
        private bool _fading;
        private int _shownStacks;
        private long _shownTenths;

        internal Slot(GridContainer grid)
        {
            View.LabelBelow = true;
            View.MouseFilter = Control.MouseFilterEnum.Pass;
            View.AddThemeConstantOverride("separation", 1);
            _icon = View.GetNode<TextureRect>("Icon");
            _icon.CustomMinimumSize = new Vector2(32, 32);
            _label = View.GetNode<Label>("Value");
            _label.CustomMinimumSize = new Vector2(62, 0);
            _label.AddThemeFontSizeOverride("font_size", 13);
            grid.AddChild(View);
        }

        internal void Bind(GameplayDefinition definition, bool area, bool fading)
        {
            if (ReferenceEquals(Definition, definition) && _area == area && _fading == fading) return;
            Definition = definition;
            _area = area;
            _fading = fading;
            _shownStacks = 0;
            var harmful = definition is BehaviourDefinition { Disposition: BehaviourDisposition.Debuff };
            var type = harmful ? "debuff" : "buff";
            var hint = definition is BehaviourDefinition { Stacking.Policy: StackingPolicy.Independent }
                ? "\nThe timer shows when the next stack expires." : "";
            View.TooltipText = $"{definition.DisplayName} ({(area ? "area " : "")}{type})\n{definition.Description}{hint}";
            var texture = (definition.Icon ?? (harmful ? IconsTwo.Lorc.HazardSign : IconsTwo.Lorc.Aura)).IconTexture;
            _icon.Texture = texture;
            _icon.TextureFilter = texture.GetWidth() <= 16 ? CanvasItem.TextureFilterEnum.Nearest : CanvasItem.TextureFilterEnum.Linear;
            _label.Modulate = harmful ? new Color("ff9189") : new Color("78efc0");
        }

        internal void UpdateLabel(long tick)
        {
            const int second = SimulationTiming.StepsPerSecond;
            var remaining = Deadline - tick;
            var tenths = remaining <= 0 ? 0 : remaining > 5 * second
                ? (1 + (remaining - 1) / second) * 10
                : 1 + (remaining - 1) / (second / 10);
            if (_shownTenths == tenths && _shownStacks == Stacks) return;
            _shownTenths = tenths;
            _shownStacks = Stacks;
            var prefix = _fading ? "Fade " : _area ? "Area " : "";
            var text = tenths == 0 ? (_area ? "Area" : "Active") :
                $"{prefix}{tenths / 10d:0.#}s";
            _label.Text = Stacks == 1 ? text : $"{text} ×{Stacks}";
        }
    }
}
