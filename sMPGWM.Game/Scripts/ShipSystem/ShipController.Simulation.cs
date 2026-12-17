using Godot;
using sMPGWM.Scripts.GamePlaySystem;

namespace sMPGWM.Scripts.ShipSystem;

public partial class ShipController
{
    internal void ResetKinematicTransform()
    {
        // Simulation/idle boundary only: Godot forbids mode changes in native contact callbacks.
        // Reset the previous transform so a teleport cannot sweep across the universe on the next step.
        // Rigid and kinematic share broadphase classification, preserving existing area contacts.
        var rid = GetRid();
        PhysicsServer2D.BodySetMode(rid, PhysicsServer2D.BodyMode.Rigid);
        PhysicsServer2D.BodySetMode(rid, PhysicsServer2D.BodyMode.Kinematic);
        PhysicsServer2D.BodySetState(rid, PhysicsServer2D.BodyState.Transform, GlobalTransform);
    }

    internal void CommitConfiguration(SimulationStep step) => ShipRuntime.CommitConfiguration(step.Tick);

    internal void AdvanceResources(SimulationStep step)
    {
        var input = ShipInputState;
        ShipRuntime.SetAfterburner(input.Afterburner && !input.Brake && input.Direction.LengthSquared() > .01f);
        ShipRuntime.AdvanceResources(step);
        UpdateCloakPing(step.Tick);
    }

    internal void Simulate(SimulationStep step) => Simulate(step.DeltaSeconds);
}
