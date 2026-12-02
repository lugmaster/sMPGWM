using System;
using System.Collections.Generic;
using Godot;

namespace sMPGWM.Scripts.UniverseSystem;

public sealed class CelestialRuntime
{
    public int Id => Body.Id;
    public string CelestialId => Definition.Id;
    public string GameType => Definition.GameType;
    public UniverseBody Body { get; }
    public UniverseCelestialDefinition Definition { get; }
    public Vector2 Position => Body.Position;
    public float Radius { get; }
    public IReadOnlyList<string> Resources { get; }
    public CelestialResidency Residency { get; internal set; }

    public CelestialRuntime(UniverseBody body, UniverseManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(body);
        ArgumentNullException.ThrowIfNull(manifest);
        if (!float.IsFinite(manifest.ParallaxFactor) || manifest.ParallaxFactor is < 0.01f or > 1)
            throw new ArgumentOutOfRangeException(nameof(manifest));
        Body = body;
        Definition = manifest.Celestials[body.CelestialIndex];
        Radius = body.Radius / manifest.ParallaxFactor;
        Resources = manifest.Resources.GetResources(GameType);
    }
}
