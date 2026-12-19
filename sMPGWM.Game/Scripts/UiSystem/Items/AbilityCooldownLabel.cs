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
    internal TextureProgressBar? Sweep { get; init; }
    internal bool IsCoolingDown => _tenths > 0;
    private AbilitySource _source;
    private string? _abilityId;
    private ItemEntity? _runtime;
    private long _durationTicks;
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

    internal void BindHotbar(ItemHotbarController controller, AbilitySourceEntry? entry, AbilitySource source)
    {
        Controller = controller;
        _source = source;
        _abilityId = entry?.AbilityId;
        _durationTicks = entry?.CooldownTicks ?? 0;
        UpdateTime();
    }

    public override void _Process(double delta)
    {
        if (_abilityId == null || !IsVisibleInTree()) return;
        var wasCoolingDown = IsCoolingDown;
        UpdateTime();
        // A client's estimated tick can reach the deadline before the next ship update.
        if (Sweep != null && wasCoolingDown != IsCoolingDown) Controller?.InvalidateAvailability();
    }

    private void UpdateTime()
    {
        var tick = Controller?.Tick?.Invoke() ?? 0;
        var deadline = _abilityId == null ? 0 : Controller?.Deadline?.Invoke(_abilityId, _source) ?? 0;
        if (_runtime != null) deadline = Math.Max(deadline, _runtime.CooldownDeadlineTicks[0]);
        const int ticksPerTenth = SimulationTiming.StepsPerSecond / 10;
        var remaining = Math.Max(0, deadline - tick);
        if (Sweep != null && (remaining > 0 || IsCoolingDown))
            Sweep.Value = _durationTicks > 0 ? (double)remaining / _durationTicks : 0;
        var tenths = remaining == 0 ? 0 : 1 + (remaining - 1) / ticksPerTenth;
        if (_tenths == tenths) return;
        _tenths = tenths;
        Text = tenths == 0 ? "" : $"{tenths / 10d:0.#}s";
    }
}
