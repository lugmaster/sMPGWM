using System;
using Godot;
using sMPGWM.Scripts.GameConfigSystem;
using sMPGWM.Scripts.GamePlaySystem;

namespace sMPGWM.Scripts.PlayerControllerSystem;

internal struct VerticalCameraLookAhead
{
    private const float AimDeadZone = .2f;
    private const int HoldSteps = SimulationTiming.StepsPerSecond / 10;
    private int _candidate;
    private int _heldSteps;
    private int _direction;
    private float _target;
    private float _follow;

    internal float Blend { get; private set; }

    internal void Step(float aimY)
    {
        // Keep the last view through horizontal aim and brief reversals.
        var direction = Math.Abs(aimY) < AimDeadZone ? 0 : Math.Sign(aimY);
        if (direction != _candidate)
        {
            _candidate = direction;
            _heldSteps = 0;
        }
        if (direction != 0 && direction != _direction && ++_heldSteps >= HoldSteps)
            _direction = direction;

        if (Blend == _direction) return;
        // Cascaded lerps ease acceleration and carry momentum through reversals.
        var weight = GameConfig.CameraVerticalLookAheadWeight;
        _target = Mathf.Lerp(_target, _direction, weight);
        _follow = Mathf.Lerp(_follow, _target, weight);
        Blend = Mathf.Lerp(Blend, _follow, weight);
        if (Math.Abs(Blend - _direction) < .0005f)
            _target = _follow = Blend = _direction;
    }
}
