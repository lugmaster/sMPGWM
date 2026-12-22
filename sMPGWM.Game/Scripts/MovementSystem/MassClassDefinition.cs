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
        var minimum = Number(row, "MinMass");
        if (minimum < 0 || minimum > float.MaxValue / 2 || minimum > 0 && (float)minimum == 0)
            throw new ArgumentException("MinMass is outside the movement mass range.");
        return new(Text(row, "Id"), (float)minimum, MovementFactor(row, "RotationFactor"),
            MovementFactor(row, "AccelerationFactor"), MovementFactor(row, "BrakingFactor"));
    }
}
