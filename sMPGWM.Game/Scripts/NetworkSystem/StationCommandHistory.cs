using sMPGWM.Scripts.SpaceStationSystem;

namespace sMPGWM.Scripts.NetworkSystem;

internal sealed class StationCommandHistory
{
    private long _request;
    private long _generation;
    private int _entity;
    private int _command;
    private long _station;
    private StationDockingResult _result;

    internal bool TryRepeat(long request, int entity, long generation, int command, long station,
        out StationDockingResult result)
    {
        result = _result;
        return request == _request && entity == _entity && generation == _generation && command == _command && station == _station;
    }

    internal bool IsNew(long request) => request > _request && request < long.MaxValue;

    internal void Complete(long request, int entity, long generation, int command, long station, StationDockingResult result)
    {
        _request = request;
        _entity = entity;
        _generation = generation;
        _command = command;
        _station = station;
        _result = result;
    }
}
