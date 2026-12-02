using System;
using Godot;
using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Scripts.AbilitySystem;

public partial class NativeCircularArea : Area2D
{
    private readonly CollisionShape2D _collision;
    private ulong _activationFrame;
    private bool _released;
    public bool Active { get; private set; }
    public bool ReadyForMembership { get; private set; }
    public event Action<ShipController>? Entered;
    public event Action<ShipController>? Exited;

    public NativeCircularArea(Vector2 position, float radius)
    {
        if (!position.IsFinite() || !float.IsFinite(radius) || radius <= 0)
            throw new ArgumentOutOfRangeException(nameof(radius));
        Position = position;
        CollisionLayer = 0;
        CollisionMask = 2;
        Monitoring = false;
        Monitorable = false;
        _collision = new CollisionShape2D { Shape = new CircleShape2D { Radius = radius }, Disabled = true };
        AddChild(_collision);
        SetPhysicsProcess(false);
        BodyEntered += OnBodyEntered;
        BodyExited += OnBodyExited;
    }

    public void SetActive(bool active)
    {
        if (_released || Active == active) return;
        Active = active;
        ReadyForMembership = false;
        if (active)
        {
            // Let the previous monitoring session flush before admitting a new one.
            _activationFrame = Engine.GetPhysicsFrames();
            SetPhysicsProcess(true);
        }
        else
        {
            SetPhysicsProcess(false);
            SetDeferred(PropertyName.Monitoring, false);
            _collision.SetDeferred(CollisionShape2D.PropertyName.Disabled, true);
        }
    }

    public override void _PhysicsProcess(double delta)
    {
        if (Engine.GetPhysicsFrames() <= _activationFrame) return;
        SetPhysicsProcess(false);
        Callable.From(EnableMonitoring).CallDeferred();
    }

    private void EnableMonitoring()
    {
        if (_released || !Active || Engine.GetPhysicsFrames() <= _activationFrame) return;
        _collision.Disabled = false;
        Monitoring = true;
        ReadyForMembership = true;
    }

    private void OnBodyEntered(Node2D body)
    {
        if (ReadyForMembership && body is ShipController ship) Entered?.Invoke(ship);
    }

    private void OnBodyExited(Node2D body)
    {
        if (ReadyForMembership && body is ShipController ship) Exited?.Invoke(ship);
    }

    public void Release()
    {
        if (_released) return;
        SetActive(false);
        _released = true;
        BodyEntered -= OnBodyEntered;
        BodyExited -= OnBodyExited;
        Entered = null;
        Exited = null;
        QueueFree();
    }
}
