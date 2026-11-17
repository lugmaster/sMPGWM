using sMPGWM.Scripts.GamePlaySystem;

namespace sMPGWM.Scripts.ShipSystem;

public partial class ShipController
{
    internal void CommitConfiguration(SimulationStep step) => Runtime.CommitConfiguration(step.Tick);

    internal void AdvanceResources(SimulationStep step)
    {
        var input = InputState;
        Runtime.SetAfterburner(input.Afterburner && !input.Brake && input.Direction.LengthSquared() > .01f);
        Runtime.AdvanceResources(step);
    }

    internal void Simulate(SimulationStep step) => Simulate(step.DeltaSeconds);
}
