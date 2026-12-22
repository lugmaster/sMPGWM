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

public partial class ScannerControl : Panel
{
    private ShipSensorController? _sensors;
    private IScannerSummarySource? _summarySource;
    private SensorTarget? _target;
    private Sprite2D? _sprite;
    private SubViewport _viewport = null!;
    private Camera2D _camera = null!;
    private TextureRect _image = null!;
    private TextureRect _targetIcon = null!;
    private Label _stats = null!;
    private ProgressBar _enemyEnergy = null!;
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
        _targetIcon = GetNode<TextureRect>("ScannerImage/TargetIcon");
        _stats = GetNode<Label>("Stats");
        _enemyEnergy = GetNode<ProgressBar>("EnemyEnergyBar");
        _stats.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _dropdown = GetNode<PanelContainer>("DetailsPanel");
        _details = GetNode<Label>("DetailsPanel/Scroll/Details");
        _camera.MakeCurrent();
        Resized += ApplyLayout;
        SetProcess(false);
        ApplyLayout();
        ClearDisplay();
        SensorsChanged();
    }
    private void ApplyLayout()
    {
        const int padding = 8;
        const int energyBarHeight = 6;
        var width = Mathf.Max(2, Size.X - padding * 2);
        _stats.Size = new(width, 0);
        var energySpace = _enemyEnergy.Visible ? energyBarHeight + padding : 0;
        _imageHeight = Mathf.Max(32, Size.Y - Mathf.Max(100, _stats.GetMinimumSize().Y + padding * 3 + energySpace));
        _image.Position = new(padding, padding);
        _image.Size = new(width, _imageHeight);
        _stats.Position = new(padding, _imageHeight + padding * 2);
        _enemyEnergy.Position = new(padding, Size.Y - padding - energyBarHeight);
        _enemyEnergy.Size = new(width, energyBarHeight);
        _viewport.Size = new Vector2I((int)width, (int)_imageHeight);
        _renderTime = 0;
    }
    private void SensorsChanged()
    {
        var target = _sensors is { IsAvailable: true } ? _sensors.SelectedTarget : null;
        if (ReferenceEquals(target, _target)) return;
        if (_target?.Ship != null) RenderingServer.FramePostDraw -= FrameDrawn;
        _target = target;
        SetProcess(target != null);
        if (target?.Ship != null) RenderingServer.FramePostDraw += FrameDrawn;
        _sprite = target?.Ship?.GetNodeOrNull<Sprite2D>("ShipVisuals/Sprite2D");
        ClearDisplay();
        _viewport.World2D = target?.Ship?.GetWorld2D();
        _image.StretchMode = target?.Asteroid != null || target?.Station != null ? TextureRect.StretchModeEnum.KeepAspectCentered : TextureRect.StretchModeEnum.Scale;
    }
    private void ClearDisplay()
    {
        _viewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled;
        Hide();
        _image.Texture = null; _image.Hide(); _stats.Hide(); _enemyEnergy.Hide(); _dropdown.Hide();
        _details.Text = "";
        _targetIcon.Texture = null; _targetIcon.Hide();
        _shownSummary = null; _framePending = false;
        _renderTime = 0; _readoutTime = 0;
    }
    private void ShowDisplay()
    {
        if (Visible) return;
        _targetIcon.Texture = _target?.Station?.Definition.Icon?.IconTexture
            ?? SensorPalette.RankIcon(_target?.Ship?.Definition.Enemy);
        _targetIcon.Visible = _targetIcon.Texture != null;
        _image.Show(); _stats.Show();
        Show();
    }
    private void FrameDrawn()
    {
        if (!_framePending || _target?.Ship == null || _summarySource?.ScannerSummary == null) return;
        _framePending = false;
        if (_image.Texture == null) _image.Texture = _viewport.GetTexture();
        ShowDisplay();
    }
    public override void _Process(double delta)
    {
        if (_target == null || GetParent() is CanvasItem parent && !parent.IsVisibleInTree()) return;
        if (_target.Station != null)
        {
            PresentStation(delta);
            return;
        }
        if (_target.Asteroid != null)
        {
            PresentAsteroid(delta);
            return;
        }
        if (_target.Ship == null || _summarySource?.ScannerSummary == null)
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
                if (extent > 0) zoom = Mathf.Min(zoom, Mathf.Min(_image.Size.X, _imageHeight) / (extent * 2 + 24));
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
                $"X {target.GlobalPosition.X:F2}  Y {target.GlobalPosition.Y:F2}\nHealth {runtime.Health.Current:F0}/{runtime.Health.Capacity:F0}  Shield {runtime.Shield.Current:F0}/{runtime.Shield.Capacity:F0}");
            if (runtime.IsOnStandby) _text.Append(" (off)");
            _text.Append(CultureInfo.InvariantCulture, $"\nEnergy {runtime.Energy.Current:F0}/{runtime.Energy.Capacity:F0}  Speed {target.Velocity.Length():F2}");
            if (runtime.IsEnemy)
            {
                _enemyEnergy.MaxValue = runtime.Energy.Capacity;
                _enemyEnergy.Value = runtime.Energy.Current;
            }
            SetStats(_text.ToString(), runtime.IsEnemy);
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
    private void SetStats(string text, bool showEnemyEnergy = false)
    {
        if (_stats.Text == text && _enemyEnergy.Visible == showEnemyEnergy) return;
        _stats.Text = text;
        _enemyEnergy.Visible = showEnemyEnergy;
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
        ShowDisplay();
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
        ShowDisplay();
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
    public override void _ExitTree()
    {
        Resized -= ApplyLayout;
        if (_target?.Ship != null) RenderingServer.FramePostDraw -= FrameDrawn;
        if (_sensors != null) _sensors.Changed -= SensorsChanged;
        _sensors = null; _summarySource = null; _target = null; _sprite = null;
    }
}
