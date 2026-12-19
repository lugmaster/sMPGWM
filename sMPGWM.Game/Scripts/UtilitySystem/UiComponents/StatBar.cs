using GodotAdvancedLogger.addons.godot_advanced_logger.core;
using System;
using Godot;

namespace sMPGWM.Scripts.UtilitySystem.UiComponents;

public partial class StatBar : Control
{
    private static readonly ContextLogger Log = new(nameof(StatBar));

    private ProgressBar _progressBar = null!;
    private Label _nameLabel = null!;
    private Label _valueLabel = null!;
    private double _displayedCurrent = double.NaN;
    private double _displayedMaximum = double.NaN;
    internal LiveTooltip? LiveTooltip { get; set; }

    public override string _GetTooltip(Vector2 atPosition) => LiveTooltip?.Text ?? TooltipText;
    public override GodotObject _MakeCustomTooltip(string forText) => LiveTooltip?.Create()!;

    public override void _EnterTree()
    {
        if (Log.IsEnabled(LogLevel.Debug)) Log.Debug("Resolving scene controls.");
        _progressBar = GetNode<ProgressBar>("%ProgressBar");
        _nameLabel = GetNode<Label>("%NameLabel");
        _valueLabel = GetNode<Label>("%ValueLabel");
    }

    public string Title
    {
        get => _nameLabel.Text;
        private set => _nameLabel.Text = value ?? throw new ArgumentNullException(nameof(value));
    }

    public void SetTitle(string title) => Title = title;

    public void SetFillColor(Color color)
    {
        var fill = (StyleBoxFlat)_progressBar.GetThemeStylebox("fill").Duplicate();
        fill.BgColor = color;
        _progressBar.AddThemeStyleboxOverride("fill", fill);
    }

    public void Setup(double current, double maximum)
    {
        if (!double.IsFinite(maximum) || !double.IsFinite(current) || maximum < 0 || current < 0 || current > maximum)
        {
            Log.Error($"Cannot display resource values: current={current}, maximum={maximum}.");
            throw new ArgumentOutOfRangeException(nameof(maximum), "Resource values must be finite and within capacity.");
        }

        _progressBar.MinValue = 0;
        _progressBar.MaxValue = maximum;
        _progressBar.Value = current;
        _progressBar.ShowPercentage = false;

        var displayedCurrent = Math.Round(current, MidpointRounding.AwayFromZero);
        var displayedMaximum = Math.Round(maximum, MidpointRounding.AwayFromZero);
        if (_displayedCurrent != displayedCurrent || _displayedMaximum != displayedMaximum)
        {
            _valueLabel.Text = $"{current:0}/{maximum:0}";
            _displayedCurrent = displayedCurrent;
            _displayedMaximum = displayedMaximum;
        }
    }
}
