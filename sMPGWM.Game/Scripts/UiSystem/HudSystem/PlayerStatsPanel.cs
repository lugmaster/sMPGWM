using System;
using System.Globalization;
using Godot;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.MovementSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.UiSystem.Items;
using sMPGWM.Scripts.UtilitySystem.UiComponents;
using static sMPGWM.Scripts.UiSystem.Items.ItemDisplayFormatter;

namespace sMPGWM.Scripts.UiSystem.HudSystem;

public partial class PlayerStatsPanel : PanelContainer
{
    private NetworkManager? _network;
    private ActiveEffectList _effects = null!;
    private StatBar _shield = null!;
    private string _shieldTitle = "Shield";
    private ShipRuntime? _shieldOwner;
    private long _downtimeTenths;
    private long _rechargeNoticeUntil;
    private StatBar _energy = null!;
    private StatBar _health = null!;
    private Label _speedLabel = null!;
    private Label _armorLabel = null!;
    private Label _energyRateLabel = null!;
    private LiveTooltip _speedTooltip = null!;
    private LiveTooltip _armorTooltip = null!;
    private (double Current, float Max, float Boost, bool Afterburning) _speed = (double.NaN, 0, 0, false);
    private (double Rate, double Cost, double Draw, string Status) _recharge = (0, 0, 0, "");
    private double _armor = double.NaN;
    private double _energyRate = double.NaN;
    private double _shieldCurrent = double.NaN;
    private double _shieldCapacity = double.NaN;
    private double _energyCurrent = double.NaN;
    private double _energyCapacity = double.NaN;
    private double _healthCurrent = double.NaN;
    private double _healthCapacity = double.NaN;

    public override void _Ready()
    {
        var bars = GetNode<Container>("%BarContainer");
        var grid = GetNode<Container>("%GridContainer");
        _health = AddBar(bars, "Health", new Color("2cb65d"));
        _shield = AddBar(bars, "Shield", new Color("287ed6"));
        _energy = AddBar(bars, "Energy", new Color("ebc629"));
        _health.TooltipText = "Health\nPassive regeneration   0 HP/s\nRepairs and healing abilities restore health.";
        _shield.LiveTooltip = new LiveTooltip(ShieldTooltip);
        _energy.LiveTooltip = new LiveTooltip(() => $"Energy\nNet regeneration   {FormatStat(_energyRate, true)}/s");
        _speedTooltip = new LiveTooltip(SpeedTooltip);
        _armorTooltip = new LiveTooltip(ArmorTooltip);
        _speedLabel = AddValue(grid, IconsOne.Arrows.MediaControlsFastForward, 52, _speedTooltip);
        _armorLabel = AddValue(grid, IconsTwo.Lorc.Breastplate, 48, _armorTooltip);
        _energyRateLabel = AddValue(grid, IconsOne.Software.BatteryPowerLevelCharging, 80, text:
            "Energy per second\nEnergy produced minus ongoing consumption.");
        _effects = new ActiveEffectList(GetNode<VBoxContainer>("%EffectSection"), GameplayDefinitions.Current);
        Refresh();
    }

    private static StatBar AddBar(Node container, string title, Color fillColor)
    {
        var bar = HudProvider.CreateStatBar();
        bar.Name = title + "Bar";
        bar.MouseFilter = MouseFilterEnum.Pass;
        container.AddChild(bar);
        bar.SetTitle(title);
        bar.SetFillColor(fillColor);
        return bar;
    }

    private static Label AddValue(Node container, IconDefinition icon, int labelWidth, LiveTooltip? tooltip = null, string text = "")
    {
        var entry = HudProvider.CreateIconWithLabel();
        entry.MouseFilter = MouseFilterEnum.Pass;
        entry.LiveTooltip = tooltip;
        entry.TooltipText = text;
        container.AddChild(entry);
        entry.GetNode<TextureRect>("Icon").Texture = icon.IconTexture;
        var label = entry.GetNode<Label>("Value");
        entry.MoveChild(label, 1);
        label.HorizontalAlignment = HorizontalAlignment.Left;
        label.CustomMinimumSize = new Vector2(labelWidth, 0);
        return label;
    }

    public void Bind(NetworkManager? network)
    {
        _network = network;
        Refresh();
    }

    public override void _Process(double delta) => Refresh();

    private void Refresh()
    {
        if (_shield == null) return;
        var ship = _network?.GameWorld.LocalParticipant?.ControlledShip;
        var state = ship?.ShipRuntime;
        _effects.Refresh(_network, ship);
        UpdateBar(_health, state?.Health.Current ?? 0, state?.Health.Capacity ?? 0,
            ref _healthCurrent, ref _healthCapacity);
        UpdateShield(state);
        UpdateBar(_energy, state?.Energy.Current ?? 0, state?.Energy.Capacity ?? 0,
            ref _energyCurrent, ref _energyCapacity);
        var stats = state?.ResolvedShipStats ?? default;
        UpdateSpeed(ship, stats.Speed, stats.AfterBurnerSpeed);
        if (_armor != stats.Armor)
        {
            _armor = stats.Armor;
            _armorLabel.Text = string.Create(CultureInfo.InvariantCulture, $"{HealthSystem.HealthSystem.ArmorReductionPercent(_armor):0.#}%");
            _armorTooltip.Invalidate();
        }
        var net = 0d;
        if (ship != null && state is { IsAlive: true })
        {
            net = stats.EnergyProduction - _recharge.Draw;
            if (!state.StationDocked)
                net -= state.EnergyConsumption + ShipEnergyUsage.FiringDemand(
                    state, ship.EquipmentController.EquipmentSnapshot, ship.WeaponInput);
        }
        var rate = Math.Round(net, 1);
        if (_energyRate != rate)
        {
            _energyRate = rate;
            _energyRateLabel.Text = string.Create(CultureInfo.InvariantCulture, $"{rate:+0.#;-0.#;0} /s");
            _energy.LiveTooltip!.Invalidate();
        }
    }

