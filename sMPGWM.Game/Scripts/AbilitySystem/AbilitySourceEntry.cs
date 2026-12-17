using System.Collections.Generic;
using sMPGWM.Scripts.GamePlaySystem;

namespace sMPGWM.Scripts.AbilitySystem;

public readonly record struct AbilitySourceEntry(string AbilityId, double CooldownMs, IReadOnlyList<AbilityCost> Costs)
{
    public long CooldownTicks => CooldownMs == 0 ? 0 : SimulationTiming.MillisecondsToTicks(CooldownMs);
    public double EnergyCost
    {
        get
        {
            var total = 0d;
            for (var i = 0; i < Costs.Count; i++) total += Costs[i].Amount;
            return total;
        }
    }
}
