using System;
using Godot;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Scripts.VfxSystem;

internal sealed class DroneSwarm
{
    private const float GoldenAngle = 2.399963f;
    private static readonly (float Speed, float Reach, float Turn)[] Passes =
    [
        (3.78f, .69f, .84f), (3.42f, .85f, .96f), (4.32f, .64f, 1.08f),
        (3.96f, .80f, 1.2f), (3.60f, .95f, .84f), (3.24f, .74f, .96f)
    ];
    internal static int Count => Passes.Length;
    private readonly (int Pulse, Vector2 Impact)[] _contacts = new (int, Vector2)[Count];
    private DroneHull _hull = null!;
    private DronePresentationProfile _profile = null!;
    private ShipController? _caster;
    private ShipController _target = null!;
    private Vector2 _origin;
    private float _flight, _angle, _turnDirection, _pace;
    private long _tick;
    internal long Sequence { get; private set; }
    internal bool Local { get; private set; }

    internal void Start(in AcceptedDroneLaunch launch, DronePresentationProfile profile,
        ShipController caster, ShipController target, bool local)
    {
        Sequence = launch.Sequence;
        Local = local;
        _tick = launch.Tick;
        _caster = caster;
        _target = target;
        _origin = launch.Origin;
        _profile = profile;
        _hull = ShipPreparation.Get(target.Definition.Presentation).DroneHull;
        _angle = launch.Sequence % 4096 * GoldenAngle % Mathf.Tau;
        _turnDirection = launch.Sequence % 2 == 0 ? 1 : -1;
        _pace = .92f + .04f * (launch.Sequence % 5);
        for (var i = 0; i < Count; i++) _contacts[i].Pulse = -1;
    }

    internal void Release()
    {
        _caster = null;
        _target = null!;
    }

    private static bool Visible(ShipController ship, ShipRuntime? observer) =>
        GodotObject.IsInstanceValid(ship) && !ship.IsQueuedForDeletion() && ship.IsVisibleInTree() &&
        (ship.LocallyControlled || ship.ShipRuntime.IsVisibleTo(observer));

    internal bool Present(double tick, ShipRuntime? observer, Rect2 view, DroneBatch batch, DroneSoundPool sounds, int slot)
    {
        var elapsed = tick - _tick;
        if (elapsed < 0) return true;
        if (elapsed >= _profile.DurationTicks || !Visible(_target, observer)) return false;
        var runtime = _target.ShipRuntime;
        // A launch may precede the replicated revive or status change.
        if (runtime.AuthoritativeTick >= _tick && (!runtime.IsAlive ||
            _profile.BehaviourId is { } id && !runtime.ShipEffectState.Contains(id, default))) return false;

        var target = _target.ShipPresentation.Visuals.GlobalTransform;
        var age = (float)(elapsed * SimulationTiming.DeltaSeconds);
        if (_caster != null)
        {
            if (!Visible(_caster, observer)) return false;
            if (elapsed <= 3) _origin = _caster.ShipPresentation.Visuals.GlobalTransform * _caster.ShipRuntime.ToolFixturePoint;
            _caster = null;
            _flight = Mathf.Clamp(.24f + _origin.DistanceTo(target.Origin) / 1150, .24f, .74f);
        }
        var center = _origin.Lerp(target.Origin, Mathf.SmoothStep(0, _flight, age));
        sounds.Submit(slot, center);
        var radius = _hull.SwarmRadius;
        if (age >= _flight + .1f && !view.Grow(radius + 40).HasPoint(target.Origin)) return true;

        var remaining = (float)((_profile.DurationTicks - elapsed) * SimulationTiming.DeltaSeconds);
        var fade = Mathf.SmoothStep(0, .18f, remaining);
        var rotation = target.Rotation;
        var sweep = (age - _flight) * _pace;
        for (var i = 0; i < Count; i++)
        {
            var time = age - i * .018f;
            if (time < 0) break;
            var travel = Mathf.Min(time / _flight, 1);
            // Each pass bends across the hull. Turn its long axis between sweeps.
            var (speed, reach, turn) = Passes[i];
            var drift = turn * sweep + .24f * Mathf.Sin(i * 1.7f + 2.8f * sweep);
            var angle = _angle + _turnDirection * (drift - i * GoldenAngle);
            var axis = Vector2.FromAngle(angle);
            var pass = speed * sweep + i * (Mathf.Pi / Count);
            var (across, along) = MathF.SinCos(pass);
            var bend = .15f + .105f * Mathf.Sin(i * GoldenAngle + 3.55f * sweep);
            var offset = (axis * (along * reach) - axis.Orthogonal() * (_turnDirection * across * bend)) * radius;
            var body = _origin.Lerp(target.Origin, Mathf.SmoothStep(0, 1, travel)) +
                offset * (travel * (2 - travel));
            var alpha = fade * Mathf.SmoothStep(0, .045f, time);
            var clock = time + i * .13f;
            if (travel < 1)
            {
                var heading = _origin - target.Origin - offset;
                var direction = Mathf.LerpAngle(heading.Angle(), offset.Angle(), Mathf.SmoothStep(.6f, 1, travel));
                batch.Add(body, Vector2.FromAngle(direction), 0, _profile.Tint, alpha, 0, clock);
                continue;
            }

            var cycles = (age - _flight) * 2.4f + (float)i / Count;
            var pulse = (int)cycles;
            var phase = cycles - pulse;
            ref var contact = ref _contacts[i];
            // Aim across the pass so the drone doesn't fly through its own beam contact.
            if (contact.Pulse != pulse)
            {
                var side = Mathf.Sin(pass + .14f * speed * _pace) >= 0 ? -_turnDirection : _turnDirection;
                contact = (pulse, _hull.Impact(angle + side * Mathf.Pi * .5f - rotation));
            }
            var beam = body - target * contact.Impact;
            var length = beam.Length();
            batch.Add(body, length > .01f ? beam / length : axis, length, _profile.Tint, alpha, phase, clock);
        }
        return true;
    }
}
