using Godot;

namespace sMPGWM.Scripts.AsteroidSystem;

public partial class AsteroidBody : StaticBody2D
{
    public long AsteroidInstanceId { get; internal set; }
}
