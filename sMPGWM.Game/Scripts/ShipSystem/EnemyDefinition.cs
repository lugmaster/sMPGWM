using System.Collections.Generic;
using sMPGWM.Scripts.StatSystem;

namespace sMPGWM.Scripts.ShipSystem;

public sealed record EnemyDefinition(ResolvedShipStats Stats, IReadOnlyList<EnemyAbility> Abilities,
    IReadOnlyList<EnemyDrop> Drops, EnemyWeaponDefinition Weapon)
{
    internal bool TryGetAbility(string id, out EnemyAbility ability)
    {
        for (var i = 0; i < Abilities.Count; i++)
            if (Abilities[i].Ability == id) { ability = Abilities[i]; return true; }
        ability = default;
        return false;
    }
}
