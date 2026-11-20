using Godot;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Tests.Support;

internal sealed class TestWorldContext : IDisposable
{
    private bool _disposed;
    internal GameWorld GameWorld { get; }

    internal TestWorldContext(ILoadout? loadout = null, bool authoritative = true)
    {
        GameWorld = new GameWorld { AuthoritativeItems = authoritative, Loadout = loadout };
        try
        {
            ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(GameWorld);
        }
        catch
        {
            GameWorld.Free();
            throw;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (GodotObject.IsInstanceValid(GameWorld)) GameWorld.Free();
    }
}
