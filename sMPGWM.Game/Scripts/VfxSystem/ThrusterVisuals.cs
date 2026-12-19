using System.Collections.Generic;
using Godot;
using sMPGWM.Scripts.MovementSystem;
using sMPGWM.Scripts.GamePlaySystem;

namespace sMPGWM.Scripts.VfxSystem;

internal sealed class ThrusterVisuals
{
    private static readonly StringName Phase = new("phase");
    private static readonly StringName Throttle = new("throttle");
    private readonly (ColorRect Flame, GpuParticles2D Sparks)[] _jets;
    private Vector3 _throttle;
    private FlightState? _state;

    internal ThrusterVisuals(Node2D parent, Vector2 textureSize, IReadOnlyList<(Vector2 Start, Vector2 End)> spans)
    {
        _jets = new (ColorRect, GpuParticles2D)[spans.Count];
        for (var i = 0; i < spans.Count; i++)
        {
            var (start, end) = spans[i];
            var nozzle = GamePlayProvider.CreateThruster();
            nozzle.Name = "Thruster" + i;
            nozzle.Position = (start + end + Vector2.One - textureSize) * .5f;
            nozzle.Rotation = (end - start).Angle() - Mathf.Pi * .5f;
            nozzle.Scale = Vector2.One * ((start.DistanceTo(end) + 1) / 17f);
            parent.AddChild(nozzle);
            var flame = nozzle.GetNode<ColorRect>("Flame");
            flame.SetInstanceShaderParameter(Phase, i * 7.13f + (nozzle.GetInstanceId() % 997) * .013f);
            _jets[i] = (flame, nozzle.GetNode<GpuParticles2D>("Sparks"));
        }
    }

    internal void Update(FlightState? state, double delta)
    {
        var target = state switch
        {
            FlightState.Afterburning => new Vector3(1, 1, 0),
            FlightState.Accelerating => new Vector3(.88f, 0, 0),
            FlightState.FlyingMaxSpeed => new Vector3(.76f, 0, 1),
            FlightState.Idle => new Vector3(0, _throttle.Y, _throttle.Z),
            _ => Vector3.Zero
        };
        if (state == _state && _throttle == target) return;
        _throttle = state == null ? target : _throttle.MoveToward(target, (float)delta * 12);
        foreach (var (flame, sparks) in _jets)
        {
            flame.Visible = _throttle.X > 0;
            flame.SetInstanceShaderParameter(Throttle, _throttle);
            if (state == _state) continue;
            sparks.Visible = state != null;
            sparks.Emitting = target.X > 0;
            if (target.X == 0) continue;
            sparks.Modulate = state == FlightState.Afterburning ? new Color(.25f, .54f, 1) : new Color(1, .6f, .16f);
            sparks.AmountRatio = state == FlightState.Afterburning ? 1 : state == FlightState.FlyingMaxSpeed ? .35f : .65f;
            sparks.Scale = new Vector2(target.X, 1);
        }
        _state = state;
    }
}
