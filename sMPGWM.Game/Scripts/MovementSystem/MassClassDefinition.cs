using System;
using System.Globalization;
using Newtonsoft.Json.Linq;
using static sMPGWM.Scripts.GameplayDataSystem.GameplayDefinitionParser;

namespace sMPGWM.Scripts.MovementSystem;

public sealed record MassClassDefinition(string Id, float MinMass, float RotationFactor,
    float AccelerationFactor, float BrakingFactor)
{
    public string DisplayName { get; } = CultureInfo.InvariantCulture.TextInfo.ToTitleCase(Id.Replace('_', ' '));

    internal static MassClassDefinition Parse(JToken row)
    {
        float Factor(string field)
        {
            var value = Number(row, field);
            if ((float)value <= 0 || value > 1)
                throw new ArgumentException($"{field} must be greater than zero and at most one.");
            return (float)value;
        }

        var minimum = Number(row, "MinMass");
        if (minimum < 0 || minimum > float.MaxValue / 2 || minimum > 0 && (float)minimum == 0)
            throw new ArgumentException("MinMass is outside the movement mass range.");
        return new(Text(row, "Id"), (float)minimum, Factor("RotationFactor"), Factor("AccelerationFactor"),
            Factor("BrakingFactor"));
    }
}
