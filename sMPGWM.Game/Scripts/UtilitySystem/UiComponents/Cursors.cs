using Godot;

namespace sMPGWM.Scripts.UtilitySystem.UiComponents;

internal static class Cursors
{
    private static readonly Vector2 DefaultTip = new(18, 10);
    private static readonly Vector2 DisabledTip = new(6, 6);
    private static CursorTextureProvider? _provider;
    private static CursorKind _world;
    private static bool? _placement;
    internal static CursorKind Current { get; private set; }

    internal static void Initialize()
    {
        if (_provider != null) return;
        _provider = new();
        Input.SetCustomMouseCursor(_provider.Default, Input.CursorShape.Arrow, DefaultTip);
        Input.SetCustomMouseCursor(_provider.Default, Input.CursorShape.CanDrop, DefaultTip);
        Input.SetCustomMouseCursor(_provider.Disabled, Input.CursorShape.Forbidden, DisabledTip);
    }

    internal static void SetWorld(CursorKind cursor)
    {
        _world = cursor;
        Refresh();
    }

    internal static void SetPlacement(bool? canDrop)
    {
        _placement = canDrop;
        Refresh();
    }

    internal static Texture2D TextureFor(CursorKind cursor)
    {
        var provider = _provider ?? throw new System.InvalidOperationException("Cursor textures are not initialized.");
        return cursor switch
        {
            CursorKind.RedCrosshair => provider.Red,
            CursorKind.LightBlueCrosshair => provider.LightBlue,
            CursorKind.Disabled => provider.Disabled,
            _ => provider.Default
        };
    }

    private static void Refresh()
    {
        var next = _placement switch { false => CursorKind.Disabled, true => CursorKind.Default, null => _world };
        if (next == Current || _provider == null) return;
        var texture = TextureFor(next);
        var hotspot = next switch
        {
            CursorKind.Default => DefaultTip,
            CursorKind.Disabled => DisabledTip,
            _ => texture.GetSize() / 2
        };
        Input.SetCustomMouseCursor(texture, Input.CursorShape.Arrow, hotspot);
        Current = next;
    }

    internal static void Release()
    {
        Input.SetCustomMouseCursor(null, Input.CursorShape.Arrow);
        Input.SetCustomMouseCursor(null, Input.CursorShape.CanDrop);
        Input.SetCustomMouseCursor(null, Input.CursorShape.Forbidden);
        _world = Current = CursorKind.Default;
        _placement = null;
        _provider?.Dispose();
        _provider = null;
    }
}
