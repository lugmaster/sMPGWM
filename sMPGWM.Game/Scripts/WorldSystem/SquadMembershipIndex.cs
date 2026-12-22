using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.MovementSystem;
using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Scripts.WorldSystem;

internal sealed class SquadMembershipIndex
{
    private sealed class Squad
    {
        internal readonly List<HostileShipAgent> Members = new();
        internal readonly List<ShipController> Detected = new(MovementWire.MaxPlayers);
        internal long DetectionTick = -1;
    }

    private readonly Dictionary<(int Squad, long Station), Squad> _squads = new();
    private readonly Dictionary<HostileShipAgent, (int Squad, long Station)> _memberships = new();
    private readonly List<ShipController> _soloDetections = new(MovementWire.MaxPlayers);

    internal ReadOnlySpan<HostileShipAgent> GetMembers(int squad, long station = 0) =>
        _squads.TryGetValue((squad, station), out var group) ? CollectionsMarshal.AsSpan(group.Members) : [];

    internal ReadOnlySpan<ShipController> GetDetectedPlayers(GameWorld world, HostileShipAgent agent, long tick)
    {
        if (agent.SquadId == 0 || !_squads.TryGetValue((agent.SquadId, agent.StationId), out var squad))
        {
            DetectPlayers(world, [agent], _soloDetections, tick);
            return CollectionsMarshal.AsSpan(_soloDetections);
        }

        // Take one snapshot before any member changes its target this tick.
        if (squad.DetectionTick != tick)
        {
            DetectPlayers(world, CollectionsMarshal.AsSpan(squad.Members), squad.Detected, tick);
            squad.DetectionTick = tick;
        }
        return CollectionsMarshal.AsSpan(squad.Detected);
    }

    private static void DetectPlayers(GameWorld world, ReadOnlySpan<HostileShipAgent> members,
        List<ShipController> detected, long tick)
    {
        detected.Clear();
        foreach (var player in world.Participants)
        {
            if (player.ControlledShip is not { } candidate || !candidate.ShipRuntime.IsAlive ||
                candidate.ShipRuntime.IsCloaked) continue;
            foreach (var member in members)
            {
                if (!member.Detects(candidate, tick)) continue;
                detected.Add(candidate);
                break;
            }
        }
    }

    internal void Add(HostileShipAgent agent)
    {
        Remove(agent);
        if (agent.SquadId == 0) return;
        var key = (agent.SquadId, agent.StationId);
        if (!_squads.TryGetValue(key, out var squad))
            _squads.Add(key, squad = new Squad());
        squad.Members.Add(agent);
        squad.DetectionTick = -1;
        _memberships.Add(agent, key);
    }

    internal void Remove(HostileShipAgent agent)
    {
        if (!_memberships.Remove(agent, out var key)) return;
        var squad = _squads[key];
        squad.Members.Remove(agent);
        squad.DetectionTick = -1;
        if (squad.Members.Count == 0) _squads.Remove(key);
    }
}
