using System;
using System.Globalization;
using Godot;
using sMPGWM.Scripts.GameConfigSystem;
using sMPGWM.Scripts.GameFlowSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.UniverseSystem;
using sMPGWM.Scripts.UiSystem.OverlayMenuSystem;

namespace sMPGWM.Scripts.StartMenuSystem;

public partial class HostUniverseSetup : VBoxContainer
{
    private static readonly string[] Sizes = ["small", "medium", "large"];
    private static readonly string[] Layouts = ["disk", "gaussian", "spiral", "ring"];
    private UniverseManifest? _universe;
    private LineEdit _seed = null!;
    private OptionButton _size = null!;
    private OptionButton _layout = null!;
    private OptionButton _frequency = null!;
    private Label _error = null!;
    private UniverseMapPlot _plot = null!;
    private Button? _host;

    public override void _Ready()
    {
        AddThemeConstantOverride("separation", 8);
        var row = new HBoxContainer { Name = "SeedRow" };
        AddChild(row);
        row.AddChild(new Label { Text = "Seed" });
        _seed = new LineEdit { Name = "Seed", SizeFlagsHorizontal = SizeFlags.ExpandFill, MaxLength = 17 };
        row.AddChild(_seed);
        var random = new Button { Name = "Random", Text = "Random" };
        row.AddChild(random);
        var options = new HBoxContainer { Name = "Options" };
        options.AddThemeConstantOverride("separation", 12);
        AddChild(options);
        options.AddChild(new Label { Text = "Universe size" });
        _size = new OptionButton { Name = "Size", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        options.AddChild(_size);
        foreach (var size in Sizes) _size.AddItem(CultureInfo.InvariantCulture.TextInfo.ToTitleCase(size));
        options.AddChild(new Label { Text = "Layout" });
        _layout = new OptionButton { Name = "Layout", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        options.AddChild(_layout);
        foreach (var layout in Layouts) _layout.AddItem(CultureInfo.InvariantCulture.TextInfo.ToTitleCase(layout));
        var frequencyRow = new HBoxContainer();
        AddChild(frequencyRow);
        frequencyRow.AddChild(new Label { Text = "Asteroid field frequency" });
        _frequency = new OptionButton { Name = "AsteroidFrequency", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        frequencyRow.AddChild(_frequency);
        foreach (var frequency in new[] { "Few", "Normal", "Many" }) _frequency.AddItem(frequency);
        _frequency.Select(1);
        _error = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart };
        AddChild(_error);
        _plot = new UniverseMapPlot { CustomMinimumSize = new Vector2(520, 260), SizeFlagsHorizontal = SizeFlags.ExpandFill };
        AddChild(_plot);
        AddChild(new Label { Text = "Mouse wheel: zoom / Left drag: pan / + Starting position" });
        var preset = UniversePreset.LoadDefault();
        _size.Select(Array.IndexOf(Sizes, GameConfig.UniverseSize));
        _layout.Select(Array.IndexOf(Layouts, preset.Layout));
        _seed.Text = preset.Seed.ToString(CultureInfo.InvariantCulture);
        _seed.TextChanged += Refresh;
        _size.ItemSelected += _ => Refresh(_seed.Text);
        _layout.ItemSelected += _ => Refresh(_seed.Text);
        random.Pressed += () =>
        {
            _seed.Text = Random.Shared.NextInt64(0, 9007199254740992L).ToString(CultureInfo.InvariantCulture);
            Refresh(_seed.Text);
        };
        Refresh(_seed.Text);
    }

    internal void BindHost(Button host)
    {
        _host = host;
        host.Disabled = _universe == null;
    }

    private void Refresh(string text)
    {
        _universe = null;
        _error.Text = "";
        if (!long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var seed) ||
            seed <= -9007199254740992L || seed >= 9007199254740992L)
            _error.Text = "Enter an integer from -9007199254740991 to 9007199254740991.";
        else
        {
            try
            {
                _universe = UniverseGenerator.Generate(UniverseSizeCatalog.LoadSelection(seed, Sizes[_size.Selected], Layouts[_layout.Selected]));
                _plot.SetPreview(_universe);
            }
            catch (Exception error)
            {
                _universe = null;
                _error.Text = "Cannot preview universe: " + error.Message;
            }
        }
        if (_universe == null) _plot.SetPreview(null);
        if (_host != null) _host.Disabled = _universe == null;
    }

    internal void Host(NetworkType type)
    {
        if (_universe == null) return;
        GameFlowManager.Instance.StartNetworkGame(new NetworkStartupData(NetworkRole.Host, type,
            GameConfig.MaxPlayers, GameConfig.ConnectionTimeout, GameConfig.ServerIpAddress, GameConfig.Port)
            { Universe = _universe, AsteroidFrequency = _frequency.Selected });
    }
}