    private void UpdateShield(ShipRuntime? state)
    {
        var shield = state?.Shield ?? default;
        var protectedByShield = state?.ShieldProtectionAvailable == true;
        var deadline = state?.ShieldDowntimeDeadline ?? 0;
        var tick = state == null ? 0 : _network!.AbilityPresentationTick(state.AuthoritativeTick);
        var downtime = deadline > tick && shield.Current == 0 && shield.Capacity > 0 &&
            state is { IsAlive: true, IsCloaked: false, InstalledShipConfiguration.HasShieldGenerator: true };
        const int ticksPerTenth = SimulationTiming.StepsPerSecond / 10;
        var tenths = downtime ? 1 + (deadline - tick - 1) / ticksPerTenth : 0;

        if (state != _shieldOwner || !protectedByShield || shield.Current >= shield.Capacity)
            _rechargeNoticeUntil = 0;
        else if (_shieldCurrent == 0 && deadline > 0)
            _rechargeNoticeUntil = tick + SimulationTiming.StepsPerSecond;
        _shieldOwner = state;
        UpdateBar(_shield, shield.Current, shield.Capacity, ref _shieldCurrent, ref _shieldCapacity);
        if (!downtime)
            _shield.SetStatus(tick < _rechargeNoticeUntil ? "Recharging" : null);
        else if (tenths != _downtimeTenths)
            _shield.SetStatus($"Downtime({tenths / 10},{tenths % 10}s)", warning: true);
        _downtimeTenths = tenths;

        UpdateRecharge(state, tick);
        var title = state?.IsCloaked == true ? "Cloaked" : state?.IsBlocking == true ? "Blocking" : "Shield";
        if (title != _shieldTitle)
        {
            _shieldTitle = title;
            _shield.SetTitle(title);
        }
        _shield.Modulate = downtime ? Colors.White : state?.IsBlocking == true ? new Color(.6f, 1, 1) :
            protectedByShield ? Colors.White : new Color(0.65f, 0.65f, 0.65f);
    }

    private static void UpdateBar(StatBar bar, double current, double capacity, ref double previousCurrent, ref double previousCapacity)
    {
        if (current == previousCurrent && capacity == previousCapacity) return;
        bar.Setup(current, capacity);
        previousCurrent = current;
        previousCapacity = capacity;
    }

    private void UpdateRecharge(ShipRuntime? state, long tick)
    {
        var rate = 0d;
        var cost = 0d;
        var draw = 0d;
        var status = "No shield generator installed.";
        if (state is { InstalledShipConfiguration.HasShieldGenerator: true })
        {
            rate = state.ShieldRegenerationPerSecond;
            cost = state.ShieldEnergyPerPoint;
            draw = state.ShieldRechargeEnergyPerSecond;
            status = state.IsCloaked ? "Recharge paused while cloaked." :
                tick < state.ShieldDowntimeDeadline ? "Recharge paused during downtime." :
                state.ShieldWaitingForSurplus ? "Waiting for an energy surplus.\nNormal regeneration will resume." :
                !state.ShieldsAvailable ? "Recharge unavailable." :
                rate > 0 && state.ShieldRecoveryRestored.HasValue
                    ? "Recovery costs no extra energy.\nRestores one full shield capacity in total,\neven if you take more damage."
                    : "Recharge pauses during downtime.";
        }
        if (_recharge == (rate, cost, draw, status)) return;
        _recharge = (rate, cost, draw, status);
        _shield.LiveTooltip!.Invalidate();
    }

    private string ShieldTooltip() =>
        $"Shield\nRegeneration   {FormatStat(_recharge.Rate)}/s\nEnergy per point   {FormatStat(_recharge.Cost)}\n" +
        $"Current energy use   {FormatStat(_recharge.Draw)}/s\n{_recharge.Status}";

    private string ArmorTooltip() =>
        $"Armor rating   {FormatStat(_armor)}\nHull damage reduction   {_armorLabel.Text}\n" +
        "Each extra point adds less protection.\nArmor penetration changes the effective rating.";

    private void UpdateSpeed(ShipController? ship, float max, float boost)
    {
        var current = Math.Round(ship?.Velocity.Length() ?? 0, 1);
        var afterburning = ship?.FlightState == FlightState.Afterburning;
        if (_speed == (current, max, boost, afterburning)) return;
        if (_speed.Current != current) _speedLabel.Text = FormatStat(current);
        _speed = (current, max, boost, afterburning);
        _speedTooltip.Invalidate();
    }

    private string SpeedTooltip() =>
        $"Current speed   {FormatStat(_speed.Current)} units/s\nMax speed   {FormatStat(_speed.Max)} units/s\n" +
        $"Afterburner   {FormatStat(_speed.Boost)} units/s ({(_speed.Afterburning ? "active" : "inactive")})";

    public override void _ExitTree() => Bind(null);
}
