using Godot;
using sMPGWM.Scripts.MovementSystem;
using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Scripts.VfxSystem;

internal sealed class EngineFeedback(Node2D parent, Vector2 textureSize, ShipDefinition ship)
{
    private readonly EngineAudio _audio = new(parent, ship);
    private readonly ThrusterVisuals _thrusters = new(parent, textureSize, ship.Presentation.Thrusters);
    private bool _running;

    internal void Update(FlightState state, double delta, bool locallyControlled)
    {
        if (ship.Presentation.EngineMode == EngineMode.Simple)
        {
            if (state == FlightState.Idle)
            {
                Stop();
                return;
            }
            state = FlightState.FlyingMaxSpeed;
        }
        else if (state == FlightState.Floating) state = FlightState.Idle;

        _running = true;
        _audio.Update(state, delta, locallyControlled);
        _thrusters.Update(state, delta);
    }

    internal void Stop()
    {
        if (!_running) return;
        _running = false;
        _audio.Update(null, 0, false);
        _thrusters.Update(null, 0);
    }
}
