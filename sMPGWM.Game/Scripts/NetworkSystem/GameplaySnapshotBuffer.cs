using System.Collections.Generic;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.StatSystem;

namespace sMPGWM.Scripts.NetworkSystem;

internal sealed class GameplaySnapshotBuffer : ShipGameplaySyncState
{
    public string Entity = "";

    public GameplaySnapshotEntry ToEntry() => new(Entity, Revision, Current, Behaviours.ToArray(),
        FactionId, Conditions.ToArray(), Stats, EnergyCurrent, EnergyDepleted, ShieldProtectionAvailable,
        ShieldDowntimeDeadline, AuthoritativeTick, ConfigurationRevision)
    {
        AfterburnerActive = AfterburnerActive, Configuration = Configuration,
        HealthCurrent = HealthCurrent, Cooldowns = Cooldowns.ToArray()
    };
}
