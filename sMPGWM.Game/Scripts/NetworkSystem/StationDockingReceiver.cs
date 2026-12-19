using System;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.SpaceStationSystem;
using sMPGWM.Scripts.WorldSystem;
using Array = Godot.Collections.Array;

namespace sMPGWM.Scripts.NetworkSystem;

public sealed class StationDockingReceiver
{
    private readonly ShipController?[] _ships = new ShipController[WorldTopology.MaxEntities];
    private readonly StationDockingState[] _states = new StationDockingState[WorldTopology.MaxEntities];

    public bool Apply(GameWorld world, Array rows, Func<int, string?> resolve, bool baseline, int liftOffEntity = 0)
    {
        if (rows.Count > _ships.Length || liftOffEntity < 0 ||
            baseline && (rows.Count != world.Entities.Count || liftOffEntity != 0)) return false;
        var liftOffRow = -1;
        var count = rows.Count;
        try
        {
            for (var index = 0; index < count; index++)
            {
                if (rows[index].VariantType != Godot.Variant.Type.Array ||
                    !StationDockingCodec.TryDecode(rows[index].AsGodotArray(), out var entity, out var state) ||
                    resolve(entity) is not { } name || !world.Entities.TryGetValue(name, out var ship)) return false;
                for (var previous = 0; previous < index; previous++)
                    if (ReferenceEquals(_ships[previous], ship)) return false;
                if (entity == liftOffEntity)
                {
                    if (state.HasPermission) return false;
                    liftOffRow = index;
                }
                _ships[index] = ship;
                if (state.Revision < ship.Docking.Revision) state = ship.Docking;
                if (state.Revision == ship.Docking.Revision && state != ship.Docking ||
                    !world.ValidateDockingState(ship, state)) return false;
                _states[index] = state;
            }
            if (liftOffEntity != 0 && liftOffRow < 0) return false;
            foreach (var first in world.Ships)
            {
                var firstState = EffectiveState(first, count);
                if (!firstState.HasPermission) continue;
                foreach (var second in world.Ships)
                {
                    if (ReferenceEquals(first, second)) continue;
                    var secondState = EffectiveState(second, count);
                    if (secondState.HasPermission && firstState.StationId == secondState.StationId &&
                        firstState.HubIndex == secondState.HubIndex) return false;
                }
            }
            for (var index = 0; index < count; index++)
            {
                var present = !baseline && (_states[index].IsDocked || index == liftOffRow);
                if (!world.ApplyDockingState(_ships[index]!, _states[index], present)) return false;
            }
            return true;
        }
        finally { System.Array.Clear(_ships, 0, count); }
    }

    private StationDockingState EffectiveState(ShipController ship, int count)
    {
        for (var index = 0; index < count; index++)
            if (ReferenceEquals(_ships[index], ship)) return _states[index];
        return ship.Docking;
    }
}
