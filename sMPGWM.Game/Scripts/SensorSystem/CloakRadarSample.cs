using Godot;
using sMPGWM.Scripts.GamePlaySystem;

namespace sMPGWM.Scripts.SensorSystem;

internal readonly record struct CloakRadarSample(long Tick, Vector2 Position)
{
    public const int Interval = 2 * SimulationTiming.StepsPerSecond;
    public const int Duration = SimulationTiming.StepsPerSecond / 5;
}
