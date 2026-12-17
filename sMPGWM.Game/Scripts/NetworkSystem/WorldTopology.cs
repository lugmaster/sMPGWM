using System;
using System.Collections.Generic;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.MovementSystem;
using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Scripts.NetworkSystem;

/// <summary>Reliable participant presence, entity existence and control assignments in one atomic transaction.</summary>
public sealed record WorldTopology(ParticipantBinding[] Participants, EntitySpawnRecord[] Entities)
{
    public const int MaxEntities = 128;

    public bool IsValid()
    {
        if (Participants.Length > MovementWire.MaxPlayers || Entities.Length > MaxEntities) return false;
        var unassigned = new Dictionary<string, ShipDefinition>(Entities.Length, StringComparer.Ordinal);
        foreach (var entity in Entities)
        {
            if (!Guid.TryParseExact(entity.EntityId, "N", out _) ||
                !GameplayDefinitions.Current.Ships.TryGetById(entity.ShipId, out var definition) ||
                !unassigned.TryAdd(entity.EntityId, definition) || !entity.Position.IsFinite() ||
                !float.IsFinite(entity.Rotation) || !entity.Velocity.IsFinite()) return false;
        }

        var peers = new HashSet<int>(Participants.Length);
        foreach (var participant in Participants)
        {
            if (participant.Peer <= 0 || !peers.Add(participant.Peer) ||
                participant.Generation < 0 || participant.Generation > MovementWire.MaxTick) return false;
            if (participant.Entity == "") continue;
            if (!unassigned.Remove(participant.Entity, out var ship) || ship.Enemy != null) return false;
        }
        return true;
    }
}
