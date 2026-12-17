using System;

namespace sMPGWM.Scripts.MovementSystem;

public sealed class MassClassDefinitions
{
    private readonly MassClassDefinition[] _classes;

    internal MassClassDefinitions(MassClassDefinition[] classes)
    {
        if (classes.Length == 0 || classes[0].MinMass != 0)
            throw new ArgumentException("The first mass class must have MinMass 0.");
        for (var i = 1; i < classes.Length; i++)
            if (classes[i].MinMass <= classes[i - 1].MinMass)
                throw new ArgumentException($"Mass class '{classes[i].Id}' must have a higher MinMass than '{classes[i - 1].Id}'.");
        _classes = classes;
    }

    public MassClassDefinition Resolve(float mass) => Resolve(mass, out _);

    public MassClassDefinition Resolve(float mass, out MassClassDefinition? next)
    {
        if (!float.IsFinite(mass) || mass < 0) throw new ArgumentOutOfRangeException(nameof(mass));
        var index = 0;
        while (index + 1 < _classes.Length && mass >= _classes[index + 1].MinMass) index++;
        next = index + 1 < _classes.Length ? _classes[index + 1] : null;
        return _classes[index];
    }
}
