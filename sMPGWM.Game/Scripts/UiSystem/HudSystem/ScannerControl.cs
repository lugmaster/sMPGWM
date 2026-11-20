using System;
using System.Globalization;
using System.Text;
using Godot;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.SensorSystem;
using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Scripts.UiSystem.HudSystem;

public partial class ScannerControl : Control
{
    private ShipSensorController? _sensors;
    private NetworkManager? _network;
    private ShipController? _target;
    private Sprite2D? _sprite;
    private SubViewport _viewport = null!;
    private Camera2D _camera = null!;
    private TextureRect _image = null!;
    private Label _stats = null!;
    private Label _unavailable = null!;
    private PanelContainer _dropdown = null!;
    private Label _details = null!;
    private double _renderTime, _readoutTime;
    private bool _framePending;
    private ScannerSummary? _shownSummary;
    private readonly StringBuilder _text = new();

    public void Bind(ShipSensorController? sensors, NetworkManager? network)
    {
        if (_sensors != null) _sensors.Changed -= SensorsChanged;
        _sensors = sensors; _network = network;
        if (sensors != null) sensors.Changed += SensorsChanged;
        if (IsNodeReady()) SensorsChanged();
    }
    public override void _Ready()
    {
        ProcessPriority = 100;
        MouseFilter = MouseFilterEnum.Stop;
        _viewport = new SubViewport { Name = "ScannerViewport", Size = new Vector2I(256, 152),
            Disable3D = true, GuiDisableInput = true, AudioListenerEnable2D = false,
            AudioListenerEnable3D = false, RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled };
        AddChild(_viewport);
        _camera = new Camera2D { Name = "ScannerCamera", PositionSmoothingEnabled = false, IgnoreRotation = true };
        _viewport.AddChild(_camera);
        _camera.MakeCurrent();
        _image = new TextureRect { Name = "ScannerImage", MouseFilter = MouseFilterEnum.Ignore,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.Scale };
        AddChild(_image);
        _stats = new Label { MouseFilter = MouseFilterEnum.Ignore };
        _stats.AddThemeFontSizeOverride("font_size", 13);
        AddChild(_stats);
        _unavailable = new Label { Text = "Scanner unavailable", HorizontalAlignment = HorizontalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore };
        AddChild(_unavailable);
        _dropdown = new PanelContainer { Visible = false, MouseFilter = MouseFilterEnum.Stop };
        AddChild(_dropdown);
        var scroll = new ScrollContainer { CustomMinimumSize = new Vector2(320, 200),
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        _dropdown.AddChild(scroll);
        _details = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(300, 0),
            SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore };
        _details.AddThemeFontSizeOverride("font_size", 13);
        scroll.AddChild(_details);
        RenderingServer.FramePostDraw += FrameDrawn;
        SensorsChanged();
    }
    private void SensorsChanged()
    {
        var target = _sensors?.ScanTarget;
        if (ReferenceEquals(target, _target)) return;
        _target = target;
        _sprite = target?.GetNodeOrNull<Sprite2D>("ShipVisuals/Sprite2D");
        ClearDisplay();
        _viewport.World2D = target?.GetWorld2D();
        if (target != null)
        {
            _renderTime = 0; _readoutTime = 0;
        }
    }
    private void ClearDisplay()
    {
        _viewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled;
        _image.Texture = null; _image.Hide(); _stats.Hide(); _dropdown.Hide(); _unavailable.Show();
        _shownSummary = null; _framePending = false;
        _readoutTime = 0;
    }
    private void FrameDrawn()
    {
        if (!_framePending || _target == null || _network?.ScanSummary == null) return;
        _framePending = false;
        if (_image.Texture == null) _image.Texture = _viewport.GetTexture();
        _image.Show(); _stats.Show(); _unavailable.Hide();
    }
    public override void _Process(double delta)
    {
        QueueRedraw();
        var imageHeight = Mathf.Max(64, Size.Y - 100);
        _image.Size = new(Size.X, imageHeight);
        _stats.Position = new(4, imageHeight + 4);
        _unavailable.Position = new(0, imageHeight * .5f); _unavailable.Size = new(Size.X, 24);
        if (_target == null || _network?.ScanSummary == null || !IsVisibleInTree())
        {
            if (_image.Texture != null) ClearDisplay();
            return;
        }
        var target = _target;
        _camera.GlobalPosition = target.DisplayedPosition;
        var mainCamera = target.GetViewport().GetCamera2D();
        var zoom = (mainCamera?.Zoom.X ?? 1) * 1.5f;
        if (_sprite is { } sprite)
        {
            var rect = sprite.GetRect();
            var extent = new Vector2(
                Mathf.Max(Mathf.Abs(rect.Position.X), Mathf.Abs(rect.End.X)) * Mathf.Abs(sprite.GlobalScale.X),
                Mathf.Max(Mathf.Abs(rect.Position.Y), Mathf.Abs(rect.End.Y)) * Mathf.Abs(sprite.GlobalScale.Y)).Length();
            if (extent > 0) zoom = Mathf.Min(zoom, Mathf.Min(Size.X, imageHeight) / (extent * 2 + 24));
        }
        _camera.Zoom = Vector2.One * Mathf.Max(.001f, zoom);
        _camera.ForceUpdateScroll();
        _renderTime -= delta;
        if (_renderTime <= 0)
        {
            _renderTime = 1d / 30;
            _viewport.Size = new Vector2I(Math.Max(2, (int)Size.X), Math.Max(2, (int)imageHeight));
            _viewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
            _framePending = true;
        }
        _readoutTime -= delta;
        if (_readoutTime <= 0)
        {
            _readoutTime = .1;
            var runtime = target.Runtime;
            var text = string.Create(CultureInfo.InvariantCulture,
                $"X {target.GlobalPosition.X:F2}  Y {target.GlobalPosition.Y:F2}\nHealth {runtime.Health.Current:F0}/{runtime.Health.Capacity:F0}  Shield {runtime.Shield.Current:F0}/{runtime.Shield.Capacity:F0}\nEnergy {runtime.Energy.Current:F0}/{runtime.Energy.Capacity:F0}  Speed {target.Velocity.Length():F2}");
            if (_stats.Text != text) _stats.Text = text;
            PresentSummary();
        }
        var hovered = GetViewport().GuiGetHoveredControl();
        _dropdown.Visible = _network?.ScanSummary != null && (hovered == this || hovered != null && IsAncestorOf(hovered));
        if (_dropdown.Visible)
        {
            var view = GetViewportRect().Size;
            _dropdown.GlobalPosition = new Vector2(Mathf.Clamp(GlobalPosition.X, 0, Mathf.Max(0, view.X - _dropdown.Size.X)),
                Mathf.Clamp(GlobalPosition.Y - _dropdown.Size.Y, 0, Mathf.Max(0, view.Y - _dropdown.Size.Y)));
        }
    }
    private void PresentSummary()
    {
        var summary = _network?.ScanSummary;
        if (ReferenceEquals(summary, _shownSummary)) return;
        _shownSummary = summary;
        _text.Clear();
        if (summary == null) { _details.Text = ""; return; }
        var catalogues = GameplayDefinitions.Current;
        for (var group = 1; group <= 2; group++)
        {
            _text.AppendLine(group == 1 ? "Primary weapons" : "Secondary weapons");
            foreach (var weapon in summary.Weapons)
            {
                if ((weapon.Groups & group) == 0) continue;
                var name = catalogues.Items.TryGetById(weapon.DefinitionId, out var definition) ? definition.DisplayName : weapon.DefinitionId;
                var source = catalogues.DamageSources.TryGetById(weapon.DamageSource, out var damage) ? damage.DisplayName : weapon.DamageSource;
                _text.Append(name).Append(" — ").Append(weapon.SustainedDps.ToString("F2", CultureInfo.InvariantCulture))
                    .Append(" DPS (").Append(source).AppendLine(")");
            }
            _text.AppendLine();
        }
        _text.AppendLine("Selected abilities");
        foreach (var id in summary.AbilityDefinitionIds)
        {
            if (!catalogues.Abilities.TryGetById(id, out var ability)) continue;
            _text.AppendLine(ability.DisplayName).AppendLine(ability.Description);
        }
        _details.Text = _text.ToString();
    }
    public override void _Draw() => DrawRect(new Rect2(Vector2.Zero, Size), new Color(.35f, .5f, .6f), false);
    public override void _ExitTree()
    {
        RenderingServer.FramePostDraw -= FrameDrawn;
        if (_sensors != null) _sensors.Changed -= SensorsChanged;
        _sensors = null; _network = null; _target = null; _sprite = null;
    }
}
