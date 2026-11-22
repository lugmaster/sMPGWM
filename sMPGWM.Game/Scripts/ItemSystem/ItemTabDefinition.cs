using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.UtilitySystem.UiComponents;

namespace sMPGWM.Scripts.ItemSystem;

public sealed record ItemTabDefinition(string id, string displayName, string description, IconDefinition icon)
    : GameplayDefinition(id, displayName, description, icon);
