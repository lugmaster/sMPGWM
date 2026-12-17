using System;
using System.Globalization;
using System.Text;
using Godot;
using sMPGWM.Scripts.AsteroidSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.SensorSystem;
using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Scripts.UiSystem.HudSystem;

public partial class ScannerControl : Control
{
    private ShipSensorController? _sensors;
    private IScannerSummarySource? _summarySource;
    private SensorTarget? _target;
    private Sprite2D? _sprite;
    private SubViewport _viewport = null!;
    private Camera2D _camera = null!;
    private TextureRect _image = null!;
    private TextureRect _stationIcon = null!;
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
        _stationIcon = new TextureRect
        {
            Name = "StationIcon", Position = new Vector2(6, 6), Size = new Vector2(24, 24),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            MouseFilter = MouseFilterEnum.Ignore, Visible = false
        };
        AddChild(_stationIcon);
        _stats = GetNode<Label>("Stats");
        _stats.AutowrapMode = TextServer.AutowrapMode.WordSmart;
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
        _stats.Size = new(Mathf.Max(1, Size.X - 8), 0);
        _imageHeight = Mathf.Max(32, Size.Y - Mathf.Max(100, _stats.GetMinimumSize().Y + 8));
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
        var target = _sensors?.SelectedTarget;
        if (ReferenceEquals(target, _target)) return;
        _target = target;
        _sprite = target?.Ship?.GetNodeOrNull<Sprite2D>("ShipVisuals/Sprite2D");
        ClearDisplay();
        _viewport.World2D = target?.Ship?.GetWorld2D();
        _image.StretchMode = target?.Asteroid != null || target?.Station != null ? TextureRect.StretchModeEnum.KeepAspectCentered : TextureRect.StretchModeEnum.Scale;
        if (target != null)
        {
            _renderTime = 0; _readoutTime = 0;
        }
    }
    private void ClearDisplay()
    {
        _viewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled;
        _image.Texture = null; _image.Hide(); _stats.Hide(); _dropdown.Hide(); _unavailable.Show();
        _details.Text = "";
        _stationIcon.Texture = null; _stationIcon.Hide();
        _shownSummary = null; _framePending = false;
        _readoutTime = 0;
    }
    private void FrameDrawn()
    {
        if (!_framePending || _target?.Ship == null || _summarySource?.ScannerSummary == null) return;
        _framePending = false;
        if (_image.Texture == null) _image.Texture = _viewport.GetTexture();
        _image.Show(); _stats.Show(); _unavailable.Hide();
    }
    public override void _Process(double delta)
    {
        if (_target?.Station != null && IsVisibleInTree())
        {
            PresentStation(delta);
            return;
        }
        if (_target?.Asteroid != null && IsVisibleInTree())
        {
            PresentAsteroid(delta);
            return;
        }
        if (_target?.Ship == null || _summarySource?.ScannerSummary == null || !IsVisibleInTree())
        {
            if (_image.Texture != null || _framePending) ClearDisplay();
            return;
        }
        var target = _target.Ship;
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
            _text.Clear();
            _text.Append(CultureInfo.InvariantCulture,
                $"X {target.GlobalPosition.X:F2}  Y {target.GlobalPosition.Y:F2}\nHealth {runtime.Health.Current:F0}/{runtime.Health.Capacity:F0}  Shield {runtime.Shield.Current:F0}/{runtime.Shield.Capacity:F0}\n");
            if (!runtime.IsEnemy)
                _text.Append(CultureInfo.InvariantCulture, $"Energy {runtime.Energy.Current:F0}/{runtime.Energy.Capacity:F0}  ");
            _text.Append(CultureInfo.InvariantCulture, $"Speed {target.Velocity.Length():F2}");
            SetStats(_text.ToString());
            PresentSummary();
        }
        UpdateDetailsVisibility();
    }
    private void UpdateDetailsVisibility()
    {
        var hovered = GetViewport().GuiGetHoveredControl();
        _dropdown.Visible = _details.Text.Length > 0 && (hovered == this || hovered != null && IsAncestorOf(hovered));
        if (_dropdown.Visible)
        {
            var view = GetViewportRect().Size;
            _dropdown.GlobalPosition = new Vector2(Mathf.Clamp(GlobalPosition.X, 0, Mathf.Max(0, view.X - _dropdown.Size.X)),
                Mathf.Clamp(GlobalPosition.Y - _dropdown.Size.Y, 0, Mathf.Max(0, view.Y - _dropdown.Size.Y)));
        }
    }
    private void SetStats(string text)
    {
        if (_stats.Text == text) return;
        _stats.Text = text;
        ApplyLayout();
    }
    private void PresentStation(double delta)
    {
        var station = _target!.Station!;
        if (_sensors?.World is not { } world || !world.IsSelectableSpaceStation(station) ||
            world.StationAssets is not { } assets)
        {
            ClearDisplay();
            return;
        }
        var texture = assets.Get(station.DefinitionIndex).Texture;
        if (_image.Texture != texture) _image.Texture = texture;
        _image.Show(); _stats.Show(); _unavailable.Hide();
        _stationIcon.Texture = station.Definition.Icon?.IconTexture;
        _stationIcon.Visible = _stationIcon.Texture != null;
        _readoutTime -= delta;
        if (_readoutTime <= 0)
        {
            _readoutTime = .1;
            var runtime = station.Runtime;
            var definition = station.Definition;
            var relation = ShipRuntime.RelationBetween(_sensors.Observer!.ShipRuntime.FactionId, definition.FactionId);
            SetStats(string.Create(CultureInfo.InvariantCulture,
                $"{definition.DisplayName} ({relation})\nX {station.Position.X:F2}  Y {station.Position.Y:F2}\nHealth {runtime.Health:F0}/{definition.Health:F0}  Shield {runtime.Shield:F0}/{definition.ShieldCapacity:F0}"));
            _details.Text = definition.EnergyStorage > 0
                ? string.Create(CultureInfo.InvariantCulture, $"{definition.Description}\nEnergy {runtime.Energy:F0}/{definition.EnergyStorage:F0}")
                : definition.Description;
        }
        UpdateDetailsVisibility();
    }
    private void PresentAsteroid(double delta)
    {
        var record = _target!.Asteroid!;
        var world = _sensors!.World;
        if (world.AsteroidAssets is not { } assets ||
            !world.TryGetAsteroidMiningState(record.InstanceId, out var mining) ||
            !mining.Snapshot.Active || mining.Snapshot.Generation != _target.AsteroidGeneration)
        {
            ClearDisplay();
            return;
        }
        var texture = assets.Appearances[record.AppearanceIndex].Texture;
        if (_image.Texture != texture) _image.Texture = texture;
        _image.Show(); _stats.Show(); _unavailable.Hide();
        _readoutTime -= delta;
        if (_readoutTime <= 0)
        {
            _readoutTime = .1;
            var type = assets.Definitions.Types.GetById(assets.Definitions.Appearances[record.AppearanceIndex].TypeId);
            var resource = type.ResourceItemId == null ? "None" :
                GameplayDefinitions.Current.Items.TryGetById(type.ResourceItemId, out var item) ? item.DisplayName : type.ResourceItemId;
            var snapshot = mining.Snapshot;
            _text.Clear();
            _text.Append(type.DisplayName).Append("\nResource: ").Append(resource)
                .Append("\nHardness ").Append(snapshot.CurrentHardness.ToString("0.##", CultureInfo.InvariantCulture))
                .Append(" / ").Append(snapshot.InitialHardness.ToString("0.##", CultureInfo.InvariantCulture))
                .Append("\nResources ").Append(AsteroidScanReadout.RemainingResources(snapshot).ToString("0.##", CultureInfo.InvariantCulture))
                .Append(" / ").Append(snapshot.InitialResourceAmount.ToString(CultureInfo.InvariantCulture));
            var minEfficiency = double.PositiveInfinity;
            var maxEfficiency = double.NegativeInfinity;
            if (_sensors.Observer is { } observer)
            {
                foreach (var equipped in observer.EquipmentController.EquipmentSnapshot.Slots)
                {
                    if (equipped?.ItemDefinition is not MiningLaserItemDefinition laser) continue;
                    minEfficiency = Math.Min(minEfficiency, observer.ShipRuntime.MiningEfficiency(laser.EfficiencyPercent));
                    maxEfficiency = Math.Max(maxEfficiency, observer.ShipRuntime.MiningEfficiency(laser.EfficiencyPercent));
                }
            }
            if (double.IsPositiveInfinity(minEfficiency)) _text.Append("\n[No mining laser equipped]");
            else
            {
                _text.Append("\n[Recoverable: ");
                AppendYield(snapshot, minEfficiency);
                if (maxEfficiency != minEfficiency) { _text.Append(" to "); AppendYield(snapshot, maxEfficiency); }
                _text.Append(']');
            }
            SetStats(_text.ToString());
            PresentMiningDetails(snapshot);
        }
        UpdateDetailsVisibility();
    }
    private void AppendYield(AsteroidMiningSnapshot snapshot, double efficiency)
    {
        _text.Append(AsteroidScanReadout.RecoverableResources(snapshot, efficiency).ToString(CultureInfo.InvariantCulture))
            .Append(" at ").Append(efficiency.ToString("0.##", CultureInfo.InvariantCulture)).Append('%');
    }
    private void PresentMiningDetails(AsteroidMiningSnapshot snapshot)
    {
        _text.Clear();
        _text.AppendLine("Resources show the remaining amount before efficiency losses.")
            .AppendLine("Each estimate assumes the listed tool completes mining.");
        if (_sensors?.Observer is { } observer)
        {
            foreach (var equipped in observer.EquipmentController.EquipmentSnapshot.Slots)
            {
                if (equipped?.ItemDefinition is not MiningLaserItemDefinition laser) continue;
                _text.Append('\n').Append(laser.DisplayName).Append(": ");
                AppendYield(snapshot, observer.ShipRuntime.MiningEfficiency(laser.EfficiencyPercent));
                _text.Append(" recoverable");
            }
        }
        _details.Text = _text.ToString();
    }
    private void PresentSummary()
    {
        var summary = _summarySource?.ScannerSummary;
        if (ReferenceEquals(summary, _shownSummary)) return;
        _shownSummary = summary;
        _text.Clear();
        if (summary == null) { _details.Text = ""; return; }
        var catalogues = GameplayDefinitions.Current;
        var enemy = _target?.Ship?.Definition.Enemy;
        var groups = enemy == null ? 2 : 1;
        for (var group = 1; group <= groups; group++)
        {
            _text.AppendLine(group == 1 ? "Primary weapons" : "Secondary weapons");
            foreach (var weapon in summary.Weapons)
            {
                if ((weapon.Groups & group) == 0) continue;
                var name = weapon.Slot == ScannerWeaponSummary.BuiltInSlot ? "Built-in weapon" :
                    catalogues.Items.TryGetById(weapon.DefinitionId, out var definition) ? definition.DisplayName : weapon.DefinitionId;
                var source = catalogues.DamageSources.TryGetById(weapon.DamageSource, out var damage) ? damage.DisplayName : weapon.DamageSource;
                _text.Append(name).Append(" — ").Append(weapon.SustainedDps.ToString("F2", CultureInfo.InvariantCulture))
                    .Append(" DPS (").Append(source).AppendLine(")");
            }
            _text.AppendLine();
        }
        _text.AppendLine(enemy == null ? "Selected abilities" : "Abilities");
        foreach (var id in summary.AbilityDefinitionIds)
        {
            if (!catalogues.AbilityDefinitions.TryGetById(id, out var ability)) continue;
            _text.Append(ability.DisplayName);
            if (enemy != null && enemy.TryGetAbility(id, out var entry))
                _text.Append(CultureInfo.InvariantCulture, $" ({entry.CooldownMs / 1000:0.##}s cooldown, {entry.EnergyCost:0.##} energy)");
            _text.AppendLine().AppendLine(ability.Description);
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
