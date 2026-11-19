using System;

namespace sMPGWM.Scripts.UtilitySystem.UiComponents;

public static class IconReferences
{
    private const string FirstSetPrefix = "IconsOne.";
    private const string SecondSetPrefix = "IconsTwo.";

    public static bool IsDefined(string key)
    {
        if (string.IsNullOrWhiteSpace(key)) return false;
        if (key.StartsWith(FirstSetPrefix, StringComparison.Ordinal))
            return IconsOne.IsDefined(key[FirstSetPrefix.Length..]);
        if (key.StartsWith(SecondSetPrefix, StringComparison.Ordinal))
            return IconsTwo.IsDefined(key[SecondSetPrefix.Length..]);
        return false;
    }

    public static IconDefinition Get(string key)
    {
        if (!IsDefined(key))
            throw new ArgumentException($"Unknown icon key: {key}. Expected IconsOne.Group.Name or IconsTwo.Group.Name.", nameof(key));

        return key.StartsWith(FirstSetPrefix, StringComparison.Ordinal)
            ? IconsOne.Get(key[FirstSetPrefix.Length..])
            : IconsTwo.Get(key[SecondSetPrefix.Length..]);
    }

    public static IconDefinition GetReference(string key)
    {
        if (!IsDefined(key))
            throw new ArgumentException($"Unknown icon key: {key}. Expected IconsOne.Group.Name or IconsTwo.Group.Name.", nameof(key));

        return key.StartsWith(FirstSetPrefix, StringComparison.Ordinal)
            ? IconsOne.GetReference(key[FirstSetPrefix.Length..])
            : IconsTwo.GetReference(key[SecondSetPrefix.Length..]);
    }
}
