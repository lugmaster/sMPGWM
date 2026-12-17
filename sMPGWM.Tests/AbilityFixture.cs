using sMPGWM.Scripts.AbilitySystem;

namespace sMPGWM.Tests;

internal static class AbilityFixture
{
    internal static AbilityActivationResult Cast(this AbilityRuntime runtime, string id, AbilityActivationContext context,
        long tick, double cooldown = 0, long owner = 1)
    {
        var item = id switch
        {
            "cloak" => "cloaking_device",
            "shortRangeTeleport" => "short_range_teleporter",
            "shieldBlock" => "shield_blocker",
            "raiseHealth" => "repair_drone",
            "salvageDrones" => "salvage_drones",
            "energyProductionSurge" => "battery_drones",
            "disrupted" => "disrupter_drone",
            _ => null
        };
        var entry = item == null ? new AbilitySourceEntry(id, cooldown, []) :
            runtime.GameplayCatalogues.Items.GetById(item).Abilities[0];
        return runtime.ActivateEntry(entry, context, tick, owner, null, 0);
    }
}
