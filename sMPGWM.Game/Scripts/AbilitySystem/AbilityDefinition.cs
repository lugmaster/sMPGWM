using sMPGWM.Scripts.UtilitySystem.UiComponents;
using System.Collections.Generic;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Scripts.AbilitySystem;

public sealed record AbilityDefinition(
    string Id, string DisplayName, string Description, IconDefinition? Icon, IconDefinition? ActiveIcon,
    string TargetingId, TargetCategories Targets, TargetCategories? AffectedTargets,
    string EffectId, AbilityStackingPolicy StackingPolicy, ActivationKind Activation, IReadOnlyList<string> BlockedByConditions)
    : GameplayDefinition(Id, DisplayName, Description, Icon);
