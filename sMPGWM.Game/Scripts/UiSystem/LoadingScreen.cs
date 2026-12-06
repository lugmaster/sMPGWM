using System.Collections.Generic;
using System.Text;
using Godot;

namespace sMPGWM.Scripts.UiSystem;

public partial class LoadingScreen : TextureRect
{
    private ProgressBar _progressBar = null!;
    private Label _statusLabel = null!;
    private PanelContainer _stepsPanel = null!;
    private ScrollContainer _stepsScroll = null!;
    private Label _stepsLabel = null!;
    private readonly StringBuilder _stepsText = new();
    private readonly List<string> _displayedSteps = new();

    public override void _Ready()
    {
        _progressBar = GetNode<ProgressBar>("%LoadingBar");
        _statusLabel = GetNode<Label>("%LoadingStatusLabel");
        _statusLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _statusLabel.MaxLinesVisible = 3;
        // Reserve all status lines so wrapping never shifts the centered progress bar.
        _statusLabel.CustomMinimumSize = new Vector2(0,
            _statusLabel.GetLineHeight() * _statusLabel.MaxLinesVisible +
            _statusLabel.GetThemeConstant("line_spacing") * (_statusLabel.MaxLinesVisible - 1));
        _stepsPanel = new PanelContainer
        {
            Name = "LoadingSteps", AnchorLeft = 0.1f, AnchorTop = 0.15f,
            AnchorRight = 0.9f, AnchorBottom = 1, OffsetBottom = -200,
            Visible = false
        };
        _stepsPanel.AddThemeStyleboxOverride("panel", new StyleBoxFlat
        {
            BgColor = new Color(0.02f, 0.03f, 0.05f, 0.88f),
            ContentMarginLeft = 16, ContentMarginRight = 16,
            ContentMarginTop = 12, ContentMarginBottom = 12
        });
        _stepsScroll = new ScrollContainer
        {
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill
        };
        _stepsLabel = new Label
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            AutowrapMode = TextServer.AutowrapMode.WordSmart
        };
        _stepsLabel.AddThemeColorOverride("font_color", new Color(0.9f, 0.94f, 1));
        AddChild(_stepsPanel);
        _stepsPanel.AddChild(_stepsScroll);
        _stepsScroll.AddChild(_stepsLabel);
        _stepsScroll.GetVScrollBar().Changed += ScrollToLatest;
        UpdateProgress(0, "Loading game...");
    }

    public void UpdateProgress(double percent, string message)
    {
        _progressBar.Value = double.IsFinite(percent) ? System.Math.Clamp(percent, 0, 100) : 0;
        _statusLabel.Text = message;
    }

    public void UpdateSteps(IReadOnlyList<string> steps)
    {
        var unchanged = _displayedSteps.Count == steps.Count;
        for (var index = 0; unchanged && index < steps.Count; index++)
            unchanged = _displayedSteps[index] == steps[index];
        if (unchanged) return;
        _displayedSteps.Clear();
        _stepsText.Clear();
        foreach (var step in steps)
        {
            if (_stepsText.Length > 0) _stepsText.Append('\n');
            _stepsText.Append(step);
            _displayedSteps.Add(step);
        }
        _stepsPanel.Visible = steps.Count > 0;
        _stepsLabel.Text = _stepsText.ToString();
        CallDeferred(nameof(ScrollToLatest));
    }

    private void ScrollToLatest() => _stepsScroll.ScrollVertical = (int)_stepsScroll.GetVScrollBar().MaxValue;
}
