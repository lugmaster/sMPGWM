using System;
using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.GameplayDataSystem;
using static sMPGWM.Scripts.GameplayDataSystem.GameplayDefinitionParser;

namespace sMPGWM.Scripts.CombatSystem;

public sealed record DamageSourceDefinition(string Id, string DisplayName, string Description,
    double ShieldDamageMultiplier, double HullDamageMultiplier, double ArmorPenetrationPercent,
    bool AllowArmorPenetrationModifiers)
    : GameplayDefinition(Id, DisplayName, Description, null)
{
    internal DamageRequest CreateRequest(double amount) =>
        new(amount, ShieldDamageMultiplier, HullDamageMultiplier, ArmorPenetrationPercent);

    internal static DamageSourceDefinition Parse(JToken row)
    {
        var shield = Number(row, "ShieldDamageMultiplier");
        var hull = Number(row, "HullDamageMultiplier");
        var penetration = Number(row, "ArmorPenetrationPercent");
        if (shield <= 0) throw new ArgumentException("ShieldDamageMultiplier must be positive.");
        if (hull <= 0) throw new ArgumentException("HullDamageMultiplier must be positive.");
        if (penetration is < 0 or > 100) throw new ArgumentException("ArmorPenetrationPercent must be between 0 and 100.");
        if (row["AllowArmorPenetrationModifiers"] is not { Type: JTokenType.Boolean } allow)
            throw new ArgumentException("AllowArmorPenetrationModifiers must be a boolean.");
        return new(Text(row, "Id"), Text(row, "DisplayName"), Text(row, "Description"), shield, hull, penetration, (bool)allow);
    }
}
