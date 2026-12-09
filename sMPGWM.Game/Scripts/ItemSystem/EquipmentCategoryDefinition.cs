using System.Collections.Generic;
using sMPGWM.Scripts.GameplayDataSystem;

namespace sMPGWM.Scripts.ItemSystem;

public sealed record EquipmentCategoryDefinition(string Id, string DisplayName, IReadOnlyList<string> AdditionalModifierIds)
    : GameplayDefinition(Id, DisplayName, "", null);
