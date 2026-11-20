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
    private IScannerSummarySource? _summarySource;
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
    private float _imageHeight;
    private bool _framePending;
    private ScannerSummary? _shownSummary;
    private readonly StringBuilder _text = new();

    public void Bind(ShipSensorController? sensors, IScannerSummarySource? summarySource)
    {
        if (_sensors != null) _sensors.Changed -= SensorsChanged;
        _sensors = sensors; _summarySource = summarySource;
        if (sensors != null) sensors.Changed += SensorsChanged;
        if (IsNodeReady()) SensorsChanged();
    }
    public override void _Ready()
    {
        _viewport = GetNode<SubViewport>("ScannerViewport");
        _camera = GetNode<Camera2D>("ScannerViewport/ScannerCamera");
        _image = GetNode<TextureRect>("ScannerImage");
        _stats = GetNode<Label>("Stats");
        _unavailable = GetNode<Label>("Unavailable");
        _dropdown = GetNode<PanelContainer>("DetailsPanel");
        _details = GetNode<Label>("DetailsPanel/Scroll/Details");
        _camera.MakeCurrent();
        Resized += ApplyLayout;
        RenderingServer.FramePostDraw += FrameDrawn;
        ApplyLayout();
        ClearDisplay();
        SensorsChanged();
    }
    private void ApplyLayout()
    {
        _imageHeight = Mathf.Max(64, Size.Y - 100);
        _image.Size = new(Size.X, _imageHeight);
        _stats.Position = new(4, _imageHeight + 4);
        _unavailable.Position = new(0, _imageHeight * .5f);
        _unavailable.Size = new(Size.X, 24);
        _viewport.Size = new Vector2I(Math.Max(2, (int)Size.X), Math.Max(2, (int)_imageHeight));
        _renderTime = 0;
        QueueRedraw();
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
        if (!_framePending || _target == null || _summarySource?.ScannerSummary == null) return;
        _framePending = false;
        if (_image.Texture == null) _image.Texture = _viewport.GetTexture();
        _image.Show(); _stats.Show(); _unavailable.Hide();
    }
    public override void _Process(double delta)
    {
        if (_target == null || _summarySource?.ScannerSummary == null || !IsVisibleInTree())
        {
            if (_image.Texture != null || _framePending) ClearDisplay();
            return;
        }
        var target = _target;
        _renderTime -= delta;
        if (_renderTime <= 0)
        {
            _renderTime = 1d / 30;
            _camera.GlobalPosition = target.DisplayedPosition;
            var mainCamera = target.GetViewport().GetCamera2D();
            var zoom = (mainCamera?.Zoom.X ?? 1) * 1.5f;
            if (_sprite is { } sprite)
            {
                var rect = sprite.GetRect();
                var extent = new Vector2(
                    Mathf.Max(Mathf.Abs(rect.Position.X), Mathf.Abs(rect.End.X)) * Mathf.Abs(sprite.GlobalScale.X),
                    Mathf.Max(Mathf.Abs(rect.Position.Y), Mathf.Abs(rect.End.Y)) * Mathf.Abs(sprite.GlobalScale.Y)).Length();
                if (extent > 0) zoom = Mathf.Min(zoom, Mathf.Min(Size.X, _imageHeight) / (extent * 2 + 24));
            }
            _camera.Zoom = Vector2.One * Mathf.Max(.001f, zoom);
            _camera.ForceUpdateScroll();
            _viewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
            _framePending = true;
        }
        _readoutTime -= delta;
        if (_readoutTime <= 0)
        {
            _readoutTime = .1;
            var runtime = target.ShipRuntime;
            var text = string.Create(CultureInfo.InvariantCulture,
                $"X {target.GlobalPosition.X:F2}  Y {target.GlobalPosition.Y:F2}\nHealth {runtime.Health.Current:F0}/{runtime.Health.Capacity:F0}  Shield {runtime.Shield.Current:F0}/{runtime.Shield.Capacity:F0}\nEnergy {runtime.Energy.Current:F0}/{runtime.Energy.Capacity:F0}  Speed {target.Velocity.Length():F2}");
            if (_stats.Text != text) _stats.Text = text;
            PresentSummary();
        }
        var hovered = GetViewport().GuiGetHoveredControl();
        _dropdown.Visible = _summarySource?.ScannerSummary != null && (hovered == this || hovered != null && IsAncestorOf(hovered));
        if (_dropdown.Visible)
        {
            var view = GetViewportRect().Size;
            _dropdown.GlobalPosition = new Vector2(Mathf.Clamp(GlobalPosition.X, 0, Mathf.Max(0, view.X - _dropdown.Size.X)),
                Mathf.Clamp(GlobalPosition.Y - _dropdown.Size.Y, 0, Mathf.Max(0, view.Y - _dropdown.Size.Y)));
        }
    }
    private void PresentSummary()
    {
        var summary = _summarySource?.ScannerSummary;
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
            if (!catalogues.AbilityDefinitions.TryGetById(id, out var ability)) continue;
            _text.AppendLine(ability.DisplayName).AppendLine(ability.Description);
        }
        _details.Text = _text.ToString();
    }
    public override void _Draw() => DrawRect(new Rect2(Vector2.Zero, Size), new Color(.35f, .5f, .6f), false);
    public override void _ExitTree()
    {
        Resized -= ApplyLayout;
        RenderingServer.FramePostDraw -= FrameDrawn;
        if (_sensors != null) _sensors.Changed -= SensorsChanged;
        _sensors = null; _summarySource = null; _target = null; _sprite = null;
    }
}
