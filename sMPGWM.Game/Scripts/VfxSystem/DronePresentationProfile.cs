using Godot;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;

namespace sMPGWM.Scripts.VfxSystem;

internal sealed record DronePresentationProfile(Color Tint, long DurationTicks, string? BehaviourId)
{
    internal static DronePresentationProfile?[] Prepare(GameplayCatalogues data)
    {
        var profiles = new DronePresentationProfile?[data.Items.All.Count];
        for (var i = 0; i < profiles.Length; i++)
        {
            if (data.Items.All[i] is not ConsumableItemDefinition { CategoryId: "drone" } drone) continue;
            if (!data.AbilityDefinitions.TryGetPlan(drone.Abilities[0].AbilityId, out var plan)) continue;
            var behaviour = plan.Behaviour;
            profiles[i] = new(drone.EffectColor, behaviour?.DurationTicks ?? 2 * SimulationTiming.StepsPerSecond,
                behaviour?.Definition.Id);
        }
        return profiles;
    }
}
