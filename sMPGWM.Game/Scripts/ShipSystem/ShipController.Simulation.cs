using sMPGWM.Scripts.GamePlaySystem;

namespace sMPGWM.Scripts.ShipSystem;

public partial class ShipController
{
    internal void CommitConfiguration(SimulationStep step) => ShipRuntime.CommitConfiguration(step.Tick);

    internal void AdvanceResources(SimulationStep step)
    {
        var input = ShipInputState;
        ShipRuntime.SetAfterburner(input.Afterburner && !input.Brake && input.Direction.LengthSquared() > .01f);
        ShipRuntime.AdvanceResources(step);
    }

    internal void Simulate(SimulationStep step) => Simulate(step.DeltaSeconds);
}
