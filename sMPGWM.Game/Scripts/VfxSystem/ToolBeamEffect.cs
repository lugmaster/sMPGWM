using Godot;
using sMPGWM.Scripts.ToolSystem;

namespace sMPGWM.Scripts.VfxSystem;

public partial class ToolBeamEffect : Node2D
{
    private static readonly StringName PhaseParameter = new("phase");
    private Polygon2D _beam = null!;
    private ShaderMaterial _material = null!;

    public void Initialize()
    {
        _beam = GetNode<Polygon2D>("Beam");
        _material = (ShaderMaterial)_beam.Material;
    }

    public void SetPulse(AcceptedToolPulse pulse)
    {
        var segment = pulse.Endpoint - pulse.Origin;
        GlobalPosition = pulse.Origin;
        GlobalRotation = segment.Angle();
        _beam.Scale = new(segment.Length(), 1);
        _beam.Modulate = pulse.Kind == ToolKind.Mining ? new Color(0.15f, 0.5f, 1) : new Color(0.15f, 1, 0.35f);
        Visible = true;
    }

    public void SetPhase(float phase) => _material.SetShaderParameter(PhaseParameter, phase);
}
