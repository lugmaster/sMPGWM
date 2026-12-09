using System.Collections.Generic;
using sMPGWM.Scripts.GameplayDataSystem;

namespace sMPGWM.Scripts.ItemSystem;

public sealed record IngredientQualityDefinition(string Id, string DisplayName, string Description,
    IReadOnlyList<ModifierSlotDefinition> ModifierSlots) : GameplayDefinition(Id, DisplayName, Description, null);
