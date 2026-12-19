using System;
using Godot;

namespace sMPGWM.Scripts.VfxSystem;

public sealed class ToolPresentationProfile
{
    public ToolPresentationDefinition Definition { get; }
    public PackedScene Beam { get; }
    public Shader Shader { get; }
    public PreparedSoundEffect? Audio { get; }

    internal ToolPresentationProfile(ToolPresentationDefinition definition, PackedScene beam, Shader shader, PreparedSoundEffect? audio)
    {
        Definition = definition;
        Beam = beam;
        Shader = shader;
        Audio = audio;
        var node = beam.Instantiate() ?? throw new InvalidOperationException("Invalid tool scene: " + beam.ResourcePath);
        try
        {
            if (node is not ToolBeamEffect || node.GetNodeOrNull<Polygon2D>("Beam") == null)
                throw new InvalidOperationException("Expected a ToolBeamEffect with a Polygon2D named Beam: " + beam.ResourcePath);
        }
        finally { node.Free(); }
    }
}
