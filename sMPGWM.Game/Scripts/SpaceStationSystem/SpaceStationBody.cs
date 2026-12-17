using Godot;

namespace sMPGWM.Scripts.SpaceStationSystem;

public partial class SpaceStationBody : StaticBody2D
{
    public long StationInstanceId { get; internal set; }
    internal int FactionId { get; set; }
}
