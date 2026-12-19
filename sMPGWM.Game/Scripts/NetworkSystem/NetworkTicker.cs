using System;
using Godot;
using sMPGWM.Scripts.GamePlaySystem;

namespace sMPGWM.Scripts.NetworkSystem;

public partial class NetworkTicker : Node
{
    public static event Action<float>? HostDelta;
    private static long _tickNumber;
    public override void _PhysicsProcess(double delta)
    {
        _tickNumber++;
        if (_tickNumber % SimulationTiming.StepsPerNetworkTick == 0)
            HostDelta?.Invoke((float)(delta * SimulationTiming.StepsPerNetworkTick));
    }
    public static long GetTicksSinceStart() => _tickNumber;
    public static long GetUncorrectedTick() => _tickNumber;
    public static string GetLogInfo() => $"local Tick: {_tickNumber}";
    public override void _ExitTree() { _tickNumber = 0; HostDelta = null; }
}
