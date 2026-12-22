using sMPGWM.Scripts.GameplayDataSystem;

namespace sMPGWM.Scripts.WeaponSystem;

internal sealed record WeaponArchetypeDefinition(string Id, double SetBonusPercent)
    : GameplayDefinition(Id, Id, string.Empty, null);
