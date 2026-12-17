using System;
using Godot;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.UiSystem.Items;
using sMPGWM.Scripts.UtilitySystem.UiComponents;

namespace sMPGWM.Scripts.UiSystem.HudSystem;

public partial class PlayerStatsPanel : PanelContainer
{
    private NetworkManager? _network;
    private ActiveEffectList _effects = null!;
    private Label _currency = null!;
    private long _displayedCurrency;
    private bool _currencyKnown;
    private bool _currencyInitialized;
    private StatBar _shield = null!;
    private string _shieldTitle = "Shield";
    private StatBar _energy = null!;
    private StatBar _health = null!;
    private readonly Label[] _values = new Label[4];
    private readonly double[] _displayed = { double.NaN, double.NaN, double.NaN, double.NaN };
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
        RemovePlaceholders(bars);
        RemovePlaceholders(grid);
        _health = AddBar(bars, "Health");
        _shield = AddBar(bars, "Shield");
        _energy = AddBar(bars, "Energy");
        AddValue(grid, 0, "Current velocity", IconsOne.Arrows.MediaControlsFastForward);
        AddValue(grid, 1, "Hull", IconsTwo.Lorc.Breastplate);
        AddValue(grid, 2, "Net energy production per second", IconsOne.Software.BatteryPowerLevelCharging);
        AddValue(grid, 3, "Mass", IconsTwo.Sbed.WeightCrush);
        var currency = HudProvider.CreateIconWithLabel();
        currency.Name = "Currency";
        currency.TooltipText = "Credits";
        grid.AddChild(currency);
        currency.GetNode<TextureRect>("Icon").Texture = IconsTwo.Delapouite.MoneyStack.IconTexture;
        _currency = currency.GetNode<Label>("Value");
        _effects = new ActiveEffectList(GetNode<VBoxContainer>("%EffectSection"), GameplayDefinitions.Current);
        Refresh();
    }

    private static void RemovePlaceholders(Node container)
    {
        foreach (var child in container.GetChildren())
        {
            container.RemoveChild(child);
            child.QueueFree();
        }
    }

    private static StatBar AddBar(Node container, string title)
    {
        var bar = HudProvider.CreateStatBar();
        bar.Name = title + "Bar";
        container.AddChild(bar);
        bar.SetTitle(title);
        return bar;
    }

    private void AddValue(Node container, int index, string title, IconDefinition icon)
    {
        var entry = HudProvider.CreateIconWithLabel();
        container.AddChild(entry);
        entry.TooltipText = title;
        entry.GetNode<TextureRect>("Icon").Texture = icon.IconTexture;
        _values[index] = entry.GetNode<Label>("Value");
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
        var participant = _network?.GameWorld.LocalParticipant;
        var account = participant?.Account;
        var known = account != null;
        var balance = account?.Balance ?? 0;
        if (!_currencyInitialized || known != _currencyKnown || known && balance != _displayedCurrency)
        {
            _currency.Text = known ? balance.ToString(System.Globalization.CultureInfo.InvariantCulture) : "...";
            _displayedCurrency = balance;
            _currencyKnown = known;
            _currencyInitialized = true;
        }
        var ship = participant?.ControlledShip;
        var state = ship?.ShipRuntime;
        _effects.Refresh(_network, ship);
        UpdateBar(_health, state?.Health.Current ?? 0, state?.Health.Capacity ?? 0,
            ref _healthCurrent, ref _healthCapacity);
        UpdateBar(_shield, state?.Shield.Current ?? 0, state?.Shield.Capacity ?? 0,
            ref _shieldCurrent, ref _shieldCapacity);
        UpdateBar(_energy, state?.Energy.Current ?? 0, state?.Energy.Capacity ?? 0,
            ref _energyCurrent, ref _energyCapacity);
        SetValue(0, ship?.Velocity.Length() ?? 0);
        SetValue(1, ship?.ResolvedShipStats.Armor ?? 0);
        SetValue(2, state == null ? 0 : state.ResolvedShipStats.EnergyProduction - state.EnergyConsumption);
        var mass = ship?.ResolvedShipStats.Mass ?? -1;
        if (_displayed[3] != mass)
        {
            _displayed[3] = mass;
            _values[3].Text = ship == null ? "0" : ItemDisplayFormatter.FormatStat(mass);
            _values[3].GetParent<Control>().TooltipText = ship == null ? "Mass" :
                ShipStatTooltip.MassClassDetails(GameplayDefinitions.Current, (float)mass);
        }
        var title = state?.IsCloaked == true ? "Cloaked" : state?.IsBlocking == true ? "Blocking" : "Shield";
        if (title != _shieldTitle)
        {
            _shieldTitle = title;
            _shield.SetTitle(title);
        }
        _shield.Modulate = state?.IsBlocking == true ? new Color(.6f, 1, 1) :
            state?.ShieldProtectionAvailable == true ? Colors.White : new Color(0.65f, 0.65f, 0.65f);
    }

    private static void UpdateBar(StatBar bar, double current, double capacity, ref double previousCurrent, ref double previousCapacity)
    {
        if (current == previousCurrent && capacity == previousCapacity) return;
        bar.Setup(current, capacity);
        previousCurrent = current;
        previousCapacity = capacity;
    }

    private void SetValue(int index, double value)
    {
        value = Math.Round(value, 1);
        if (_displayed[index] == value) return;
        _displayed[index] = value;
        _values[index].Text = index == 2 ? $"{value:+0.#;-0.#;0} /s" : $"{value:0.#}";
    }

    public override void _ExitTree() => Bind(null);
}
