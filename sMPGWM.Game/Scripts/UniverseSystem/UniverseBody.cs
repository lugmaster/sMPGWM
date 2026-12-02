using Godot;

namespace sMPGWM.Scripts.UniverseSystem;

public sealed record UniverseBody(
    int Id,
    int ParentId,
    int SystemId,
    UniverseBodyRole Role,
    Vector2 Position,
    float Radius,
    int CelestialIndex,
    int SurfaceSeed,
    int FrameIndex,
    float Rotation,
    Vector2 LightOrigin,
    bool FullLight);
