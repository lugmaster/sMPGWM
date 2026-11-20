using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using sMPGWM.Scripts.GamePlaySystem;

namespace sMPGWM.Scripts.WorldSystem;

internal sealed class SquadMembershipIndex
{
    private readonly Dictionary<int, List<HostileShipAgent>> _squads = new();
    private readonly Dictionary<HostileShipAgent, int> _memberships = new();

    internal ReadOnlySpan<HostileShipAgent> GetMembers(int squad) =>
        _squads.TryGetValue(squad, out var members) ? CollectionsMarshal.AsSpan(members) : [];

    internal void Add(HostileShipAgent agent)
    {
        Remove(agent);
        if (agent.SquadId == 0) return;
        if (!_squads.TryGetValue(agent.SquadId, out var members))
            _squads.Add(agent.SquadId, members = new List<HostileShipAgent>());
        members.Add(agent);
        _memberships.Add(agent, agent.SquadId);
    }

    internal void Remove(HostileShipAgent agent)
    {
        if (!_memberships.Remove(agent, out var squad)) return;
        var members = _squads[squad];
        members.Remove(agent);
        if (members.Count == 0) _squads.Remove(squad);
    }
}
