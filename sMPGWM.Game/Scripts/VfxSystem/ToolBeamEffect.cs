using Godot;
using sMPGWM.Scripts.ToolSystem;

namespace sMPGWM.Scripts.VfxSystem;

public partial class ToolBeamEffect : Node2D
{
    private static readonly StringName PhaseParameter = new("phase");
    private static readonly StringName MiningParameter = new("mining");
    private static readonly StringName ImpactParameter = new("impact");
    private static readonly StringName CutStartParameter = new("cut_start");
    private Polygon2D _beam = null!;
    private Polygon2D? _impact;
    private ToolPresentationDefinition _definition = null!;
    private bool _mining;
    private Vector2 _start, _end;

    public void Initialize(ToolPresentationProfile profile)
    {
        _definition = profile.Definition;
        _beam = GetNode<Polygon2D>("Beam");
        _beam.UseParentMaterial = false;
        _beam.Material = profile.Material;
        _impact = GetNodeOrNull<Polygon2D>("MiningImpact");
        if (_impact == null) return;
        _impact.UseParentMaterial = false;
        _impact.Material = profile.Material;
        _impact.Modulate = _definition.MiningColor;
        _impact.SetInstanceShaderParameter(ImpactParameter, true);
    }

    public void SetPulse(AcceptedToolPulse pulse)
    {
        GlobalPosition = pulse.Origin;
        var segment = pulse.Endpoint - pulse.Origin;
        var angle = segment.Angle();
        GlobalRotation = angle;
        _mining = pulse.Kind == ToolKind.Mining;
        _start = new(segment.Length(), 0);
        _end = _mining ? (pulse.StrokeEnd - pulse.Origin).Rotated(-angle) : _start;
        if (!_mining)
        {
            _beam.Rotation = 0;
            _beam.Scale = new(_start.X, 1);
        }
        _beam.Modulate = _mining ? _definition.MiningColor : _definition.RepairingColor;
        _beam.SetInstanceShaderParameter(MiningParameter, _mining);
        if (_impact != null) _impact.Visible = _mining;
    }

    public void SetPhase(float phase)
    {
        _beam.SetInstanceShaderParameter(PhaseParameter, phase);
        if (!_mining) return;

        // Stay on the host's in-range stroke even as the cutting point sputters.
        var travel = Mathf.SmoothStep(0, 1, Mathf.Min(1, phase / .85f));
        travel += .18f * Mathf.Sin(phase * 49) * travel * (1 - travel);
        var tip = _start.Lerp(_end, travel);
        _beam.Rotation = tip.Angle();
        _beam.Scale = new(tip.Length(), 1);
        if (_impact == null) return;
        _impact.Position = tip;
        _impact.SetInstanceShaderParameter(CutStartParameter, _start - tip);
        _impact.SetInstanceShaderParameter(PhaseParameter, phase);
    }
}
