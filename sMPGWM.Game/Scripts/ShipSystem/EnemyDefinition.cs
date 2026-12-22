using sMPGWM.Scripts.AbilitySystem;
using System.Collections.Generic;
using sMPGWM.Scripts.StatSystem;

namespace sMPGWM.Scripts.ShipSystem;

public sealed record EnemyDefinition(int Tier, ResolvedShipStats Stats, IReadOnlyList<AbilitySourceEntry> Abilities,
    IReadOnlyList<EnemyDrop> Drops, EnemyWeaponDefinition Weapon)
{
    public required float EngagementRange { get; init; }
    public required float RetreatRange { get; init; }
    public bool BrakeRelativeToTarget { get; init; }

    internal bool TryGetAbility(string id, out AbilitySourceEntry ability)
    {
        for (var i = 0; i < Abilities.Count; i++)
            if (Abilities[i].AbilityId == id) { ability = Abilities[i]; return true; }
        ability = default;
        return false;
    }
}
