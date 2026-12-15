using sMPGWM.Scripts.GamePlaySystem;

namespace sMPGWM.Scripts.ShipSystem;

public readonly record struct EnemyAbility(string Ability, double CooldownSeconds)
{
    public long CooldownTicks => SimulationTiming.MillisecondsToTicks(CooldownSeconds * 1000);
}
