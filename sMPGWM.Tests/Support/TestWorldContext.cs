using Godot;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Scripts.SpaceStationSystem;
using sMPGWM.Scripts.UniverseSystem;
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

    internal static void InstallPirateStations(GameWorld world, int count, bool active = true, string stationId = "pirate_station_t2")
    {
        var universe = UniverseGenerator.GenerateDefault();
        world.InstallUniverse(universe);
        var stations = GameplayDefinitions.Current.SpaceStations;
        SpaceStationPreparation.Prepare(stations.All);
        var index = stations.GetIndexById(stationId);
        var snapshots = new SpaceStationSnapshot[count];
        for (var i = 0; i < count; i++)
        {
            var station = new SpaceStationInstance(i + 1, index, universe.SpawnBodyId,
                universe.SpawnPosition + Vector2.Right * (i + 1) * 2000, stations.All[index], 0);
            snapshots[i] = SpaceStationSnapshot.Capture(station) with { Active = active };
        }
        Assert.That(world.ApplySpaceStations(snapshots, true), Is.True);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (GodotObject.IsInstanceValid(GameWorld)) GameWorld.Free();
    }
}
