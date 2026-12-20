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
                    deadline = CloudDeadline(network.GameWorld, ship, instance, tick);
                Add(_data.Behaviours.GetById(instance.DefinitionId), deadline, instance);
            }

            if (state.IsCloaked && _cloak != null) Add(_cloak, 0);
            if (state.Hightech.BlockDeadline > tick && _block != null) Add(_block, state.Hightech.BlockDeadline);
            for (var i = 0; i < _count; i++) _slots[i].UpdateLabel(tick);
        }
        for (var i = _count; i < previous; i++) _slots[i].View.Hide();
        for (var i = previous; i < _count; i++) _slots[i].View.Show();
        if (previous != _count) _section.Visible = _count > 0;
    }

    private long CloudDeadline(GameWorld world, ShipController ship, in BehaviourInstance instance, long tick)
    {
        var deadline = 0L;
        foreach (var area in world.Areas)
        {
            if (!instance.CoveredBy(area) || area.Deadline <= tick || area.Deadline <= deadline) continue;
            var effect = (CreateAreaEffect)_data.Effects.All[area.Effect];
            if (effect.BehaviourId == instance.DefinitionId &&
                AreaEffectSimulation.Covers(ship, area, _data.Targeting.GetById(effect.TargetingId)))
                deadline = area.Deadline;
        }
        return deadline;
    }

    private void Add(GameplayDefinition definition, long deadline, in BehaviourInstance instance = default)
    {
        var stackGroup = instance.StackGroup;
        for (var i = 0; i < _count; i++)
        {
            var current = _slots[i];
            if (!ReferenceEquals(current.Definition, definition) || current.StackGroup != stackGroup) continue;
            current.Stacks++;
            if (deadline < current.Next.Deadline) current.Next = (deadline, instance.FadeDeadline > 0);
            return;
        }
        var slot = _slots[_count] ??= new Slot(_grid);
        _count++;
        slot.Bind(definition, instance);
        slot.Stacks = 1;
        slot.Next = (deadline, instance.FadeDeadline > 0);
    }

    private sealed class Slot
    {
        internal readonly IconWithLabel View = HudProvider.CreateIconWithLabel();
        internal GameplayDefinition? Definition { get; private set; }
        internal StackIdentity StackGroup { get; private set; }
        internal (long Deadline, bool Fading) Next;
        internal int Stacks;
        private readonly TextureRect _icon;
        private readonly Label _label;
        private readonly Label _source;
        private bool _area;
        private bool _independent;
        private bool _shownFading;
        private int _shownStacks;
        private long _shownTenths;

        internal Slot(GridContainer grid)
        {
            View.LabelBelow = true;
            View.MouseFilter = Control.MouseFilterEnum.Pass;
            View.AddThemeConstantOverride("separation", 1);
            _icon = View.GetNode<TextureRect>("Icon");
            _icon.CustomMinimumSize = new Vector2(32, 32);
            _source = new Label
            {
                Name = "Source", MouseFilter = Control.MouseFilterEnum.Ignore,
                Position = new Vector2(30, 0), Size = new Vector2(14, 16),
                HorizontalAlignment = HorizontalAlignment.Center
            };
            _source.AddThemeFontSizeOverride("font_size", 12);
            _source.AddThemeColorOverride("font_outline_color", Colors.Black);
            _source.AddThemeConstantOverride("outline_size", 3);
            _icon.AddChild(_source);
            _label = View.GetNode<Label>("Value");
            _label.CustomMinimumSize = new Vector2(62, 0);
            _label.AddThemeFontSizeOverride("font_size", 13);
            grid.AddChild(View);
        }

        internal void Bind(GameplayDefinition definition, in BehaviourInstance instance)
        {
            var stackGroup = instance.StackGroup;
            var area = instance.IsSourceBound;
            var independent = instance.Ability?.StackingPolicy.Independent == true;
            if (ReferenceEquals(Definition, definition) && StackGroup == stackGroup && _area == area &&
                _independent == independent) return;
            Definition = definition;
            StackGroup = stackGroup;
            _area = area;
            _independent = independent;
            _shownStacks = 0;
            var harmful = definition is BehaviourDefinition { Disposition: BehaviourDisposition.Debuff };
            var type = harmful ? "debuff" : "buff";
            var hint = independent ? "\nThe timer shows when the next stack expires." : "";
            var source = stackGroup.SourceId == EffectSource.None ? "" : stackGroup.SourceId.ToString();
            _source.Text = source.Length == 0 ? "" : source[..1];
            var suffix = source.Length == 0 ? "" : $" · {source}";
            View.TooltipText = $"{definition.DisplayName} ({(area ? "area " : "")}{type}){suffix}\n{definition.Description}{hint}";
            var texture = (definition.Icon ?? (harmful ? IconsTwo.Lorc.HazardSign : IconsTwo.Lorc.Aura)).IconTexture;
            _icon.Texture = texture;
            _icon.TextureFilter = texture.GetWidth() <= 16 ? CanvasItem.TextureFilterEnum.Nearest : CanvasItem.TextureFilterEnum.Linear;
            _label.Modulate = harmful ? new Color("ff9189") : new Color("78efc0");
        }

        internal void UpdateLabel(long tick)
        {
            const int second = SimulationTiming.StepsPerSecond;
            var remaining = Next.Deadline - tick;
            var tenths = remaining <= 0 ? 0 : remaining > 5 * second
                ? (1 + (remaining - 1) / second) * 10
                : 1 + (remaining - 1) / (second / 10);
            if (_shownTenths == tenths && _shownStacks == Stacks && _shownFading == Next.Fading) return;
            _shownTenths = tenths;
            _shownStacks = Stacks;
            _shownFading = Next.Fading;
            var prefix = Next.Fading ? "Fade " : _area ? "Area " : "";
            var text = tenths == 0 ? (_area ? "Area" : "Active") :
                $"{prefix}{tenths / 10d:0.#}s";
            _label.Text = Stacks == 1 ? text : $"{text} ×{Stacks}";
        }
    }
}
