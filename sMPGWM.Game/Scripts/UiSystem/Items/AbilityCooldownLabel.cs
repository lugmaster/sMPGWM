using System;
using Godot;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.ItemSystem.Hotbar;

namespace sMPGWM.Scripts.UiSystem.Items;

internal partial class AbilityCooldownLabel : Label
{
    internal ItemHotbarController? Controller { get; set; }
    private AbilitySource _source;
    private string? _abilityId;
    private ItemEntity? _runtime;
    private long _tenths;

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        HorizontalAlignment = HorizontalAlignment.Center;
        VerticalAlignment = VerticalAlignment.Center;
        MouseFilter = MouseFilterEnum.Ignore;
        AddThemeFontSizeOverride("font_size", 13);
        AddThemeColorOverride("font_outline_color", Colors.Black);
        AddThemeConstantOverride("outline_size", 4);
    }

    internal void BindRuntime(string slot, ItemEntity? runtime)
    {
        _runtime = runtime;
        _source = runtime == null ? default : AbilitySource.Equipment(slot, checked((long)runtime.Id.Value));
        _abilityId = runtime?.GetAbility(0).AbilityId;
        UpdateTime();
    }

    internal void BindHotbar(ItemHotbarController controller, HotbarBinding? binding)
    {
        Controller = controller;
        _abilityId = controller.TrySource(binding, out var entry, out _source) ? entry.AbilityId : null;
        UpdateTime();
    }

    public override void _Process(double delta)
    {
        if (_abilityId != null && IsVisibleInTree()) UpdateTime();
    }

    private void UpdateTime()
    {
        var tick = Controller?.Tick?.Invoke() ?? 0;
        var deadline = _abilityId == null ? 0 : Controller?.Deadline?.Invoke(_abilityId, _source) ?? 0;
        if (_runtime != null) deadline = Math.Max(deadline, _runtime.CooldownDeadlineTicks[0]);
        const int ticksPerTenth = SimulationTiming.StepsPerSecond / 10;
        var tenths = deadline <= tick ? 0 : 1 + (deadline - tick - 1) / ticksPerTenth;
        if (_tenths == tenths) return;
        _tenths = tenths;
        Text = tenths == 0 ? "" : $"{tenths / 10d:0.#}s";
    }
}
