using sMPGWM.Scripts.UtilitySystem.UiComponents;
using System.Collections.Generic;
using sMPGWM.Scripts.GameplayDataSystem;

namespace sMPGWM.Scripts.AbilitySystem;

public sealed record AbilityDefinition(
    string Id, string DisplayName, string Description, IconDefinition? Icon,
    string TargetingId, string EffectId, ActivationKind Activation, IReadOnlyList<string> BlockedByConditions)
    : GameplayDefinition(Id, DisplayName, Description, Icon);
