using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;
using static sMPGWM.Scripts.GameplayDataSystem.GameplayDefinitionParser;
using WeaponInteraction = (double ShieldDamageMultiplier, double HullDamageMultiplier, double ArmorPenetrationPercent);

namespace sMPGWM.Scripts.CombatSystem;

public sealed record DamageSourceDefinition(string Id, string DisplayName, string Description)
    : GameplayDefinition(Id, DisplayName, Description, null)
{
    private readonly Dictionary<WeaponDeliveryType, WeaponInteraction> _interactions = new();

    public WeaponInteraction Interaction(WeaponDeliveryType delivery) =>
        _interactions.TryGetValue(delivery, out var values) ? values : (1, 1, 0);

    internal static DamageSourceDefinition Parse(JToken row)
    {
        var source = new DamageSourceDefinition(Text(row, "Id"), Text(row, "DisplayName"), Text(row, "Description"));
        if (row["WeaponInteractions"] == null) return source;
        if (row["WeaponInteractions"] is not JArray interactions) throw new ArgumentException("WeaponInteractions: expected an array.");
        foreach (var rule in interactions)
        {
            var delivery = EnumValue<WeaponDeliveryType>(rule, "DeliveryType");
            var shield = Number(rule, "ShieldDamageMultiplier");
            var hull = Number(rule, "HullDamageMultiplier");
            var penetration = Number(rule, "ArmorPenetrationPercent");
            if (shield <= 0) throw new ArgumentException($"{rule.Path}.ShieldDamageMultiplier: expected a positive number.");
            if (hull <= 0) throw new ArgumentException($"{rule.Path}.HullDamageMultiplier: expected a positive number.");
            if (!source._interactions.TryAdd(delivery, (shield, hull, penetration)))
                throw new ArgumentException($"{rule.Path}.DeliveryType: duplicate interaction for '{delivery}'.");
        }
        return source;
    }
}
