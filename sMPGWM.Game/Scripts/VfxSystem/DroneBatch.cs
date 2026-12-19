using Godot;

namespace sMPGWM.Scripts.VfxSystem;

internal sealed class DroneBatch
{
    private const float Margin = 15;
    private const int Stride = 16;
    private readonly MultiMesh _mesh;
    private readonly MultiMeshInstance2D _renderer;
    private readonly float[] _buffer;
    private Vector2 _origin, _viewSize;
    private int _count;

    internal DroneBatch(Node parent, VfxAssetProvider assets, int capacity)
    {
        _buffer = new float[capacity * Stride];
        _mesh = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform2D,
            UseColors = true, UseCustomData = true, Mesh = assets.DroneQuad,
            InstanceCount = capacity, VisibleInstanceCount = 0
        };
        _renderer = new MultiMeshInstance2D
        {
            Name = "Drones", Multimesh = _mesh, Material = assets.DroneMaterial, ZIndex = 10
        };
        parent.AddChild(_renderer);
    }

    internal void BeginFrame(Rect2 view)
    {
        // The batch is culled as one canvas item. Keep its bounds at the camera even on the first launch.
        _origin = view.GetCenter();
        _renderer.GlobalPosition = _origin;
        if (_viewSize == view.Size) return;
        _viewSize = view.Size;
        _mesh.CustomAabb = new(new(-_viewSize.X * .5f, -_viewSize.Y * .5f, -1), new(_viewSize.X, _viewSize.Y, 2));
    }

    internal void Add(Vector2 body, Vector2 axis, float length, Color tint, float fade, float pulse, float clock)
    {
        // MultiMesh stores two transform rows, RGBA and INSTANCE_CUSTOM per quad.
        // Local +X runs from the contact point through the emitter to the exhaust.
        var i = _count++ * Stride;
        var width = length + 2 * Margin;
        var center = (body - _origin) - axis * (length * .5f);
        _buffer[i] = axis.X * width;
        _buffer[i + 1] = -axis.Y * (2 * Margin);
        _buffer[i + 3] = center.X;
        _buffer[i + 4] = axis.Y * width;
        _buffer[i + 5] = axis.X * (2 * Margin);
        _buffer[i + 7] = center.Y;
        _buffer[i + 8] = tint.R;
        _buffer[i + 9] = tint.G;
        _buffer[i + 10] = tint.B;
        _buffer[i + 11] = fade;
        _buffer[i + 12] = length;
        _buffer[i + 13] = pulse;
        _buffer[i + 14] = clock;
        _buffer[i + 15] = Margin;
    }

    internal void Flush()
    {
        if (_count != 0) _mesh.Buffer = _buffer;
        _mesh.VisibleInstanceCount = _count;
        _count = 0;
    }
}
