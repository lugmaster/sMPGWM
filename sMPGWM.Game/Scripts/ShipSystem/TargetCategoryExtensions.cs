namespace sMPGWM.Scripts.ShipSystem;

internal static class TargetCategoryExtensions
{
    internal static TargetCategories AllowedWeaponTargets(this ShipRuntime ship) => ship.IsEnemy
        ? TargetCategories.All : TargetCategories.Enemy | TargetCategories.Self | ship.AttackPermissions;

    internal static bool Allows(this TargetCategories categories, ShipRuntime caster, ShipRuntime target) =>
        categories.Allows(caster.FactionId, target.FactionId, ReferenceEquals(caster, target));

    internal static bool Allows(this TargetCategories categories, int sourceFaction, int targetFaction, bool self)
    {
        var category = self ? TargetCategories.Self : ShipRuntime.RelationBetween(sourceFaction, targetFaction) switch
        {
            ShipRelation.Allied => TargetCategories.Allied,
            ShipRelation.Hostile => TargetCategories.Enemy,
            _ => TargetCategories.Neutral
        };
        return (categories & category) != 0;
    }

    internal static bool IsValid(this TargetCategories categories) => (categories & ~TargetCategories.All) == 0;

    internal static string DisplayName(this TargetCategories categories) => categories switch
    {
        TargetCategories.All => "all ships",
        TargetCategories.None => "none",
        _ => categories.ToString()
    };
}
