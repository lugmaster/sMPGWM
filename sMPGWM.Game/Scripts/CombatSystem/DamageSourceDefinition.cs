using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;
using static sMPGWM.Scripts.GameplayDataSystem.GameplayDefinitionParser;

namespace sMPGWM.Scripts.CombatSystem;

public sealed record DamageSourceDefinition(string Id, string DisplayName, string Description)
    : GameplayDefinition(Id, DisplayName, Description, null)
{
    private readonly Dictionary<WeaponDeliveryType, (double ShieldDamageMultiplier, double ArmorPenetrationPercent)> _interactions = new();

    public (double ShieldDamageMultiplier, double ArmorPenetrationPercent) Interaction(WeaponDeliveryType delivery) =>
        _interactions.TryGetValue(delivery, out var values) ? values : (1, 0);

    internal static DamageSourceDefinition Parse(JToken row)
    {
        var source = new DamageSourceDefinition(Text(row, "Id"), Text(row, "DisplayName"), Text(row, "Description"));
        if (row["WeaponInteractions"] == null) return source;
        if (row["WeaponInteractions"] is not JArray interactions) throw new ArgumentException("WeaponInteractions: expected an array.");
        foreach (var rule in interactions)
        {
            var delivery = EnumValue<WeaponDeliveryType>(rule, "DeliveryType");
            var shield = Number(rule, "ShieldDamageMultiplier");
            var penetration = Number(rule, "ArmorPenetrationPercent");
            if (shield <= 0) throw new ArgumentException($"{rule.Path}.ShieldDamageMultiplier: expected a positive number.");
            if (!source._interactions.TryAdd(delivery, (shield, penetration)))
                throw new ArgumentException($"{rule.Path}.DeliveryType: duplicate interaction for '{delivery}'.");
        }
        return source;
    }
}
