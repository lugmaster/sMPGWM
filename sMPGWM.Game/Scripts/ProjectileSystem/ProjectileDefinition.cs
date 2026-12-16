using System;
using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.CombatSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using static sMPGWM.Scripts.GameplayDataSystem.GameplayDefinitionParser;

namespace sMPGWM.Scripts.ProjectileSystem;

public sealed record ProjectileDefinition(string Id, string DisplayName, string Description,
    double Speed, double MaxLifetimeMs, ProjectileCollision Collision, ProjectileExpiration ExpireWithoutImpact)
    : GameplayDefinition(Id, DisplayName, Description, null)
{
    public ProjectileGuidance? Guidance { get; init; }
    public ProjectileAreaDamage? AreaDamage { get; init; }

    internal static ProjectileDefinition Parse(JToken row, DefinitionSet<DamageSourceDefinition> damageSources)
    {
        ProjectileGuidance? guidance = null;
        if (row["Guidance"] is { } tracking)
            guidance = new(PositiveFloat(tracking, "TurnRateDegreesPerSecond"), PositiveFloat(tracking, "BreakAngleDegrees", 180));
        ProjectileAreaDamage? areaDamage = null;
        if (row["AreaDamage"] is { } area)
        {
            var source = Text(area, "DamageSource");
            if (!damageSources.TryGetById(source, out _))
                throw new ArgumentException($"AreaDamage.DamageSource: unknown reference '{source}'.");
            var damage = Number(area, "Damage");
            if (damage <= 0) throw new ArgumentException("AreaDamage.Damage: expected positive damage.");
            areaDamage = new(source, damage, PositiveFloat(area, "Radius", MathF.Sqrt(float.MaxValue)));
        }
        return new(Text(row, "Id"), Text(row, "DisplayName"), Text(row, "Description"),
            Number(row, "Speed"), Number(row, "MaxLifetimeMs"),
            EnumValue<ProjectileCollision>(row, "Collision"), EnumValue<ProjectileExpiration>(row, "ExpireWithoutImpact"))
        {
            Guidance = guidance,
            AreaDamage = areaDamage
        };
    }

    private static float PositiveFloat(JToken row, string field, float maximum = float.MaxValue)
    {
        var value = Number(row, field);
        if ((float)value <= 0 || value > maximum)
            throw new ArgumentException($"{row.Path}.{field}: expected a positive number up to {maximum}.");
        return (float)value;
    }
}
