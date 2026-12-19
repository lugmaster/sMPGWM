using Godot;
using sMPGWM.Scripts.ToolSystem;

namespace sMPGWM.Scripts.VfxSystem;

public partial class ToolBeamEffect : Node2D
{
    private static readonly StringName PhaseParameter = new("phase");
    private Polygon2D _beam = null!;
    private ToolPresentationDefinition _definition = null!;

    public void Initialize(ToolPresentationProfile profile)
    {
        _definition = profile.Definition;
        _beam = GetNode<Polygon2D>("Beam");
        _beam.UseParentMaterial = false;
        _beam.Material = profile.Material;
    }

    public void SetPulse(AcceptedToolPulse pulse)
    {
        var segment = pulse.Endpoint - pulse.Origin;
        GlobalPosition = pulse.Origin;
        GlobalRotation = segment.Angle();
        _beam.Scale = new(segment.Length(), 1);
        _beam.Modulate = pulse.Kind == ToolKind.Mining ? _definition.MiningColor : _definition.RepairingColor;
        Visible = true;
    }

    public void SetPhase(float phase) => _beam.SetInstanceShaderParameter(PhaseParameter, phase);
}
