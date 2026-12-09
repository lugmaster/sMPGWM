using System.Collections.Generic;
using sMPGWM.Scripts.GameplayDataSystem;

namespace sMPGWM.Scripts.ItemSystem;

public sealed record EquipmentModifierDefinition(string Id, string DisplayName, string Description,
    string StatId, EquipmentModifierOperation Operation, IReadOnlyList<double> TierValues)
    : GameplayDefinition(Id, DisplayName, Description, null);
