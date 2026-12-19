using System.Collections.Generic;
using Godot;
using sMPGWM.Scripts.MovementSystem;
using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Scripts.VfxSystem;

internal sealed class EngineFeedback
{
    private readonly EngineAudio _audio;
    private readonly ThrusterVisuals _rear;
    private readonly List<(ShipManeuver Triggers, ThrusterVisuals Jets)> _maneuverJets = new();
    private readonly bool _simple;
    private bool _running;

    internal EngineFeedback(Node2D parent, Vector2 textureSize, ShipDefinition ship)
    {
        var definition = ship.Presentation;
        _simple = definition.EngineMode == EngineMode.Simple;
        _audio = new(parent, ship);
        _rear = new(parent, textureSize, definition.Thrusters, ThrusterGroup.Rear);
        Add(definition.ReverseThrusters, ThrusterGroup.Reverse, ShipManeuver.Reverse);
        Add(definition.NorthThrusters, ThrusterGroup.North, ShipManeuver.StrafeRight);
        Add(definition.SouthThrusters, ThrusterGroup.South, ShipManeuver.StrafeLeft);
        Add(definition.NorthYawThrusters, ThrusterGroup.NorthYaw, ShipManeuver.StrafeRight | ShipManeuver.TurnLeft);
        Add(definition.SouthYawThrusters, ThrusterGroup.SouthYaw, ShipManeuver.StrafeLeft | ShipManeuver.TurnRight);

        void Add(IReadOnlyList<(Vector2 Start, Vector2 End)> spans, ThrusterGroup group, ShipManeuver triggers)
        {
            if (spans.Count != 0) _maneuverJets.Add((triggers, new(parent, textureSize, spans, group)));
        }
    }

    internal void Update(FlightState state, ShipManeuver maneuver, double delta, bool locallyControlled)
    {
        var active = ShipManeuver.None;
        foreach (var (triggers, jets) in _maneuverJets)
        {
            var selected = triggers & maneuver;
            active |= selected;
            jets.Update(selected != ShipManeuver.None ? FlightState.FlyingMaxSpeed : null, delta);
        }

        if (_simple && state == FlightState.Idle && active == ShipManeuver.None)
        {
            Stop();
            return;
        }
        if (_simple && state != FlightState.Idle) state = FlightState.FlyingMaxSpeed;
        else if (state == FlightState.Floating) state = FlightState.Idle;

        _running = true;
        var forward = (maneuver & ShipManeuver.Forward) != 0;
        var useRear = forward || (active == ShipManeuver.None && (_simple || state == FlightState.Idle));
        var cruiseLoop = (active & (ShipManeuver.Reverse | ShipManeuver.StrafeLeft | ShipManeuver.StrafeRight)) != 0;
        _audio.Update(cruiseLoop && !forward ? null : state, delta, locallyControlled, cruiseLoop);
        _rear.Update(useRear ? state : null, delta);
    }

    internal void Stop()
    {
        if (!_running) return;
        _running = false;
        _audio.Update(null, 0, false);
        _rear.Update(null, 0);
        foreach (var (_, jets) in _maneuverJets) jets.Update(null, 0);
    }
}
