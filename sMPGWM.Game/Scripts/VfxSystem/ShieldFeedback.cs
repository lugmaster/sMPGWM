using Godot;

namespace sMPGWM.Scripts.VfxSystem;

internal partial class ShieldFeedback : Sprite2D
{
    private const float ActivationSeconds = 1.2f;
    private const float RippleSeconds = .55f;
    private static readonly StringName Activation = new("activation");
    private static readonly StringName Blocking = new("blocking");
    private static readonly StringName Ripples = new("ripples");
    private static readonly StringName[] Origins = [new("hit_a"), new("hit_b"), new("hit_c"), new("hit_d")];
    internal static int RippleCapacity => Origins.Length;
    private bool _blocking;
    private float _activation = 1;
    private Vector4 _ripples = Vector4.One;
    private int _next;

    public override void _Ready() => UpdateVisibility();

    internal void SetOnline(bool online)
    {
        _activation = online ? 0 : 1;
        SetInstanceShaderParameter(Activation, _activation);
        UpdateVisibility();
    }

    internal void SetBlocking(bool blocking)
    {
        if (_blocking == blocking) return;
        _blocking = blocking;
        SetInstanceShaderParameter(Blocking, blocking);
        SetOnline(blocking);
    }

    internal void Impact(Vector2 point)
    {
        SetInstanceShaderParameter(Origins[_next], point);
        _ripples[_next] = 0;
        _next = (_next + 1) % Origins.Length;
        SetInstanceShaderParameter(Ripples, _ripples);
        UpdateVisibility();
    }

    internal void Clear()
    {
        SetBlocking(false);
        if (_activation == 1 && _ripples == Vector4.One) return;
        _activation = 1;
        _ripples = Vector4.One;
        _next = 0;
        SetInstanceShaderParameter(Activation, _activation);
        SetInstanceShaderParameter(Ripples, _ripples);
        UpdateVisibility();
    }

    public override void _Process(double delta)
    {
        if (_activation < 1)
        {
            _activation = Mathf.Min(1, _activation + (float)delta / ActivationSeconds);
            SetInstanceShaderParameter(Activation, _activation);
        }
        if (_ripples != Vector4.One)
        {
            _ripples = (_ripples + Vector4.One * ((float)delta / RippleSeconds)).Min(Vector4.One);
            SetInstanceShaderParameter(Ripples, _ripples);
        }
        if (_activation == 1 && _ripples == Vector4.One) UpdateVisibility();
    }

    private void UpdateVisibility()
    {
        var animating = _activation < 1 || _ripples != Vector4.One;
        Visible = _blocking || animating;
        SetProcess(animating);
    }
}
