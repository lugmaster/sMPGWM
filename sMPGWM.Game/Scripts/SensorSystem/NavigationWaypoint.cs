using Godot;

namespace sMPGWM.Scripts.SensorSystem;

public readonly record struct NavigationWaypoint(Vector2 Position, int CelestialIndex = -1);
