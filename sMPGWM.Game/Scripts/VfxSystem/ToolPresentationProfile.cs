using System;
using Godot;

namespace sMPGWM.Scripts.VfxSystem;

public sealed class ToolPresentationProfile
{
    public ToolPresentationDefinition Definition { get; }
    public PackedScene Beam { get; }
    public ShaderMaterial Material { get; }
    public PreparedSoundEffect? Audio { get; }
    public PreparedSoundEffect? MiningLoop { get; }
    internal int NodesPerBeam { get; }

    internal ToolPresentationProfile(ToolPresentationDefinition definition, PackedScene beam, Shader shader,
        PreparedSoundEffect? audio, PreparedSoundEffect? miningLoop)
    {
        Definition = definition;
        Beam = beam;
        Material = new ShaderMaterial { Shader = shader };
        Audio = audio;
        MiningLoop = miningLoop;
        var node = beam.Instantiate() ?? throw new InvalidOperationException("Invalid tool scene: " + beam.ResourcePath);
        try
        {
            if (node is not ToolBeamEffect || node.GetNodeOrNull<Polygon2D>("Beam") == null)
                throw new InvalidOperationException("Expected a ToolBeamEffect with a Polygon2D named Beam: " + beam.ResourcePath);
            NodesPerBeam = 1 + node.FindChildren("*", owned: false).Count;
        }
        finally { node.Free(); }
    }
}
