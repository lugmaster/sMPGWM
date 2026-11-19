using System;
using System.Reflection;

namespace sMPGWM.Scripts.UtilitySystem.UiComponents;

public static class IconsOne
{
    public static bool IsDefined(string key) => FindProperty(key) != null;

    public static IconDefinition GetReference(string key)
    {
        var property = FindProperty(key)
            ?? throw new ArgumentException($"Unknown icon key: {key}.", nameof(key));
        return new IconDefinition(property.GetMethod!.CreateDelegate<Func<IconDefinition>>());
    }

    public static IconDefinition Get(string key)
    {
        var property = FindProperty(key)
            ?? throw new ArgumentException($"Unknown icon key: {key}.", nameof(key));
        return property.GetMethod!.CreateDelegate<Func<IconDefinition>>()();
    }

    private static PropertyInfo? FindProperty(string key)
    {
        if (string.IsNullOrWhiteSpace(key))
            return null;

        var separator = key.IndexOf('.');
        if (separator <= 0 || separator == key.Length - 1)
            return null;

        var group = typeof(IconsOne).GetNestedType(key[..separator], BindingFlags.Public);
        var property = group?.GetProperty(key[(separator + 1)..], BindingFlags.Public | BindingFlags.Static);
        return property?.PropertyType == typeof(IconDefinition) ? property : null;
    }

    internal static IconDefinition[] LoadDefinitions(out IconAtlasProvider atlasProvider)
    {
        atlasProvider = new IconAtlasProvider(
            "res://assets/ui/icons/atlases/icons_1.png");
        return
        [
            atlasProvider.CreateIcon(0, 1, 1, 16, 16),
            atlasProvider.CreateIcon(0, 21, 1, 16, 16),
            atlasProvider.CreateIcon(0, 41, 1, 16, 16),
            atlasProvider.CreateIcon(0, 61, 1, 16, 16),
            atlasProvider.CreateIcon(0, 81, 1, 16, 16),
            atlasProvider.CreateIcon(0, 101, 1, 16, 16),
            atlasProvider.CreateIcon(0, 121, 1, 16, 16),
            atlasProvider.CreateIcon(0, 141, 1, 16, 16),
            atlasProvider.CreateIcon(0, 161, 1, 16, 16),
            atlasProvider.CreateIcon(0, 181, 1, 16, 16),
            atlasProvider.CreateIcon(0, 201, 1, 16, 16),
            atlasProvider.CreateIcon(0, 221, 1, 16, 16),
            atlasProvider.CreateIcon(0, 241, 1, 16, 16),
            atlasProvider.CreateIcon(0, 261, 1, 16, 16),
            atlasProvider.CreateIcon(0, 281, 1, 16, 16),
            atlasProvider.CreateIcon(0, 301, 1, 16, 16),
            atlasProvider.CreateIcon(0, 321, 1, 16, 16),
            atlasProvider.CreateIcon(0, 341, 1, 16, 16),
            atlasProvider.CreateIcon(0, 361, 1, 16, 16),
            atlasProvider.CreateIcon(0, 381, 1, 16, 16),
            atlasProvider.CreateIcon(0, 401, 1, 16, 16),
            atlasProvider.CreateIcon(0, 421, 1, 16, 16),
            atlasProvider.CreateIcon(0, 441, 1, 16, 16),
            atlasProvider.CreateIcon(0, 461, 1, 16, 16),
            atlasProvider.CreateIcon(0, 481, 1, 16, 16),
            atlasProvider.CreateIcon(0, 501, 1, 16, 16),
            atlasProvider.CreateIcon(0, 521, 1, 16, 16),
            atlasProvider.CreateIcon(0, 541, 1, 16, 16),
            atlasProvider.CreateIcon(0, 561, 1, 16, 16),
            atlasProvider.CreateIcon(0, 581, 1, 16, 16),
            atlasProvider.CreateIcon(0, 601, 1, 16, 16),
            atlasProvider.CreateIcon(0, 621, 1, 16, 16),
            atlasProvider.CreateIcon(0, 641, 1, 16, 16),
            atlasProvider.CreateIcon(0, 661, 1, 16, 16),
            atlasProvider.CreateIcon(0, 681, 1, 16, 16),
            atlasProvider.CreateIcon(0, 701, 1, 16, 16),
            atlasProvider.CreateIcon(0, 721, 1, 16, 16),
            atlasProvider.CreateIcon(0, 741, 1, 16, 16),
            atlasProvider.CreateIcon(0, 761, 1, 16, 16),
            atlasProvider.CreateIcon(0, 781, 1, 16, 16),
            atlasProvider.CreateIcon(0, 801, 1, 16, 16),
            atlasProvider.CreateIcon(0, 821, 1, 16, 16),
            atlasProvider.CreateIcon(0, 841, 1, 16, 16),
            atlasProvider.CreateIcon(0, 861, 1, 16, 16),
            atlasProvider.CreateIcon(0, 881, 1, 16, 16),
            atlasProvider.CreateIcon(0, 901, 1, 16, 16),
            atlasProvider.CreateIcon(0, 921, 1, 16, 16),
            atlasProvider.CreateIcon(0, 941, 1, 16, 16),
            atlasProvider.CreateIcon(0, 961, 1, 16, 16),
            atlasProvider.CreateIcon(0, 981, 1, 16, 16),
            atlasProvider.CreateIcon(0, 1001, 1, 16, 16),
            atlasProvider.CreateIcon(0, 1, 21, 16, 16),
            atlasProvider.CreateIcon(0, 21, 21, 16, 16),
            atlasProvider.CreateIcon(0, 41, 21, 16, 16),
            atlasProvider.CreateIcon(0, 61, 21, 16, 16),
            atlasProvider.CreateIcon(0, 81, 21, 16, 16),
            atlasProvider.CreateIcon(0, 101, 21, 16, 16),
            atlasProvider.CreateIcon(0, 121, 21, 16, 16),
            atlasProvider.CreateIcon(0, 141, 21, 16, 16),
            atlasProvider.CreateIcon(0, 161, 21, 16, 16),
            atlasProvider.CreateIcon(0, 181, 21, 16, 16),
            atlasProvider.CreateIcon(0, 201, 21, 16, 16),
            atlasProvider.CreateIcon(0, 221, 21, 16, 16),
            atlasProvider.CreateIcon(0, 241, 21, 16, 16),
            atlasProvider.CreateIcon(0, 261, 21, 16, 16),
            atlasProvider.CreateIcon(0, 281, 21, 16, 16),
            atlasProvider.CreateIcon(0, 301, 21, 16, 16),
            atlasProvider.CreateIcon(0, 321, 21, 16, 16),
            atlasProvider.CreateIcon(0, 341, 21, 16, 16),
            atlasProvider.CreateIcon(0, 361, 21, 16, 16),
            atlasProvider.CreateIcon(0, 381, 21, 16, 16),
            atlasProvider.CreateIcon(0, 401, 21, 16, 16),
            atlasProvider.CreateIcon(0, 421, 21, 16, 16),
            atlasProvider.CreateIcon(0, 441, 21, 16, 16),
            atlasProvider.CreateIcon(0, 461, 21, 16, 16),
            atlasProvider.CreateIcon(0, 481, 21, 16, 16),
            atlasProvider.CreateIcon(0, 501, 21, 16, 16),
            atlasProvider.CreateIcon(0, 521, 21, 16, 16),
            atlasProvider.CreateIcon(0, 541, 21, 16, 16),
            atlasProvider.CreateIcon(0, 561, 21, 16, 16),
            atlasProvider.CreateIcon(0, 581, 21, 16, 16),
            atlasProvider.CreateIcon(0, 601, 21, 16, 16),
            atlasProvider.CreateIcon(0, 621, 21, 16, 16),
            atlasProvider.CreateIcon(0, 641, 21, 16, 16),
            atlasProvider.CreateIcon(0, 661, 21, 16, 16),
            atlasProvider.CreateIcon(0, 681, 21, 16, 16),
            atlasProvider.CreateIcon(0, 701, 21, 16, 16),
            atlasProvider.CreateIcon(0, 721, 21, 16, 16),
            atlasProvider.CreateIcon(0, 741, 21, 16, 16),
            atlasProvider.CreateIcon(0, 761, 21, 16, 16),
            atlasProvider.CreateIcon(0, 781, 21, 16, 16),
            atlasProvider.CreateIcon(0, 801, 21, 16, 16),
            atlasProvider.CreateIcon(0, 821, 21, 16, 16),
            atlasProvider.CreateIcon(0, 841, 21, 16, 16),
            atlasProvider.CreateIcon(0, 861, 21, 16, 16),
            atlasProvider.CreateIcon(0, 881, 21, 16, 16),
            atlasProvider.CreateIcon(0, 901, 21, 16, 16),
            atlasProvider.CreateIcon(0, 921, 21, 16, 16),
            atlasProvider.CreateIcon(0, 941, 21, 16, 16),
            atlasProvider.CreateIcon(0, 961, 21, 16, 16),
            atlasProvider.CreateIcon(0, 981, 21, 16, 16),
            atlasProvider.CreateIcon(0, 1001, 21, 16, 16),
            atlasProvider.CreateIcon(0, 1, 41, 16, 16),
            atlasProvider.CreateIcon(0, 21, 41, 16, 16),
            atlasProvider.CreateIcon(0, 41, 41, 16, 16),
            atlasProvider.CreateIcon(0, 61, 41, 16, 16),
            atlasProvider.CreateIcon(0, 81, 41, 16, 16),
            atlasProvider.CreateIcon(0, 101, 41, 16, 16),
            atlasProvider.CreateIcon(0, 121, 41, 16, 16),
            atlasProvider.CreateIcon(0, 141, 41, 16, 16),
            atlasProvider.CreateIcon(0, 161, 41, 16, 16),
            atlasProvider.CreateIcon(0, 181, 41, 16, 16),
            atlasProvider.CreateIcon(0, 201, 41, 16, 16),
            atlasProvider.CreateIcon(0, 221, 41, 16, 16),
            atlasProvider.CreateIcon(0, 241, 41, 16, 16),
            atlasProvider.CreateIcon(0, 261, 41, 16, 16),
            atlasProvider.CreateIcon(0, 281, 41, 16, 16),
            atlasProvider.CreateIcon(0, 301, 41, 16, 16),
            atlasProvider.CreateIcon(0, 321, 41, 16, 16),
            atlasProvider.CreateIcon(0, 341, 41, 16, 16),
            atlasProvider.CreateIcon(0, 361, 41, 16, 16),
            atlasProvider.CreateIcon(0, 381, 41, 16, 16),
            atlasProvider.CreateIcon(0, 401, 41, 16, 16),
            atlasProvider.CreateIcon(0, 421, 41, 16, 16),
            atlasProvider.CreateIcon(0, 441, 41, 16, 16),
            atlasProvider.CreateIcon(0, 461, 41, 16, 16),
            atlasProvider.CreateIcon(0, 481, 41, 16, 16),
            atlasProvider.CreateIcon(0, 501, 41, 16, 16),
            atlasProvider.CreateIcon(0, 521, 41, 16, 16),
            atlasProvider.CreateIcon(0, 541, 41, 16, 16),
            atlasProvider.CreateIcon(0, 561, 41, 16, 16),
            atlasProvider.CreateIcon(0, 581, 41, 16, 16),
            atlasProvider.CreateIcon(0, 601, 41, 16, 16),
            atlasProvider.CreateIcon(0, 621, 41, 16, 16),
            atlasProvider.CreateIcon(0, 641, 41, 16, 16),
            atlasProvider.CreateIcon(0, 661, 41, 16, 16),
            atlasProvider.CreateIcon(0, 681, 41, 16, 16),
            atlasProvider.CreateIcon(0, 701, 41, 16, 16),
            atlasProvider.CreateIcon(0, 721, 41, 16, 16),
            atlasProvider.CreateIcon(0, 741, 41, 16, 16),
            atlasProvider.CreateIcon(0, 761, 41, 16, 16),
            atlasProvider.CreateIcon(0, 781, 41, 16, 16),
            atlasProvider.CreateIcon(0, 801, 41, 16, 16),
            atlasProvider.CreateIcon(0, 821, 41, 16, 16),
            atlasProvider.CreateIcon(0, 841, 41, 16, 16),
            atlasProvider.CreateIcon(0, 861, 41, 16, 16),
            atlasProvider.CreateIcon(0, 881, 41, 16, 16),
            atlasProvider.CreateIcon(0, 901, 41, 16, 16),
            atlasProvider.CreateIcon(0, 921, 41, 16, 16),
            atlasProvider.CreateIcon(0, 941, 41, 16, 16),
            atlasProvider.CreateIcon(0, 961, 41, 16, 16),
            atlasProvider.CreateIcon(0, 981, 41, 16, 16),
            atlasProvider.CreateIcon(0, 1001, 41, 16, 16),
            atlasProvider.CreateIcon(0, 1, 61, 16, 16),
            atlasProvider.CreateIcon(0, 21, 61, 16, 16),
            atlasProvider.CreateIcon(0, 41, 61, 16, 16),
            atlasProvider.CreateIcon(0, 61, 61, 16, 16),
            atlasProvider.CreateIcon(0, 81, 61, 16, 16),
            atlasProvider.CreateIcon(0, 101, 61, 16, 16),
            atlasProvider.CreateIcon(0, 121, 61, 16, 16),
            atlasProvider.CreateIcon(0, 141, 61, 16, 16),
            atlasProvider.CreateIcon(0, 161, 61, 16, 16),
            atlasProvider.CreateIcon(0, 181, 61, 16, 16),
            atlasProvider.CreateIcon(0, 201, 61, 16, 16),
            atlasProvider.CreateIcon(0, 221, 61, 16, 16),
            atlasProvider.CreateIcon(0, 241, 61, 16, 16),
            atlasProvider.CreateIcon(0, 261, 61, 16, 16),
            atlasProvider.CreateIcon(0, 281, 61, 16, 16),
            atlasProvider.CreateIcon(0, 301, 61, 16, 16),
            atlasProvider.CreateIcon(0, 321, 61, 16, 16),
            atlasProvider.CreateIcon(0, 341, 61, 16, 16),
            atlasProvider.CreateIcon(0, 361, 61, 16, 16),
            atlasProvider.CreateIcon(0, 381, 61, 16, 16),
            atlasProvider.CreateIcon(0, 401, 61, 16, 16),
            atlasProvider.CreateIcon(0, 421, 61, 16, 16),
            atlasProvider.CreateIcon(0, 441, 61, 16, 16),
            atlasProvider.CreateIcon(0, 461, 61, 16, 16),
            atlasProvider.CreateIcon(0, 481, 61, 16, 16),
            atlasProvider.CreateIcon(0, 501, 61, 16, 16),
            atlasProvider.CreateIcon(0, 521, 61, 16, 16),
            atlasProvider.CreateIcon(0, 541, 61, 16, 16),
            atlasProvider.CreateIcon(0, 561, 61, 16, 16),
            atlasProvider.CreateIcon(0, 581, 61, 16, 16),
            atlasProvider.CreateIcon(0, 601, 61, 16, 16),
            atlasProvider.CreateIcon(0, 621, 61, 16, 16),
            atlasProvider.CreateIcon(0, 641, 61, 16, 16),
            atlasProvider.CreateIcon(0, 661, 61, 16, 16),
            atlasProvider.CreateIcon(0, 681, 61, 16, 16),
            atlasProvider.CreateIcon(0, 701, 61, 16, 16),
            atlasProvider.CreateIcon(0, 721, 61, 17, 16),
            atlasProvider.CreateIcon(0, 741, 61, 16, 17),
            atlasProvider.CreateIcon(0, 761, 61, 16, 16),
            atlasProvider.CreateIcon(0, 781, 61, 16, 16),
            atlasProvider.CreateIcon(0, 801, 61, 16, 16),
            atlasProvider.CreateIcon(0, 821, 61, 16, 16),
            atlasProvider.CreateIcon(0, 841, 61, 16, 16),
            atlasProvider.CreateIcon(0, 861, 61, 16, 16),
            atlasProvider.CreateIcon(0, 881, 61, 16, 16),
            atlasProvider.CreateIcon(0, 901, 61, 16, 16),
            atlasProvider.CreateIcon(0, 921, 61, 16, 16),
            atlasProvider.CreateIcon(0, 941, 61, 16, 16),
            atlasProvider.CreateIcon(0, 961, 61, 16, 16),
            atlasProvider.CreateIcon(0, 981, 61, 16, 16),
            atlasProvider.CreateIcon(0, 1001, 61, 16, 16),
            atlasProvider.CreateIcon(0, 1, 81, 16, 16),
            atlasProvider.CreateIcon(0, 21, 81, 16, 16),
            atlasProvider.CreateIcon(0, 41, 81, 16, 16),
            atlasProvider.CreateIcon(0, 61, 81, 16, 16),
            atlasProvider.CreateIcon(0, 81, 81, 16, 16),
            atlasProvider.CreateIcon(0, 101, 81, 16, 16),
            atlasProvider.CreateIcon(0, 121, 81, 16, 16),
            atlasProvider.CreateIcon(0, 141, 81, 16, 16),
            atlasProvider.CreateIcon(0, 161, 81, 16, 16),
            atlasProvider.CreateIcon(0, 181, 81, 16, 16),
            atlasProvider.CreateIcon(0, 201, 81, 16, 16),
            atlasProvider.CreateIcon(0, 221, 81, 16, 16),
            atlasProvider.CreateIcon(0, 241, 81, 16, 16),
            atlasProvider.CreateIcon(0, 261, 81, 16, 16),
            atlasProvider.CreateIcon(0, 281, 81, 16, 16),
            atlasProvider.CreateIcon(0, 301, 81, 16, 16),
            atlasProvider.CreateIcon(0, 321, 81, 16, 16),
            atlasProvider.CreateIcon(0, 341, 81, 16, 16),
            atlasProvider.CreateIcon(0, 361, 81, 16, 16),
            atlasProvider.CreateIcon(0, 381, 81, 16, 16),
            atlasProvider.CreateIcon(0, 401, 81, 16, 16),
            atlasProvider.CreateIcon(0, 421, 81, 16, 16),
            atlasProvider.CreateIcon(0, 441, 81, 16, 16),
            atlasProvider.CreateIcon(0, 461, 81, 16, 16),
            atlasProvider.CreateIcon(0, 481, 81, 16, 16),
            atlasProvider.CreateIcon(0, 501, 81, 16, 16),
            atlasProvider.CreateIcon(0, 521, 81, 16, 16),
            atlasProvider.CreateIcon(0, 541, 81, 16, 16),
            atlasProvider.CreateIcon(0, 561, 81, 16, 16),
            atlasProvider.CreateIcon(0, 581, 81, 16, 16),
            atlasProvider.CreateIcon(0, 601, 81, 16, 16),
            atlasProvider.CreateIcon(0, 621, 81, 16, 16),
            atlasProvider.CreateIcon(0, 641, 81, 16, 16),
            atlasProvider.CreateIcon(0, 661, 81, 16, 16),
            atlasProvider.CreateIcon(0, 681, 81, 16, 16),
            atlasProvider.CreateIcon(0, 701, 81, 16, 16),
            atlasProvider.CreateIcon(0, 721, 81, 16, 16),
            atlasProvider.CreateIcon(0, 741, 81, 16, 16),
            atlasProvider.CreateIcon(0, 761, 81, 16, 16),
            atlasProvider.CreateIcon(0, 781, 81, 16, 16),
            atlasProvider.CreateIcon(0, 801, 81, 16, 16),
            atlasProvider.CreateIcon(0, 821, 81, 16, 16),
            atlasProvider.CreateIcon(0, 841, 81, 16, 16),
            atlasProvider.CreateIcon(0, 861, 81, 16, 16),
            atlasProvider.CreateIcon(0, 881, 81, 16, 16),
            atlasProvider.CreateIcon(0, 901, 81, 16, 16),
            atlasProvider.CreateIcon(0, 921, 81, 16, 16),
            atlasProvider.CreateIcon(0, 941, 81, 16, 16),
            atlasProvider.CreateIcon(0, 961, 81, 16, 16),
            atlasProvider.CreateIcon(0, 981, 81, 16, 16),
            atlasProvider.CreateIcon(0, 1001, 81, 16, 16),
            atlasProvider.CreateIcon(0, 1, 101, 16, 16),
            atlasProvider.CreateIcon(0, 21, 101, 16, 16),
            atlasProvider.CreateIcon(0, 41, 101, 16, 16),
            atlasProvider.CreateIcon(0, 61, 101, 16, 16),
            atlasProvider.CreateIcon(0, 81, 101, 16, 16),
            atlasProvider.CreateIcon(0, 101, 101, 16, 16),
            atlasProvider.CreateIcon(0, 121, 101, 16, 16),
            atlasProvider.CreateIcon(0, 141, 101, 16, 16),
            atlasProvider.CreateIcon(0, 161, 101, 16, 16),
            atlasProvider.CreateIcon(0, 181, 101, 16, 16),
            atlasProvider.CreateIcon(0, 201, 101, 16, 16),
            atlasProvider.CreateIcon(0, 221, 101, 16, 16),
            atlasProvider.CreateIcon(0, 241, 101, 16, 16),
            atlasProvider.CreateIcon(0, 261, 101, 16, 16),
            atlasProvider.CreateIcon(0, 281, 101, 16, 16),
            atlasProvider.CreateIcon(0, 301, 101, 16, 16),
            atlasProvider.CreateIcon(0, 321, 101, 16, 16),
            atlasProvider.CreateIcon(0, 341, 101, 16, 16),
            atlasProvider.CreateIcon(0, 361, 101, 16, 16),
            atlasProvider.CreateIcon(0, 381, 101, 16, 16),
            atlasProvider.CreateIcon(0, 401, 101, 16, 16),
            atlasProvider.CreateIcon(0, 421, 101, 16, 16),
            atlasProvider.CreateIcon(0, 441, 101, 16, 16),
            atlasProvider.CreateIcon(0, 461, 101, 16, 16),
            atlasProvider.CreateIcon(0, 481, 101, 16, 16),
            atlasProvider.CreateIcon(0, 501, 101, 16, 16),
            atlasProvider.CreateIcon(0, 521, 101, 16, 16),
            atlasProvider.CreateIcon(0, 541, 101, 16, 16),
            atlasProvider.CreateIcon(0, 561, 101, 16, 16),
            atlasProvider.CreateIcon(0, 581, 101, 16, 16),
            atlasProvider.CreateIcon(0, 601, 101, 16, 16),
            atlasProvider.CreateIcon(0, 621, 101, 16, 16),
            atlasProvider.CreateIcon(0, 641, 101, 16, 16),
            atlasProvider.CreateIcon(0, 661, 101, 16, 16),
            atlasProvider.CreateIcon(0, 681, 101, 16, 16),
            atlasProvider.CreateIcon(0, 701, 101, 16, 16),
            atlasProvider.CreateIcon(0, 721, 101, 16, 16),
            atlasProvider.CreateIcon(0, 741, 101, 16, 16),
            atlasProvider.CreateIcon(0, 761, 101, 16, 16),
            atlasProvider.CreateIcon(0, 781, 101, 16, 16),
            atlasProvider.CreateIcon(0, 801, 101, 16, 16),
            atlasProvider.CreateIcon(0, 821, 101, 16, 16),
            atlasProvider.CreateIcon(0, 841, 101, 16, 16),
            atlasProvider.CreateIcon(0, 861, 101, 16, 16),
            atlasProvider.CreateIcon(0, 881, 101, 16, 16),
            atlasProvider.CreateIcon(0, 901, 101, 16, 16),
            atlasProvider.CreateIcon(0, 921, 101, 16, 16),
            atlasProvider.CreateIcon(0, 941, 101, 16, 16),
            atlasProvider.CreateIcon(0, 961, 101, 16, 16),
            atlasProvider.CreateIcon(0, 981, 101, 16, 16),
            atlasProvider.CreateIcon(0, 1001, 101, 16, 16),
            atlasProvider.CreateIcon(0, 1, 121, 16, 16),
            atlasProvider.CreateIcon(0, 21, 121, 16, 16),
            atlasProvider.CreateIcon(0, 41, 121, 16, 16),
            atlasProvider.CreateIcon(0, 61, 121, 16, 16),
            atlasProvider.CreateIcon(0, 81, 121, 16, 16),
            atlasProvider.CreateIcon(0, 101, 121, 16, 16),
            atlasProvider.CreateIcon(0, 121, 121, 16, 16),
            atlasProvider.CreateIcon(0, 141, 121, 16, 16),
            atlasProvider.CreateIcon(0, 161, 121, 16, 16),
            atlasProvider.CreateIcon(0, 181, 121, 16, 16),
            atlasProvider.CreateIcon(0, 201, 121, 16, 16),
            atlasProvider.CreateIcon(0, 221, 121, 16, 16),
            atlasProvider.CreateIcon(0, 241, 121, 16, 16),
            atlasProvider.CreateIcon(0, 261, 121, 16, 16),
            atlasProvider.CreateIcon(0, 281, 121, 16, 16),
            atlasProvider.CreateIcon(0, 301, 121, 16, 16),
            atlasProvider.CreateIcon(0, 321, 121, 16, 16),
            atlasProvider.CreateIcon(0, 341, 121, 16, 16),
            atlasProvider.CreateIcon(0, 361, 121, 16, 16),
            atlasProvider.CreateIcon(0, 381, 121, 16, 16),
            atlasProvider.CreateIcon(0, 401, 121, 16, 16),
            atlasProvider.CreateIcon(0, 421, 121, 16, 16),
            atlasProvider.CreateIcon(0, 441, 121, 16, 16),
            atlasProvider.CreateIcon(0, 461, 121, 16, 16),
            atlasProvider.CreateIcon(0, 481, 121, 16, 16),
            atlasProvider.CreateIcon(0, 501, 121, 16, 16),
            atlasProvider.CreateIcon(0, 521, 121, 16, 16),
            atlasProvider.CreateIcon(0, 541, 121, 16, 16),
            atlasProvider.CreateIcon(0, 561, 121, 16, 16),
            atlasProvider.CreateIcon(0, 581, 121, 16, 16),
            atlasProvider.CreateIcon(0, 601, 121, 16, 16),
            atlasProvider.CreateIcon(0, 621, 121, 16, 16),
            atlasProvider.CreateIcon(0, 641, 121, 16, 16),
            atlasProvider.CreateIcon(0, 661, 121, 16, 16),
            atlasProvider.CreateIcon(0, 681, 121, 16, 16),
            atlasProvider.CreateIcon(0, 701, 121, 16, 16),
            atlasProvider.CreateIcon(0, 721, 121, 16, 16),
            atlasProvider.CreateIcon(0, 741, 121, 16, 16),
            atlasProvider.CreateIcon(0, 761, 121, 16, 16),
            atlasProvider.CreateIcon(0, 781, 121, 16, 16),
            atlasProvider.CreateIcon(0, 801, 121, 16, 16),
            atlasProvider.CreateIcon(0, 821, 121, 16, 16),
            atlasProvider.CreateIcon(0, 841, 121, 16, 16),
            atlasProvider.CreateIcon(0, 861, 121, 16, 16),
            atlasProvider.CreateIcon(0, 881, 121, 16, 16),
            atlasProvider.CreateIcon(0, 901, 121, 16, 16),
            atlasProvider.CreateIcon(0, 921, 121, 16, 16),
            atlasProvider.CreateIcon(0, 941, 121, 16, 16),
            atlasProvider.CreateIcon(0, 961, 121, 16, 16),
            atlasProvider.CreateIcon(0, 981, 121, 16, 16),
            atlasProvider.CreateIcon(0, 1001, 121, 16, 16),
            atlasProvider.CreateIcon(0, 1, 141, 16, 16),
            atlasProvider.CreateIcon(0, 21, 141, 16, 16),
            atlasProvider.CreateIcon(0, 41, 141, 16, 16),
            atlasProvider.CreateIcon(0, 61, 141, 16, 16),
            atlasProvider.CreateIcon(0, 81, 141, 16, 16),
            atlasProvider.CreateIcon(0, 101, 141, 16, 16),
            atlasProvider.CreateIcon(0, 121, 141, 16, 16),
            atlasProvider.CreateIcon(0, 141, 141, 16, 16),
            atlasProvider.CreateIcon(0, 161, 141, 16, 16),
            atlasProvider.CreateIcon(0, 181, 141, 16, 16),
            atlasProvider.CreateIcon(0, 201, 141, 16, 16),
            atlasProvider.CreateIcon(0, 221, 141, 16, 16),
            atlasProvider.CreateIcon(0, 241, 141, 16, 16),
            atlasProvider.CreateIcon(0, 261, 141, 16, 16),
            atlasProvider.CreateIcon(0, 281, 141, 16, 16),
            atlasProvider.CreateIcon(0, 301, 141, 16, 16),
            atlasProvider.CreateIcon(0, 321, 141, 16, 16),
            atlasProvider.CreateIcon(0, 341, 141, 16, 16),
            atlasProvider.CreateIcon(0, 361, 141, 16, 16),
            atlasProvider.CreateIcon(0, 381, 141, 16, 16),
            atlasProvider.CreateIcon(0, 401, 141, 16, 16),
            atlasProvider.CreateIcon(0, 421, 141, 16, 16),
            atlasProvider.CreateIcon(0, 441, 141, 16, 16),
            atlasProvider.CreateIcon(0, 461, 141, 16, 16),
            atlasProvider.CreateIcon(0, 481, 141, 16, 16),
            atlasProvider.CreateIcon(0, 501, 141, 16, 16),
            atlasProvider.CreateIcon(0, 521, 141, 16, 16),
            atlasProvider.CreateIcon(0, 541, 141, 16, 16),
            atlasProvider.CreateIcon(0, 561, 141, 16, 16),
            atlasProvider.CreateIcon(0, 581, 141, 16, 16),
            atlasProvider.CreateIcon(0, 601, 141, 16, 16),
            atlasProvider.CreateIcon(0, 621, 141, 16, 16),
            atlasProvider.CreateIcon(0, 641, 141, 16, 16),
            atlasProvider.CreateIcon(0, 661, 141, 16, 16),
            atlasProvider.CreateIcon(0, 681, 141, 16, 16),
            atlasProvider.CreateIcon(0, 701, 141, 16, 16),
            atlasProvider.CreateIcon(0, 721, 141, 16, 16),
            atlasProvider.CreateIcon(0, 741, 141, 16, 16),
            atlasProvider.CreateIcon(0, 761, 141, 16, 16),
            atlasProvider.CreateIcon(0, 781, 141, 16, 16),
            atlasProvider.CreateIcon(0, 801, 141, 16, 16),
            atlasProvider.CreateIcon(0, 821, 141, 16, 16),
            atlasProvider.CreateIcon(0, 841, 141, 16, 16),
            atlasProvider.CreateIcon(0, 861, 141, 16, 16),
            atlasProvider.CreateIcon(0, 881, 141, 16, 16),
            atlasProvider.CreateIcon(0, 901, 141, 16, 16),
            atlasProvider.CreateIcon(0, 921, 141, 16, 16),
            atlasProvider.CreateIcon(0, 941, 141, 16, 16),
            atlasProvider.CreateIcon(0, 961, 141, 16, 16),
            atlasProvider.CreateIcon(0, 981, 141, 16, 16),
            atlasProvider.CreateIcon(0, 1001, 141, 16, 16),
            atlasProvider.CreateIcon(0, 1, 161, 16, 16),
            atlasProvider.CreateIcon(0, 21, 161, 16, 16),
            atlasProvider.CreateIcon(0, 41, 161, 16, 16),
            atlasProvider.CreateIcon(0, 61, 161, 16, 16),
            atlasProvider.CreateIcon(0, 81, 161, 16, 16),
            atlasProvider.CreateIcon(0, 101, 161, 16, 16),
            atlasProvider.CreateIcon(0, 121, 161, 16, 16),
            atlasProvider.CreateIcon(0, 141, 161, 16, 16),
            atlasProvider.CreateIcon(0, 161, 161, 16, 16),
            atlasProvider.CreateIcon(0, 181, 161, 16, 16),
            atlasProvider.CreateIcon(0, 201, 161, 16, 16),
            atlasProvider.CreateIcon(0, 221, 161, 16, 16),
            atlasProvider.CreateIcon(0, 241, 161, 16, 16),
            atlasProvider.CreateIcon(0, 261, 161, 16, 16),
            atlasProvider.CreateIcon(0, 281, 161, 16, 16),
            atlasProvider.CreateIcon(0, 301, 161, 16, 16),
            atlasProvider.CreateIcon(0, 321, 161, 16, 16),
            atlasProvider.CreateIcon(0, 341, 161, 16, 16),
            atlasProvider.CreateIcon(0, 361, 161, 16, 16),
            atlasProvider.CreateIcon(0, 381, 161, 16, 16),
            atlasProvider.CreateIcon(0, 401, 161, 16, 16),
            atlasProvider.CreateIcon(0, 421, 161, 16, 16),
            atlasProvider.CreateIcon(0, 441, 161, 16, 16),
            atlasProvider.CreateIcon(0, 461, 161, 16, 16),
            atlasProvider.CreateIcon(0, 481, 161, 16, 16),
            atlasProvider.CreateIcon(0, 501, 161, 16, 16),
            atlasProvider.CreateIcon(0, 521, 161, 16, 16),
            atlasProvider.CreateIcon(0, 541, 161, 16, 16),
            atlasProvider.CreateIcon(0, 561, 161, 16, 16),
            atlasProvider.CreateIcon(0, 581, 161, 16, 16),
            atlasProvider.CreateIcon(0, 601, 161, 16, 16),
            atlasProvider.CreateIcon(0, 621, 161, 16, 16),
            atlasProvider.CreateIcon(0, 641, 161, 16, 16),
            atlasProvider.CreateIcon(0, 661, 161, 16, 16),
            atlasProvider.CreateIcon(0, 681, 161, 16, 16),
            atlasProvider.CreateIcon(0, 701, 161, 16, 16),
            atlasProvider.CreateIcon(0, 721, 161, 16, 16),
            atlasProvider.CreateIcon(0, 741, 161, 16, 16),
            atlasProvider.CreateIcon(0, 761, 161, 16, 16),
            atlasProvider.CreateIcon(0, 781, 161, 16, 16),
            atlasProvider.CreateIcon(0, 801, 161, 16, 16),
            atlasProvider.CreateIcon(0, 821, 161, 16, 16),
            atlasProvider.CreateIcon(0, 841, 161, 16, 16),
            atlasProvider.CreateIcon(0, 861, 161, 16, 16),
            atlasProvider.CreateIcon(0, 881, 161, 16, 16),
            atlasProvider.CreateIcon(0, 901, 161, 16, 16),
            atlasProvider.CreateIcon(0, 921, 161, 16, 16),
            atlasProvider.CreateIcon(0, 941, 161, 16, 16),
            atlasProvider.CreateIcon(0, 961, 161, 16, 16),
            atlasProvider.CreateIcon(0, 981, 161, 16, 16),
            atlasProvider.CreateIcon(0, 1001, 161, 16, 16),
            atlasProvider.CreateIcon(0, 1, 181, 16, 16),
            atlasProvider.CreateIcon(0, 21, 181, 16, 16),
            atlasProvider.CreateIcon(0, 41, 181, 16, 16),
            atlasProvider.CreateIcon(0, 61, 181, 16, 16),
            atlasProvider.CreateIcon(0, 81, 181, 16, 16),
            atlasProvider.CreateIcon(0, 101, 181, 16, 16),
            atlasProvider.CreateIcon(0, 121, 181, 16, 16),
            atlasProvider.CreateIcon(0, 141, 181, 16, 16),
            atlasProvider.CreateIcon(0, 161, 181, 16, 16),
            atlasProvider.CreateIcon(0, 181, 181, 16, 16),
            atlasProvider.CreateIcon(0, 201, 181, 16, 16),
            atlasProvider.CreateIcon(0, 221, 181, 16, 16),
            atlasProvider.CreateIcon(0, 241, 181, 16, 16),
            atlasProvider.CreateIcon(0, 261, 181, 16, 16),
            atlasProvider.CreateIcon(0, 281, 181, 16, 16),
            atlasProvider.CreateIcon(0, 301, 181, 16, 16),
            atlasProvider.CreateIcon(0, 321, 181, 16, 16),
            atlasProvider.CreateIcon(0, 341, 181, 16, 16),
            atlasProvider.CreateIcon(0, 361, 181, 16, 16),
            atlasProvider.CreateIcon(0, 381, 181, 16, 16),
            atlasProvider.CreateIcon(0, 401, 181, 16, 16),
            atlasProvider.CreateIcon(0, 421, 181, 16, 16),
            atlasProvider.CreateIcon(0, 441, 181, 16, 16),
            atlasProvider.CreateIcon(0, 461, 181, 16, 16),
            atlasProvider.CreateIcon(0, 481, 181, 16, 16),
            atlasProvider.CreateIcon(0, 501, 181, 16, 16),
            atlasProvider.CreateIcon(0, 521, 181, 16, 16),
            atlasProvider.CreateIcon(0, 541, 181, 16, 16),
            atlasProvider.CreateIcon(0, 561, 181, 16, 16),
            atlasProvider.CreateIcon(0, 581, 181, 16, 16),
            atlasProvider.CreateIcon(0, 601, 181, 16, 16),
            atlasProvider.CreateIcon(0, 621, 181, 16, 16),
            atlasProvider.CreateIcon(0, 641, 181, 16, 16),
            atlasProvider.CreateIcon(0, 661, 181, 16, 16),
            atlasProvider.CreateIcon(0, 681, 181, 16, 16),
            atlasProvider.CreateIcon(0, 701, 181, 16, 16),
            atlasProvider.CreateIcon(0, 721, 181, 16, 16),
            atlasProvider.CreateIcon(0, 741, 181, 16, 16),
            atlasProvider.CreateIcon(0, 761, 181, 16, 16),
            atlasProvider.CreateIcon(0, 781, 181, 16, 16),
            atlasProvider.CreateIcon(0, 801, 181, 16, 16),
            atlasProvider.CreateIcon(0, 821, 181, 16, 16),
            atlasProvider.CreateIcon(0, 841, 181, 16, 16),
            atlasProvider.CreateIcon(0, 861, 181, 16, 16),
            atlasProvider.CreateIcon(0, 881, 181, 16, 16),
            atlasProvider.CreateIcon(0, 901, 181, 16, 16),
            atlasProvider.CreateIcon(0, 921, 181, 16, 16),
            atlasProvider.CreateIcon(0, 941, 181, 16, 16),
            atlasProvider.CreateIcon(0, 961, 181, 16, 16),
            atlasProvider.CreateIcon(0, 981, 181, 16, 16),
            atlasProvider.CreateIcon(0, 1001, 181, 16, 16),
            atlasProvider.CreateIcon(0, 1, 201, 16, 16),
            atlasProvider.CreateIcon(0, 21, 201, 16, 16),
            atlasProvider.CreateIcon(0, 41, 201, 16, 16),
            atlasProvider.CreateIcon(0, 61, 201, 16, 16),
            atlasProvider.CreateIcon(0, 81, 201, 16, 16),
            atlasProvider.CreateIcon(0, 101, 201, 16, 16),
            atlasProvider.CreateIcon(0, 121, 201, 16, 16),
            atlasProvider.CreateIcon(0, 141, 201, 16, 16),
            atlasProvider.CreateIcon(0, 161, 201, 16, 16),
            atlasProvider.CreateIcon(0, 181, 201, 16, 16),
            atlasProvider.CreateIcon(0, 201, 201, 16, 16),
            atlasProvider.CreateIcon(0, 221, 201, 16, 16),
            atlasProvider.CreateIcon(0, 241, 201, 16, 16),
            atlasProvider.CreateIcon(0, 261, 201, 16, 16),
            atlasProvider.CreateIcon(0, 281, 201, 16, 16),
            atlasProvider.CreateIcon(0, 301, 201, 16, 16),
            atlasProvider.CreateIcon(0, 321, 201, 16, 16),
            atlasProvider.CreateIcon(0, 341, 201, 16, 16),
            atlasProvider.CreateIcon(0, 361, 201, 16, 16),
            atlasProvider.CreateIcon(0, 381, 201, 16, 16),
            atlasProvider.CreateIcon(0, 401, 201, 16, 16),
            atlasProvider.CreateIcon(0, 421, 201, 16, 16),
            atlasProvider.CreateIcon(0, 441, 201, 16, 16),
            atlasProvider.CreateIcon(0, 461, 201, 16, 16),
            atlasProvider.CreateIcon(0, 481, 201, 16, 16),
            atlasProvider.CreateIcon(0, 501, 201, 16, 16),
            atlasProvider.CreateIcon(0, 521, 201, 16, 16),
            atlasProvider.CreateIcon(0, 541, 201, 16, 16),
            atlasProvider.CreateIcon(0, 561, 201, 16, 16),
            atlasProvider.CreateIcon(0, 581, 201, 16, 16),
            atlasProvider.CreateIcon(0, 601, 201, 16, 16),
            atlasProvider.CreateIcon(0, 621, 201, 16, 16),
            atlasProvider.CreateIcon(0, 641, 201, 16, 16),
            atlasProvider.CreateIcon(0, 661, 201, 16, 16),
            atlasProvider.CreateIcon(0, 681, 201, 16, 16),
            atlasProvider.CreateIcon(0, 701, 201, 16, 16),
            atlasProvider.CreateIcon(0, 721, 201, 16, 16),
            atlasProvider.CreateIcon(0, 741, 201, 16, 16),
            atlasProvider.CreateIcon(0, 761, 201, 16, 16),
            atlasProvider.CreateIcon(0, 781, 201, 16, 16),
            atlasProvider.CreateIcon(0, 801, 201, 16, 16),
            atlasProvider.CreateIcon(0, 821, 201, 16, 16),
            atlasProvider.CreateIcon(0, 841, 201, 16, 16),
            atlasProvider.CreateIcon(0, 861, 201, 16, 16),
            atlasProvider.CreateIcon(0, 881, 201, 16, 16),
            atlasProvider.CreateIcon(0, 901, 201, 16, 16),
            atlasProvider.CreateIcon(0, 921, 201, 16, 16),
            atlasProvider.CreateIcon(0, 941, 201, 16, 16),
            atlasProvider.CreateIcon(0, 961, 201, 16, 16),
            atlasProvider.CreateIcon(0, 981, 201, 16, 16),
            atlasProvider.CreateIcon(0, 1001, 201, 16, 16),
            atlasProvider.CreateIcon(0, 1, 221, 16, 16),
            atlasProvider.CreateIcon(0, 21, 221, 16, 16),
            atlasProvider.CreateIcon(0, 41, 221, 16, 16),
            atlasProvider.CreateIcon(0, 61, 221, 16, 16),
            atlasProvider.CreateIcon(0, 81, 221, 16, 16),
            atlasProvider.CreateIcon(0, 101, 221, 16, 16),
            atlasProvider.CreateIcon(0, 121, 221, 16, 16),
            atlasProvider.CreateIcon(0, 141, 221, 16, 16),
            atlasProvider.CreateIcon(0, 161, 221, 16, 16),
            atlasProvider.CreateIcon(0, 181, 221, 16, 16),
            atlasProvider.CreateIcon(0, 201, 221, 16, 16),
            atlasProvider.CreateIcon(0, 221, 221, 16, 16),
            atlasProvider.CreateIcon(0, 241, 221, 16, 16),
            atlasProvider.CreateIcon(0, 261, 221, 16, 16),
            atlasProvider.CreateIcon(0, 281, 221, 16, 16),
            atlasProvider.CreateIcon(0, 301, 221, 16, 16),
            atlasProvider.CreateIcon(0, 321, 221, 16, 16),
            atlasProvider.CreateIcon(0, 341, 221, 16, 16),
            atlasProvider.CreateIcon(0, 361, 221, 16, 16),
            atlasProvider.CreateIcon(0, 381, 221, 16, 16),
            atlasProvider.CreateIcon(0, 401, 221, 16, 16),
            atlasProvider.CreateIcon(0, 421, 221, 16, 16),
            atlasProvider.CreateIcon(0, 441, 221, 16, 16),
            atlasProvider.CreateIcon(0, 461, 221, 16, 16),
            atlasProvider.CreateIcon(0, 481, 221, 16, 16),
            atlasProvider.CreateIcon(0, 501, 221, 16, 16),
            atlasProvider.CreateIcon(0, 521, 221, 16, 16),
            atlasProvider.CreateIcon(0, 541, 221, 16, 16),
            atlasProvider.CreateIcon(0, 561, 221, 16, 16),
            atlasProvider.CreateIcon(0, 581, 221, 16, 16),
            atlasProvider.CreateIcon(0, 601, 221, 16, 16),
            atlasProvider.CreateIcon(0, 621, 221, 16, 16),
            atlasProvider.CreateIcon(0, 641, 221, 16, 16),
            atlasProvider.CreateIcon(0, 661, 221, 16, 16),
            atlasProvider.CreateIcon(0, 681, 221, 16, 16),
            atlasProvider.CreateIcon(0, 701, 221, 16, 16),
            atlasProvider.CreateIcon(0, 721, 221, 16, 16),
            atlasProvider.CreateIcon(0, 741, 221, 16, 16),
            atlasProvider.CreateIcon(0, 761, 221, 16, 16),
            atlasProvider.CreateIcon(0, 781, 221, 16, 16),
            atlasProvider.CreateIcon(0, 801, 221, 16, 16),
            atlasProvider.CreateIcon(0, 821, 221, 16, 16),
            atlasProvider.CreateIcon(0, 841, 221, 16, 16),
            atlasProvider.CreateIcon(0, 861, 221, 16, 16),
            atlasProvider.CreateIcon(0, 881, 221, 16, 16),
            atlasProvider.CreateIcon(0, 901, 221, 16, 16),
            atlasProvider.CreateIcon(0, 921, 221, 16, 16),
            atlasProvider.CreateIcon(0, 941, 221, 16, 16),
            atlasProvider.CreateIcon(0, 961, 221, 16, 16),
            atlasProvider.CreateIcon(0, 981, 221, 16, 16),
            atlasProvider.CreateIcon(0, 1001, 221, 16, 16),
            atlasProvider.CreateIcon(0, 1, 241, 16, 16),
            atlasProvider.CreateIcon(0, 21, 241, 16, 16),
            atlasProvider.CreateIcon(0, 41, 241, 16, 16),
            atlasProvider.CreateIcon(0, 61, 241, 16, 16),
            atlasProvider.CreateIcon(0, 81, 241, 16, 16),
            atlasProvider.CreateIcon(0, 101, 241, 16, 16),
            atlasProvider.CreateIcon(0, 121, 241, 16, 16),
            atlasProvider.CreateIcon(0, 141, 241, 16, 16),
            atlasProvider.CreateIcon(0, 161, 241, 16, 16),
            atlasProvider.CreateIcon(0, 181, 241, 16, 16),
            atlasProvider.CreateIcon(0, 201, 241, 16, 16),
            atlasProvider.CreateIcon(0, 221, 241, 16, 16),
            atlasProvider.CreateIcon(0, 241, 241, 16, 16),
            atlasProvider.CreateIcon(0, 261, 241, 16, 16),
            atlasProvider.CreateIcon(0, 281, 241, 16, 16),
            atlasProvider.CreateIcon(0, 301, 241, 16, 16),
            atlasProvider.CreateIcon(0, 321, 241, 16, 16),
            atlasProvider.CreateIcon(0, 341, 241, 16, 16),
            atlasProvider.CreateIcon(0, 361, 241, 16, 16),
            atlasProvider.CreateIcon(0, 381, 241, 16, 16),
            atlasProvider.CreateIcon(0, 401, 241, 16, 16),
            atlasProvider.CreateIcon(0, 421, 241, 16, 16),
            atlasProvider.CreateIcon(0, 441, 241, 16, 16),
            atlasProvider.CreateIcon(0, 461, 241, 16, 16),
            atlasProvider.CreateIcon(0, 481, 241, 16, 16),
            atlasProvider.CreateIcon(0, 501, 241, 16, 16),
            atlasProvider.CreateIcon(0, 521, 241, 16, 16),
            atlasProvider.CreateIcon(0, 541, 241, 16, 16),
            atlasProvider.CreateIcon(0, 561, 241, 16, 16),
            atlasProvider.CreateIcon(0, 581, 241, 16, 16),
            atlasProvider.CreateIcon(0, 601, 241, 16, 16),
            atlasProvider.CreateIcon(0, 621, 241, 16, 16),
            atlasProvider.CreateIcon(0, 641, 241, 16, 16),
            atlasProvider.CreateIcon(0, 661, 241, 16, 16),
            atlasProvider.CreateIcon(0, 681, 241, 16, 16),
            atlasProvider.CreateIcon(0, 701, 241, 16, 16),
            atlasProvider.CreateIcon(0, 721, 241, 16, 16),
            atlasProvider.CreateIcon(0, 741, 241, 16, 16),
            atlasProvider.CreateIcon(0, 761, 241, 16, 16),
            atlasProvider.CreateIcon(0, 781, 241, 16, 16),
            atlasProvider.CreateIcon(0, 801, 241, 16, 16),
            atlasProvider.CreateIcon(0, 821, 241, 16, 16),
            atlasProvider.CreateIcon(0, 841, 241, 16, 16),
            atlasProvider.CreateIcon(0, 861, 241, 16, 16),
            atlasProvider.CreateIcon(0, 881, 241, 16, 16),
            atlasProvider.CreateIcon(0, 901, 241, 16, 16),
            atlasProvider.CreateIcon(0, 921, 241, 16, 16),
            atlasProvider.CreateIcon(0, 941, 241, 16, 16),
            atlasProvider.CreateIcon(0, 961, 241, 16, 16),
            atlasProvider.CreateIcon(0, 981, 241, 16, 16),
            atlasProvider.CreateIcon(0, 1001, 241, 16, 16),
            atlasProvider.CreateIcon(0, 1, 261, 16, 16),
            atlasProvider.CreateIcon(0, 21, 261, 16, 16),
            atlasProvider.CreateIcon(0, 41, 261, 16, 16),
            atlasProvider.CreateIcon(0, 61, 261, 16, 16),
            atlasProvider.CreateIcon(0, 81, 261, 16, 16),
            atlasProvider.CreateIcon(0, 101, 261, 16, 16),
            atlasProvider.CreateIcon(0, 121, 261, 16, 16),
            atlasProvider.CreateIcon(0, 141, 261, 16, 16),
            atlasProvider.CreateIcon(0, 161, 261, 16, 16),
            atlasProvider.CreateIcon(0, 181, 261, 16, 16),
            atlasProvider.CreateIcon(0, 201, 261, 16, 16),
            atlasProvider.CreateIcon(0, 221, 261, 16, 16),
            atlasProvider.CreateIcon(0, 241, 261, 16, 16),
            atlasProvider.CreateIcon(0, 261, 261, 16, 16),
            atlasProvider.CreateIcon(0, 281, 261, 16, 16),
            atlasProvider.CreateIcon(0, 301, 261, 16, 16),
            atlasProvider.CreateIcon(0, 321, 261, 16, 16),
            atlasProvider.CreateIcon(0, 341, 261, 16, 16),
            atlasProvider.CreateIcon(0, 361, 261, 16, 16),
            atlasProvider.CreateIcon(0, 381, 261, 16, 16),
            atlasProvider.CreateIcon(0, 401, 261, 16, 16),
            atlasProvider.CreateIcon(0, 421, 261, 16, 16),
            atlasProvider.CreateIcon(0, 441, 261, 16, 16),
            atlasProvider.CreateIcon(0, 461, 261, 16, 16),
            atlasProvider.CreateIcon(0, 481, 261, 16, 16),
            atlasProvider.CreateIcon(0, 501, 261, 16, 16),
            atlasProvider.CreateIcon(0, 521, 261, 16, 16),
            atlasProvider.CreateIcon(0, 541, 261, 16, 16),
            atlasProvider.CreateIcon(0, 561, 261, 16, 16),
            atlasProvider.CreateIcon(0, 581, 261, 16, 16),
            atlasProvider.CreateIcon(0, 601, 261, 16, 16),
            atlasProvider.CreateIcon(0, 621, 261, 16, 16),
            atlasProvider.CreateIcon(0, 641, 261, 16, 16),
            atlasProvider.CreateIcon(0, 661, 261, 16, 16),
            atlasProvider.CreateIcon(0, 681, 261, 16, 16),
            atlasProvider.CreateIcon(0, 701, 261, 16, 16),
            atlasProvider.CreateIcon(0, 721, 261, 16, 16),
            atlasProvider.CreateIcon(0, 741, 261, 16, 16),
            atlasProvider.CreateIcon(0, 761, 261, 16, 16),
            atlasProvider.CreateIcon(0, 781, 261, 16, 16),
            atlasProvider.CreateIcon(0, 801, 261, 16, 16),
            atlasProvider.CreateIcon(0, 821, 261, 16, 16),
            atlasProvider.CreateIcon(0, 841, 261, 16, 16),
            atlasProvider.CreateIcon(0, 861, 261, 16, 16),
            atlasProvider.CreateIcon(0, 881, 261, 16, 16),
            atlasProvider.CreateIcon(0, 901, 261, 16, 16),
            atlasProvider.CreateIcon(0, 921, 261, 16, 16),
            atlasProvider.CreateIcon(0, 941, 261, 16, 16),
            atlasProvider.CreateIcon(0, 961, 261, 16, 16),
            atlasProvider.CreateIcon(0, 981, 261, 16, 16),
            atlasProvider.CreateIcon(0, 1001, 261, 16, 16),
            atlasProvider.CreateIcon(0, 1, 281, 16, 16),
            atlasProvider.CreateIcon(0, 21, 281, 16, 16),
            atlasProvider.CreateIcon(0, 41, 281, 16, 16),
            atlasProvider.CreateIcon(0, 61, 281, 16, 16),
            atlasProvider.CreateIcon(0, 81, 281, 16, 16),
            atlasProvider.CreateIcon(0, 101, 281, 16, 16),
            atlasProvider.CreateIcon(0, 121, 281, 16, 16),
            atlasProvider.CreateIcon(0, 141, 281, 16, 16),
            atlasProvider.CreateIcon(0, 161, 281, 16, 16),
            atlasProvider.CreateIcon(0, 181, 281, 16, 16),
            atlasProvider.CreateIcon(0, 201, 281, 16, 16),
            atlasProvider.CreateIcon(0, 221, 281, 16, 16),
            atlasProvider.CreateIcon(0, 241, 281, 16, 16),
            atlasProvider.CreateIcon(0, 261, 281, 16, 16),
            atlasProvider.CreateIcon(0, 281, 281, 16, 16),
            atlasProvider.CreateIcon(0, 301, 281, 16, 16),
            atlasProvider.CreateIcon(0, 321, 281, 16, 16),
            atlasProvider.CreateIcon(0, 341, 281, 16, 16),
            atlasProvider.CreateIcon(0, 361, 281, 16, 16),
            atlasProvider.CreateIcon(0, 381, 281, 16, 16),
            atlasProvider.CreateIcon(0, 401, 281, 16, 16),
            atlasProvider.CreateIcon(0, 421, 281, 16, 16),
            atlasProvider.CreateIcon(0, 441, 281, 16, 16),
            atlasProvider.CreateIcon(0, 461, 281, 16, 16),
            atlasProvider.CreateIcon(0, 481, 281, 16, 16),
            atlasProvider.CreateIcon(0, 501, 281, 16, 16),
            atlasProvider.CreateIcon(0, 521, 281, 16, 16),
            atlasProvider.CreateIcon(0, 541, 281, 16, 16),
            atlasProvider.CreateIcon(0, 561, 281, 16, 16),
            atlasProvider.CreateIcon(0, 581, 281, 16, 16),
            atlasProvider.CreateIcon(0, 601, 281, 16, 16),
            atlasProvider.CreateIcon(0, 621, 281, 16, 16),
            atlasProvider.CreateIcon(0, 641, 281, 16, 16),
            atlasProvider.CreateIcon(0, 661, 281, 16, 16),
            atlasProvider.CreateIcon(0, 681, 281, 16, 16),
            atlasProvider.CreateIcon(0, 701, 281, 16, 16),
            atlasProvider.CreateIcon(0, 721, 281, 16, 16),
            atlasProvider.CreateIcon(0, 741, 281, 16, 16),
            atlasProvider.CreateIcon(0, 761, 281, 16, 16),
            atlasProvider.CreateIcon(0, 781, 281, 16, 16),
            atlasProvider.CreateIcon(0, 801, 281, 16, 16),
            atlasProvider.CreateIcon(0, 821, 281, 16, 16),
            atlasProvider.CreateIcon(0, 841, 281, 16, 16),
            atlasProvider.CreateIcon(0, 861, 281, 16, 16),
            atlasProvider.CreateIcon(0, 881, 281, 16, 16),
            atlasProvider.CreateIcon(0, 901, 281, 16, 16),
            atlasProvider.CreateIcon(0, 921, 281, 16, 16),
            atlasProvider.CreateIcon(0, 941, 281, 16, 16),
            atlasProvider.CreateIcon(0, 961, 281, 16, 16),
            atlasProvider.CreateIcon(0, 981, 281, 16, 16),
            atlasProvider.CreateIcon(0, 1001, 281, 16, 16),
            atlasProvider.CreateIcon(0, 1, 301, 16, 16),
            atlasProvider.CreateIcon(0, 21, 301, 16, 16),
            atlasProvider.CreateIcon(0, 41, 301, 16, 16),
            atlasProvider.CreateIcon(0, 61, 301, 16, 16),
            atlasProvider.CreateIcon(0, 81, 301, 16, 16),
            atlasProvider.CreateIcon(0, 101, 301, 16, 16),
            atlasProvider.CreateIcon(0, 121, 301, 16, 16),
            atlasProvider.CreateIcon(0, 141, 301, 16, 16),
            atlasProvider.CreateIcon(0, 161, 301, 16, 16),
            atlasProvider.CreateIcon(0, 181, 301, 16, 16),
            atlasProvider.CreateIcon(0, 201, 301, 16, 16),
            atlasProvider.CreateIcon(0, 221, 301, 16, 16),
            atlasProvider.CreateIcon(0, 241, 301, 16, 16),
            atlasProvider.CreateIcon(0, 261, 301, 16, 16),
            atlasProvider.CreateIcon(0, 281, 301, 16, 16),
            atlasProvider.CreateIcon(0, 301, 301, 16, 16),
            atlasProvider.CreateIcon(0, 321, 301, 16, 16),
            atlasProvider.CreateIcon(0, 341, 301, 16, 16),
            atlasProvider.CreateIcon(0, 361, 301, 16, 16),
            atlasProvider.CreateIcon(0, 381, 301, 16, 16),
            atlasProvider.CreateIcon(0, 401, 301, 16, 16),
            atlasProvider.CreateIcon(0, 421, 301, 16, 16),
            atlasProvider.CreateIcon(0, 441, 301, 16, 16),
            atlasProvider.CreateIcon(0, 461, 301, 16, 16),
            atlasProvider.CreateIcon(0, 481, 301, 16, 16),
            atlasProvider.CreateIcon(0, 501, 301, 16, 16),
            atlasProvider.CreateIcon(0, 521, 301, 16, 16),
            atlasProvider.CreateIcon(0, 541, 301, 16, 16),
            atlasProvider.CreateIcon(0, 561, 301, 16, 16),
            atlasProvider.CreateIcon(0, 581, 301, 16, 16),
            atlasProvider.CreateIcon(0, 601, 301, 16, 16),
            atlasProvider.CreateIcon(0, 621, 301, 16, 16),
            atlasProvider.CreateIcon(0, 641, 301, 16, 16),
            atlasProvider.CreateIcon(0, 661, 301, 16, 16),
            atlasProvider.CreateIcon(0, 681, 301, 16, 16),
            atlasProvider.CreateIcon(0, 701, 301, 16, 16),
            atlasProvider.CreateIcon(0, 721, 301, 16, 16),
            atlasProvider.CreateIcon(0, 741, 301, 16, 16),
            atlasProvider.CreateIcon(0, 761, 301, 16, 16),
            atlasProvider.CreateIcon(0, 781, 301, 16, 16),
            atlasProvider.CreateIcon(0, 801, 301, 16, 16),
            atlasProvider.CreateIcon(0, 821, 301, 16, 16),
            atlasProvider.CreateIcon(0, 841, 301, 16, 16),
            atlasProvider.CreateIcon(0, 861, 301, 16, 16),
            atlasProvider.CreateIcon(0, 881, 301, 16, 16),
            atlasProvider.CreateIcon(0, 901, 301, 16, 16),
            atlasProvider.CreateIcon(0, 921, 301, 16, 16),
            atlasProvider.CreateIcon(0, 941, 301, 16, 16),
            atlasProvider.CreateIcon(0, 961, 301, 16, 16),
            atlasProvider.CreateIcon(0, 981, 301, 16, 16),
            atlasProvider.CreateIcon(0, 1001, 301, 16, 16),
            atlasProvider.CreateIcon(0, 1, 321, 16, 16),
            atlasProvider.CreateIcon(0, 21, 321, 16, 16),
            atlasProvider.CreateIcon(0, 41, 321, 16, 16),
            atlasProvider.CreateIcon(0, 61, 321, 16, 16),
            atlasProvider.CreateIcon(0, 81, 321, 16, 16),
            atlasProvider.CreateIcon(0, 101, 321, 16, 16),
            atlasProvider.CreateIcon(0, 121, 321, 16, 16),
            atlasProvider.CreateIcon(0, 141, 321, 16, 16),
            atlasProvider.CreateIcon(0, 161, 321, 16, 16),
            atlasProvider.CreateIcon(0, 181, 321, 16, 16),
            atlasProvider.CreateIcon(0, 201, 321, 16, 16),
            atlasProvider.CreateIcon(0, 221, 321, 16, 16),
            atlasProvider.CreateIcon(0, 241, 321, 16, 16),
            atlasProvider.CreateIcon(0, 261, 321, 16, 16),
            atlasProvider.CreateIcon(0, 281, 321, 16, 16),
            atlasProvider.CreateIcon(0, 301, 321, 16, 16),
            atlasProvider.CreateIcon(0, 321, 321, 16, 16),
            atlasProvider.CreateIcon(0, 341, 321, 16, 16),
            atlasProvider.CreateIcon(0, 361, 321, 16, 16),
            atlasProvider.CreateIcon(0, 381, 321, 16, 16),
            atlasProvider.CreateIcon(0, 401, 321, 16, 16),
            atlasProvider.CreateIcon(0, 421, 321, 16, 16),
            atlasProvider.CreateIcon(0, 441, 321, 16, 16),
            atlasProvider.CreateIcon(0, 461, 321, 16, 16),
            atlasProvider.CreateIcon(0, 481, 321, 16, 16),
            atlasProvider.CreateIcon(0, 501, 321, 16, 16),
            atlasProvider.CreateIcon(0, 521, 321, 16, 16),
            atlasProvider.CreateIcon(0, 541, 321, 16, 16),
            atlasProvider.CreateIcon(0, 561, 321, 16, 16),
            atlasProvider.CreateIcon(0, 581, 321, 16, 16),
            atlasProvider.CreateIcon(0, 601, 321, 16, 16),
            atlasProvider.CreateIcon(0, 621, 321, 16, 16),
            atlasProvider.CreateIcon(0, 641, 321, 16, 16),
            atlasProvider.CreateIcon(0, 661, 321, 16, 16),
            atlasProvider.CreateIcon(0, 681, 321, 16, 16),
            atlasProvider.CreateIcon(0, 701, 321, 16, 16),
            atlasProvider.CreateIcon(0, 721, 321, 16, 16),
            atlasProvider.CreateIcon(0, 741, 321, 16, 16),
            atlasProvider.CreateIcon(0, 761, 321, 16, 16),
            atlasProvider.CreateIcon(0, 781, 321, 16, 16),
            atlasProvider.CreateIcon(0, 801, 321, 16, 16),
            atlasProvider.CreateIcon(0, 821, 321, 16, 16),
            atlasProvider.CreateIcon(0, 841, 321, 16, 16),
            atlasProvider.CreateIcon(0, 861, 321, 16, 16),
            atlasProvider.CreateIcon(0, 881, 321, 16, 16),
            atlasProvider.CreateIcon(0, 901, 321, 16, 16),
            atlasProvider.CreateIcon(0, 921, 321, 16, 16),
            atlasProvider.CreateIcon(0, 941, 321, 16, 16),
            atlasProvider.CreateIcon(0, 961, 321, 16, 16),
            atlasProvider.CreateIcon(0, 981, 321, 16, 16),
            atlasProvider.CreateIcon(0, 1001, 321, 16, 16),
            atlasProvider.CreateIcon(0, 1, 341, 16, 16),
            atlasProvider.CreateIcon(0, 21, 341, 16, 16),
            atlasProvider.CreateIcon(0, 41, 341, 16, 16),
            atlasProvider.CreateIcon(0, 61, 341, 16, 16),
            atlasProvider.CreateIcon(0, 81, 341, 16, 16),
            atlasProvider.CreateIcon(0, 101, 341, 16, 16),
            atlasProvider.CreateIcon(0, 121, 341, 16, 16),
            atlasProvider.CreateIcon(0, 141, 341, 16, 16),
            atlasProvider.CreateIcon(0, 161, 341, 16, 16),
            atlasProvider.CreateIcon(0, 181, 341, 16, 16),
            atlasProvider.CreateIcon(0, 201, 341, 16, 16),
            atlasProvider.CreateIcon(0, 221, 341, 16, 16),
            atlasProvider.CreateIcon(0, 241, 341, 16, 16),
            atlasProvider.CreateIcon(0, 261, 341, 16, 16),
            atlasProvider.CreateIcon(0, 281, 341, 16, 16),
            atlasProvider.CreateIcon(0, 301, 341, 16, 16),
            atlasProvider.CreateIcon(0, 321, 341, 16, 16),
            atlasProvider.CreateIcon(0, 341, 341, 16, 16),
            atlasProvider.CreateIcon(0, 361, 341, 16, 16),
            atlasProvider.CreateIcon(0, 381, 341, 16, 16),
            atlasProvider.CreateIcon(0, 401, 341, 16, 16),
            atlasProvider.CreateIcon(0, 421, 341, 16, 16),
            atlasProvider.CreateIcon(0, 441, 341, 16, 16),
            atlasProvider.CreateIcon(0, 461, 341, 16, 16),
            atlasProvider.CreateIcon(0, 481, 341, 16, 16),
            atlasProvider.CreateIcon(0, 501, 341, 16, 16),
            atlasProvider.CreateIcon(0, 521, 341, 16, 16),
            atlasProvider.CreateIcon(0, 541, 341, 16, 16),
            atlasProvider.CreateIcon(0, 561, 341, 16, 16),
            atlasProvider.CreateIcon(0, 581, 341, 16, 16),
            atlasProvider.CreateIcon(0, 601, 341, 16, 16),
            atlasProvider.CreateIcon(0, 621, 341, 16, 16),
            atlasProvider.CreateIcon(0, 641, 341, 16, 16),
            atlasProvider.CreateIcon(0, 661, 341, 16, 16),
            atlasProvider.CreateIcon(0, 681, 341, 16, 16),
            atlasProvider.CreateIcon(0, 701, 341, 16, 16),
            atlasProvider.CreateIcon(0, 721, 341, 16, 16),
            atlasProvider.CreateIcon(0, 741, 341, 16, 16),
            atlasProvider.CreateIcon(0, 761, 341, 16, 16),
            atlasProvider.CreateIcon(0, 781, 341, 16, 16),
            atlasProvider.CreateIcon(0, 801, 341, 16, 16),
            atlasProvider.CreateIcon(0, 821, 341, 16, 16),
            atlasProvider.CreateIcon(0, 841, 341, 16, 16),
            atlasProvider.CreateIcon(0, 861, 341, 16, 16),
            atlasProvider.CreateIcon(0, 881, 341, 16, 16),
            atlasProvider.CreateIcon(0, 901, 341, 16, 16),
            atlasProvider.CreateIcon(0, 921, 341, 16, 16),
            atlasProvider.CreateIcon(0, 941, 341, 16, 16),
            atlasProvider.CreateIcon(0, 961, 341, 16, 16),
            atlasProvider.CreateIcon(0, 981, 341, 16, 16),
            atlasProvider.CreateIcon(0, 1001, 341, 16, 16),
            atlasProvider.CreateIcon(0, 1, 361, 16, 16),
            atlasProvider.CreateIcon(0, 21, 361, 16, 16),
            atlasProvider.CreateIcon(0, 41, 361, 16, 16),
            atlasProvider.CreateIcon(0, 61, 361, 16, 16),
            atlasProvider.CreateIcon(0, 81, 361, 16, 16),
            atlasProvider.CreateIcon(0, 101, 361, 16, 16),
            atlasProvider.CreateIcon(0, 121, 361, 16, 16),
            atlasProvider.CreateIcon(0, 141, 361, 16, 16),
            atlasProvider.CreateIcon(0, 161, 361, 16, 16),
            atlasProvider.CreateIcon(0, 181, 361, 16, 16),
            atlasProvider.CreateIcon(0, 201, 361, 16, 16),
            atlasProvider.CreateIcon(0, 221, 361, 16, 16),
            atlasProvider.CreateIcon(0, 241, 361, 16, 16),
            atlasProvider.CreateIcon(0, 261, 361, 16, 16),
            atlasProvider.CreateIcon(0, 281, 361, 16, 16),
            atlasProvider.CreateIcon(0, 301, 361, 16, 16),
            atlasProvider.CreateIcon(0, 321, 361, 16, 16),
            atlasProvider.CreateIcon(0, 341, 361, 16, 16),
            atlasProvider.CreateIcon(0, 361, 361, 16, 16),
            atlasProvider.CreateIcon(0, 381, 361, 16, 16),
            atlasProvider.CreateIcon(0, 401, 361, 16, 16),
            atlasProvider.CreateIcon(0, 421, 361, 16, 16),
            atlasProvider.CreateIcon(0, 441, 361, 16, 16),
            atlasProvider.CreateIcon(0, 461, 361, 16, 16),
            atlasProvider.CreateIcon(0, 481, 361, 16, 16),
            atlasProvider.CreateIcon(0, 501, 361, 16, 16),
            atlasProvider.CreateIcon(0, 521, 361, 16, 16),
            atlasProvider.CreateIcon(0, 541, 361, 16, 16),
            atlasProvider.CreateIcon(0, 561, 361, 16, 16),
            atlasProvider.CreateIcon(0, 581, 361, 16, 16),
            atlasProvider.CreateIcon(0, 601, 361, 16, 16),
            atlasProvider.CreateIcon(0, 621, 361, 16, 16),
            atlasProvider.CreateIcon(0, 641, 361, 16, 16),
            atlasProvider.CreateIcon(0, 661, 361, 16, 16),
            atlasProvider.CreateIcon(0, 681, 361, 16, 16),
            atlasProvider.CreateIcon(0, 701, 361, 16, 16),
            atlasProvider.CreateIcon(0, 721, 361, 16, 16),
            atlasProvider.CreateIcon(0, 741, 361, 16, 16),
            atlasProvider.CreateIcon(0, 761, 361, 16, 16),
            atlasProvider.CreateIcon(0, 781, 361, 16, 16),
            atlasProvider.CreateIcon(0, 801, 361, 16, 16),
            atlasProvider.CreateIcon(0, 821, 361, 16, 16),
            atlasProvider.CreateIcon(0, 841, 361, 16, 16),
            atlasProvider.CreateIcon(0, 861, 361, 16, 16),
            atlasProvider.CreateIcon(0, 881, 361, 16, 16),
            atlasProvider.CreateIcon(0, 901, 361, 16, 16),
            atlasProvider.CreateIcon(0, 921, 361, 16, 16),
            atlasProvider.CreateIcon(0, 941, 361, 16, 16),
            atlasProvider.CreateIcon(0, 961, 361, 16, 16),
            atlasProvider.CreateIcon(0, 981, 361, 16, 16),
            atlasProvider.CreateIcon(0, 1001, 361, 16, 16),
            atlasProvider.CreateIcon(0, 1, 381, 16, 16),
            atlasProvider.CreateIcon(0, 21, 381, 16, 16),
            atlasProvider.CreateIcon(0, 41, 381, 16, 16),
            atlasProvider.CreateIcon(0, 61, 381, 16, 16),
            atlasProvider.CreateIcon(0, 81, 381, 16, 16),
            atlasProvider.CreateIcon(0, 101, 381, 16, 16),
            atlasProvider.CreateIcon(0, 121, 381, 16, 16),
            atlasProvider.CreateIcon(0, 141, 381, 16, 16),
            atlasProvider.CreateIcon(0, 161, 381, 16, 16),
            atlasProvider.CreateIcon(0, 181, 381, 16, 16),
            atlasProvider.CreateIcon(0, 201, 381, 16, 16),
            atlasProvider.CreateIcon(0, 221, 381, 16, 16),
            atlasProvider.CreateIcon(0, 241, 381, 16, 16),
            atlasProvider.CreateIcon(0, 261, 381, 16, 16),
            atlasProvider.CreateIcon(0, 281, 381, 16, 16),
            atlasProvider.CreateIcon(0, 301, 381, 16, 16),
            atlasProvider.CreateIcon(0, 321, 381, 16, 16),
            atlasProvider.CreateIcon(0, 341, 381, 16, 16),
            atlasProvider.CreateIcon(0, 361, 381, 16, 16),
            atlasProvider.CreateIcon(0, 381, 381, 16, 16),
            atlasProvider.CreateIcon(0, 401, 381, 16, 16),
            atlasProvider.CreateIcon(0, 421, 381, 16, 16),
            atlasProvider.CreateIcon(0, 441, 381, 16, 16),
            atlasProvider.CreateIcon(0, 461, 381, 16, 16),
            atlasProvider.CreateIcon(0, 481, 381, 16, 16),
            atlasProvider.CreateIcon(0, 501, 381, 16, 16),
            atlasProvider.CreateIcon(0, 521, 381, 16, 16),
            atlasProvider.CreateIcon(0, 541, 381, 16, 16),
            atlasProvider.CreateIcon(0, 561, 381, 16, 16),
            atlasProvider.CreateIcon(0, 581, 381, 16, 16),
            atlasProvider.CreateIcon(0, 601, 381, 16, 16),
            atlasProvider.CreateIcon(0, 621, 381, 16, 16),
            atlasProvider.CreateIcon(0, 641, 381, 16, 16),
            atlasProvider.CreateIcon(0, 661, 381, 16, 16),
            atlasProvider.CreateIcon(0, 681, 381, 16, 16),
            atlasProvider.CreateIcon(0, 701, 381, 16, 16),
            atlasProvider.CreateIcon(0, 721, 381, 16, 16),
            atlasProvider.CreateIcon(0, 741, 381, 16, 16),
            atlasProvider.CreateIcon(0, 761, 381, 16, 16),
            atlasProvider.CreateIcon(0, 781, 381, 16, 16),
            atlasProvider.CreateIcon(0, 801, 381, 16, 16),
            atlasProvider.CreateIcon(0, 821, 381, 16, 16),
            atlasProvider.CreateIcon(0, 841, 381, 16, 16),
            atlasProvider.CreateIcon(0, 861, 381, 16, 16),
            atlasProvider.CreateIcon(0, 881, 381, 16, 16),
            atlasProvider.CreateIcon(0, 901, 381, 16, 16),
            atlasProvider.CreateIcon(0, 921, 381, 16, 16),
            atlasProvider.CreateIcon(0, 941, 381, 16, 16),
            atlasProvider.CreateIcon(0, 961, 381, 16, 16),
            atlasProvider.CreateIcon(0, 981, 381, 16, 16),
            atlasProvider.CreateIcon(0, 1001, 381, 16, 16),
            atlasProvider.CreateIcon(0, 1, 401, 16, 16),
            atlasProvider.CreateIcon(0, 21, 401, 16, 16),
            atlasProvider.CreateIcon(0, 41, 401, 16, 16),
            atlasProvider.CreateIcon(0, 61, 401, 16, 16),
            atlasProvider.CreateIcon(0, 81, 401, 16, 16),
            atlasProvider.CreateIcon(0, 101, 401, 16, 16),
            atlasProvider.CreateIcon(0, 121, 401, 16, 16),
            atlasProvider.CreateIcon(0, 141, 401, 16, 16),
            atlasProvider.CreateIcon(0, 161, 401, 16, 16),
            atlasProvider.CreateIcon(0, 181, 401, 16, 16),
            atlasProvider.CreateIcon(0, 201, 401, 16, 16),
            atlasProvider.CreateIcon(0, 221, 401, 16, 16),
            atlasProvider.CreateIcon(0, 241, 401, 16, 16),
            atlasProvider.CreateIcon(0, 261, 401, 16, 16),
            atlasProvider.CreateIcon(0, 281, 401, 16, 16),
            atlasProvider.CreateIcon(0, 301, 401, 16, 16),
            atlasProvider.CreateIcon(0, 321, 401, 16, 16),
            atlasProvider.CreateIcon(0, 341, 401, 16, 16),
            atlasProvider.CreateIcon(0, 361, 401, 16, 16),
            atlasProvider.CreateIcon(0, 381, 401, 16, 16),
            atlasProvider.CreateIcon(0, 401, 401, 16, 16),
            atlasProvider.CreateIcon(0, 421, 401, 16, 16),
            atlasProvider.CreateIcon(0, 441, 401, 16, 16),
            atlasProvider.CreateIcon(0, 461, 401, 16, 16),
            atlasProvider.CreateIcon(0, 481, 401, 16, 16),
            atlasProvider.CreateIcon(0, 501, 401, 16, 16),
            atlasProvider.CreateIcon(0, 521, 401, 16, 16),
            atlasProvider.CreateIcon(0, 541, 401, 16, 16),
            atlasProvider.CreateIcon(0, 561, 401, 16, 16),
            atlasProvider.CreateIcon(0, 581, 401, 16, 16),
            atlasProvider.CreateIcon(0, 601, 401, 16, 16),
            atlasProvider.CreateIcon(0, 621, 401, 16, 16),
            atlasProvider.CreateIcon(0, 641, 401, 16, 16),
            atlasProvider.CreateIcon(0, 661, 401, 16, 16),
            atlasProvider.CreateIcon(0, 681, 401, 16, 16),
            atlasProvider.CreateIcon(0, 701, 401, 16, 16),
            atlasProvider.CreateIcon(0, 721, 401, 16, 16),
            atlasProvider.CreateIcon(0, 741, 401, 16, 16),
            atlasProvider.CreateIcon(0, 761, 401, 16, 16),
            atlasProvider.CreateIcon(0, 781, 401, 16, 16),
            atlasProvider.CreateIcon(0, 801, 401, 16, 16),
            atlasProvider.CreateIcon(0, 821, 401, 16, 16),
            atlasProvider.CreateIcon(0, 841, 401, 16, 16),
            atlasProvider.CreateIcon(0, 861, 401, 16, 16),
            atlasProvider.CreateIcon(0, 881, 401, 16, 16),
            atlasProvider.CreateIcon(0, 901, 401, 16, 16),
            atlasProvider.CreateIcon(0, 921, 401, 16, 16),
            atlasProvider.CreateIcon(0, 941, 401, 16, 16),
            atlasProvider.CreateIcon(0, 961, 401, 16, 16),
            atlasProvider.CreateIcon(0, 981, 401, 16, 16),
            atlasProvider.CreateIcon(0, 1001, 401, 16, 16),
            atlasProvider.CreateIcon(0, 1, 421, 16, 16),
            atlasProvider.CreateIcon(0, 21, 421, 16, 16),
            atlasProvider.CreateIcon(0, 41, 421, 16, 16),
            atlasProvider.CreateIcon(0, 61, 421, 16, 16),
            atlasProvider.CreateIcon(0, 81, 421, 16, 16),
            atlasProvider.CreateIcon(0, 101, 421, 16, 16),
            atlasProvider.CreateIcon(0, 121, 421, 16, 16),
            atlasProvider.CreateIcon(0, 141, 421, 16, 16),
            atlasProvider.CreateIcon(0, 161, 421, 16, 16),
            atlasProvider.CreateIcon(0, 181, 421, 16, 16),
            atlasProvider.CreateIcon(0, 201, 421, 16, 16),
            atlasProvider.CreateIcon(0, 221, 421, 16, 16),
            atlasProvider.CreateIcon(0, 241, 421, 16, 16),
            atlasProvider.CreateIcon(0, 261, 421, 16, 16),
            atlasProvider.CreateIcon(0, 281, 421, 16, 16),
            atlasProvider.CreateIcon(0, 301, 421, 16, 16),
            atlasProvider.CreateIcon(0, 321, 421, 16, 16),
            atlasProvider.CreateIcon(0, 341, 421, 16, 16),
            atlasProvider.CreateIcon(0, 361, 421, 16, 16),
            atlasProvider.CreateIcon(0, 381, 421, 16, 16),
            atlasProvider.CreateIcon(0, 401, 421, 16, 16),
            atlasProvider.CreateIcon(0, 421, 421, 16, 16),
            atlasProvider.CreateIcon(0, 441, 421, 16, 16),
            atlasProvider.CreateIcon(0, 461, 421, 16, 16),
            atlasProvider.CreateIcon(0, 481, 421, 16, 16),
            atlasProvider.CreateIcon(0, 501, 421, 16, 16),
            atlasProvider.CreateIcon(0, 521, 421, 16, 16),
            atlasProvider.CreateIcon(0, 541, 421, 16, 16),
            atlasProvider.CreateIcon(0, 561, 421, 16, 16),
            atlasProvider.CreateIcon(0, 581, 421, 16, 16),
            atlasProvider.CreateIcon(0, 601, 421, 16, 16),
            atlasProvider.CreateIcon(0, 621, 421, 16, 16),
            atlasProvider.CreateIcon(0, 641, 421, 16, 16),
            atlasProvider.CreateIcon(0, 661, 421, 16, 16),
            atlasProvider.CreateIcon(0, 681, 421, 16, 16),
            atlasProvider.CreateIcon(0, 701, 421, 16, 16),
            atlasProvider.CreateIcon(0, 721, 421, 16, 16),
            atlasProvider.CreateIcon(0, 741, 421, 16, 16),
            atlasProvider.CreateIcon(0, 761, 421, 16, 16),
            atlasProvider.CreateIcon(0, 781, 421, 16, 16),
            atlasProvider.CreateIcon(0, 801, 421, 16, 16),
            atlasProvider.CreateIcon(0, 821, 421, 16, 16),
            atlasProvider.CreateIcon(0, 841, 421, 16, 16),
            atlasProvider.CreateIcon(0, 861, 421, 16, 16),
            atlasProvider.CreateIcon(0, 881, 421, 16, 16),
            atlasProvider.CreateIcon(0, 901, 421, 16, 16),
            atlasProvider.CreateIcon(0, 921, 421, 16, 16),
            atlasProvider.CreateIcon(0, 941, 421, 16, 16),
            atlasProvider.CreateIcon(0, 961, 421, 16, 16),
            atlasProvider.CreateIcon(0, 981, 421, 16, 16),
            atlasProvider.CreateIcon(0, 1001, 421, 16, 16),
            atlasProvider.CreateIcon(0, 1, 441, 16, 16),
            atlasProvider.CreateIcon(0, 21, 441, 16, 16),
            atlasProvider.CreateIcon(0, 41, 441, 16, 16),
            atlasProvider.CreateIcon(0, 61, 441, 16, 16),
            atlasProvider.CreateIcon(0, 81, 441, 16, 16),
            atlasProvider.CreateIcon(0, 101, 441, 16, 16),
            atlasProvider.CreateIcon(0, 121, 441, 16, 16),
            atlasProvider.CreateIcon(0, 141, 441, 16, 16),
            atlasProvider.CreateIcon(0, 161, 441, 16, 16),
            atlasProvider.CreateIcon(0, 181, 441, 16, 16),
            atlasProvider.CreateIcon(0, 201, 441, 16, 16),
            atlasProvider.CreateIcon(0, 221, 441, 16, 16),
            atlasProvider.CreateIcon(0, 241, 441, 16, 16),
            atlasProvider.CreateIcon(0, 261, 441, 16, 16),
            atlasProvider.CreateIcon(0, 281, 441, 16, 16),
            atlasProvider.CreateIcon(0, 301, 441, 16, 16),
            atlasProvider.CreateIcon(0, 321, 441, 16, 16),
            atlasProvider.CreateIcon(0, 341, 441, 16, 16),
            atlasProvider.CreateIcon(0, 361, 441, 16, 16),
            atlasProvider.CreateIcon(0, 381, 441, 16, 16),
            atlasProvider.CreateIcon(0, 401, 441, 16, 16),
            atlasProvider.CreateIcon(0, 421, 441, 16, 16),
            atlasProvider.CreateIcon(0, 441, 441, 16, 16),
            atlasProvider.CreateIcon(0, 461, 441, 16, 16),
            atlasProvider.CreateIcon(0, 481, 441, 16, 16),
            atlasProvider.CreateIcon(0, 501, 441, 16, 16),
            atlasProvider.CreateIcon(0, 521, 441, 16, 16),
            atlasProvider.CreateIcon(0, 541, 441, 16, 16),
            atlasProvider.CreateIcon(0, 561, 441, 16, 16),
            atlasProvider.CreateIcon(0, 581, 441, 16, 16),
            atlasProvider.CreateIcon(0, 601, 441, 16, 16),
            atlasProvider.CreateIcon(0, 621, 441, 16, 16),
            atlasProvider.CreateIcon(0, 641, 441, 16, 16),
            atlasProvider.CreateIcon(0, 661, 441, 16, 16),
            atlasProvider.CreateIcon(0, 681, 441, 16, 16),
            atlasProvider.CreateIcon(0, 701, 441, 16, 16),
            atlasProvider.CreateIcon(0, 721, 441, 16, 16),
            atlasProvider.CreateIcon(0, 741, 441, 16, 16),
            atlasProvider.CreateIcon(0, 761, 441, 16, 16),
            atlasProvider.CreateIcon(0, 781, 441, 16, 16),
            atlasProvider.CreateIcon(0, 801, 441, 16, 16),
            atlasProvider.CreateIcon(0, 821, 441, 16, 16),
            atlasProvider.CreateIcon(0, 841, 441, 16, 16),
            atlasProvider.CreateIcon(0, 861, 441, 16, 16),
            atlasProvider.CreateIcon(0, 881, 441, 16, 16),
            atlasProvider.CreateIcon(0, 901, 441, 16, 16),
            atlasProvider.CreateIcon(0, 921, 441, 16, 16),
            atlasProvider.CreateIcon(0, 941, 441, 16, 16),
            atlasProvider.CreateIcon(0, 961, 441, 16, 16),
            atlasProvider.CreateIcon(0, 981, 441, 16, 16),
            atlasProvider.CreateIcon(0, 1001, 441, 16, 16),
            atlasProvider.CreateIcon(0, 1, 461, 16, 16),
            atlasProvider.CreateIcon(0, 21, 461, 16, 16),
            atlasProvider.CreateIcon(0, 41, 461, 16, 16),
            atlasProvider.CreateIcon(0, 61, 461, 16, 16),
            atlasProvider.CreateIcon(0, 81, 461, 16, 16),
            atlasProvider.CreateIcon(0, 101, 461, 16, 16),
            atlasProvider.CreateIcon(0, 121, 461, 16, 16),
            atlasProvider.CreateIcon(0, 141, 461, 16, 16),
            atlasProvider.CreateIcon(0, 161, 461, 16, 16),
            atlasProvider.CreateIcon(0, 181, 461, 16, 16),
            atlasProvider.CreateIcon(0, 201, 461, 16, 16),
            atlasProvider.CreateIcon(0, 221, 461, 16, 16),
            atlasProvider.CreateIcon(0, 241, 461, 16, 16),
            atlasProvider.CreateIcon(0, 261, 461, 16, 16),
            atlasProvider.CreateIcon(0, 281, 461, 16, 16),
            atlasProvider.CreateIcon(0, 301, 461, 16, 16),
            atlasProvider.CreateIcon(0, 321, 461, 16, 16),
            atlasProvider.CreateIcon(0, 341, 461, 16, 16),
            atlasProvider.CreateIcon(0, 361, 461, 16, 16),
            atlasProvider.CreateIcon(0, 381, 461, 16, 16),
            atlasProvider.CreateIcon(0, 401, 461, 16, 16),
            atlasProvider.CreateIcon(0, 421, 461, 16, 16),
            atlasProvider.CreateIcon(0, 441, 461, 16, 16),
            atlasProvider.CreateIcon(0, 461, 461, 16, 16),
            atlasProvider.CreateIcon(0, 481, 461, 16, 16),
            atlasProvider.CreateIcon(0, 501, 461, 16, 16),
            atlasProvider.CreateIcon(0, 521, 461, 16, 16),
            atlasProvider.CreateIcon(0, 541, 461, 16, 16),
            atlasProvider.CreateIcon(0, 561, 461, 16, 16),
            atlasProvider.CreateIcon(0, 581, 461, 16, 16),
            atlasProvider.CreateIcon(0, 601, 461, 16, 16),
            atlasProvider.CreateIcon(0, 621, 461, 16, 16),
            atlasProvider.CreateIcon(0, 641, 461, 16, 16),
            atlasProvider.CreateIcon(0, 661, 461, 16, 16),
            atlasProvider.CreateIcon(0, 681, 461, 16, 16),
            atlasProvider.CreateIcon(0, 701, 461, 16, 16),
            atlasProvider.CreateIcon(0, 721, 461, 16, 16),
            atlasProvider.CreateIcon(0, 741, 461, 16, 16),
            atlasProvider.CreateIcon(0, 761, 461, 16, 16),
            atlasProvider.CreateIcon(0, 781, 461, 16, 16),
            atlasProvider.CreateIcon(0, 801, 461, 16, 16),
            atlasProvider.CreateIcon(0, 821, 461, 16, 16),
            atlasProvider.CreateIcon(0, 841, 461, 16, 16),
            atlasProvider.CreateIcon(0, 861, 461, 16, 16),
            atlasProvider.CreateIcon(0, 881, 461, 16, 16),
            atlasProvider.CreateIcon(0, 901, 461, 16, 16),
            atlasProvider.CreateIcon(0, 921, 461, 16, 16),
            atlasProvider.CreateIcon(0, 941, 461, 16, 16),
            atlasProvider.CreateIcon(0, 961, 461, 16, 16),
            atlasProvider.CreateIcon(0, 981, 461, 16, 16),
            atlasProvider.CreateIcon(0, 1001, 461, 16, 16),
            atlasProvider.CreateIcon(0, 1, 481, 16, 16),
            atlasProvider.CreateIcon(0, 21, 481, 16, 16),
            atlasProvider.CreateIcon(0, 41, 481, 16, 16),
            atlasProvider.CreateIcon(0, 61, 481, 16, 16),
            atlasProvider.CreateIcon(0, 81, 481, 16, 16),
            atlasProvider.CreateIcon(0, 101, 481, 16, 16),
            atlasProvider.CreateIcon(0, 121, 481, 16, 16),
            atlasProvider.CreateIcon(0, 141, 481, 16, 16),
            atlasProvider.CreateIcon(0, 161, 481, 16, 16),
            atlasProvider.CreateIcon(0, 181, 481, 16, 16),
            atlasProvider.CreateIcon(0, 201, 481, 16, 16),
            atlasProvider.CreateIcon(0, 221, 481, 16, 16),
            atlasProvider.CreateIcon(0, 241, 481, 16, 16),
            atlasProvider.CreateIcon(0, 261, 481, 16, 16),
            atlasProvider.CreateIcon(0, 281, 481, 16, 16),
            atlasProvider.CreateIcon(0, 301, 481, 16, 16),
            atlasProvider.CreateIcon(0, 321, 481, 16, 16),
            atlasProvider.CreateIcon(0, 341, 481, 16, 16),
            atlasProvider.CreateIcon(0, 361, 481, 16, 16),
            atlasProvider.CreateIcon(0, 381, 481, 16, 16),
            atlasProvider.CreateIcon(0, 401, 481, 16, 16),
            atlasProvider.CreateIcon(0, 421, 481, 16, 16),
            atlasProvider.CreateIcon(0, 441, 481, 16, 16),
            atlasProvider.CreateIcon(0, 461, 481, 16, 16),
            atlasProvider.CreateIcon(0, 481, 481, 16, 16),
            atlasProvider.CreateIcon(0, 501, 481, 16, 16),
            atlasProvider.CreateIcon(0, 521, 481, 16, 16),
            atlasProvider.CreateIcon(0, 541, 481, 16, 16),
            atlasProvider.CreateIcon(0, 561, 481, 16, 16),
            atlasProvider.CreateIcon(0, 581, 481, 16, 16),
            atlasProvider.CreateIcon(0, 601, 481, 16, 16),
            atlasProvider.CreateIcon(0, 621, 481, 16, 16),
            atlasProvider.CreateIcon(0, 641, 481, 16, 16),
            atlasProvider.CreateIcon(0, 661, 481, 16, 16),
            atlasProvider.CreateIcon(0, 681, 481, 16, 16),
            atlasProvider.CreateIcon(0, 701, 481, 16, 16),
            atlasProvider.CreateIcon(0, 721, 481, 16, 16),
            atlasProvider.CreateIcon(0, 741, 481, 16, 16),
            atlasProvider.CreateIcon(0, 761, 481, 16, 16),
            atlasProvider.CreateIcon(0, 781, 481, 16, 16),
            atlasProvider.CreateIcon(0, 801, 481, 16, 16),
            atlasProvider.CreateIcon(0, 821, 481, 16, 16),
            atlasProvider.CreateIcon(0, 841, 481, 16, 16),
            atlasProvider.CreateIcon(0, 861, 481, 16, 16),
            atlasProvider.CreateIcon(0, 881, 481, 16, 16),
            atlasProvider.CreateIcon(0, 901, 481, 16, 16),
            atlasProvider.CreateIcon(0, 921, 481, 16, 16),
            atlasProvider.CreateIcon(0, 941, 481, 16, 16),
            atlasProvider.CreateIcon(0, 961, 481, 16, 16),
            atlasProvider.CreateIcon(0, 981, 481, 16, 16),
            atlasProvider.CreateIcon(0, 1001, 481, 16, 16),
            atlasProvider.CreateIcon(0, 1, 501, 16, 16),
            atlasProvider.CreateIcon(0, 21, 501, 16, 16),
            atlasProvider.CreateIcon(0, 41, 501, 16, 16),
            atlasProvider.CreateIcon(0, 61, 501, 16, 16),
            atlasProvider.CreateIcon(0, 81, 501, 16, 16),
            atlasProvider.CreateIcon(0, 101, 501, 16, 16),
            atlasProvider.CreateIcon(0, 121, 501, 16, 16),
            atlasProvider.CreateIcon(0, 141, 501, 16, 16),
            atlasProvider.CreateIcon(0, 161, 501, 16, 16),
            atlasProvider.CreateIcon(0, 181, 501, 16, 16),
            atlasProvider.CreateIcon(0, 201, 501, 16, 16),
            atlasProvider.CreateIcon(0, 221, 501, 16, 16),
            atlasProvider.CreateIcon(0, 241, 501, 16, 16),
            atlasProvider.CreateIcon(0, 261, 501, 16, 16),
            atlasProvider.CreateIcon(0, 281, 501, 16, 16),
            atlasProvider.CreateIcon(0, 301, 501, 16, 16),
            atlasProvider.CreateIcon(0, 321, 501, 16, 16),
            atlasProvider.CreateIcon(0, 341, 501, 16, 16),
            atlasProvider.CreateIcon(0, 361, 501, 16, 16),
            atlasProvider.CreateIcon(0, 381, 501, 16, 16),
            atlasProvider.CreateIcon(0, 401, 501, 16, 16),
            atlasProvider.CreateIcon(0, 421, 501, 16, 16),
            atlasProvider.CreateIcon(0, 441, 501, 16, 16),
            atlasProvider.CreateIcon(0, 461, 501, 16, 16),
            atlasProvider.CreateIcon(0, 481, 501, 16, 16),
            atlasProvider.CreateIcon(0, 501, 501, 16, 16),
            atlasProvider.CreateIcon(0, 521, 501, 16, 16),
            atlasProvider.CreateIcon(0, 541, 501, 16, 16),
            atlasProvider.CreateIcon(0, 561, 501, 16, 16),
            atlasProvider.CreateIcon(0, 581, 501, 16, 16),
            atlasProvider.CreateIcon(0, 601, 501, 16, 16),
            atlasProvider.CreateIcon(0, 621, 501, 16, 16),
            atlasProvider.CreateIcon(0, 641, 501, 16, 16),
            atlasProvider.CreateIcon(0, 661, 501, 16, 16),
            atlasProvider.CreateIcon(0, 681, 501, 16, 16),
            atlasProvider.CreateIcon(0, 701, 501, 16, 16),
            atlasProvider.CreateIcon(0, 721, 501, 16, 16),
            atlasProvider.CreateIcon(0, 741, 501, 16, 16),
            atlasProvider.CreateIcon(0, 761, 501, 16, 16),
            atlasProvider.CreateIcon(0, 781, 501, 16, 16),
            atlasProvider.CreateIcon(0, 801, 501, 16, 16),
            atlasProvider.CreateIcon(0, 821, 501, 16, 16),
            atlasProvider.CreateIcon(0, 841, 501, 16, 16),
            atlasProvider.CreateIcon(0, 861, 501, 16, 16),
            atlasProvider.CreateIcon(0, 881, 501, 16, 16),
            atlasProvider.CreateIcon(0, 901, 501, 16, 16),
            atlasProvider.CreateIcon(0, 921, 501, 16, 16),
            atlasProvider.CreateIcon(0, 941, 501, 16, 16),
            atlasProvider.CreateIcon(0, 961, 501, 16, 16),
            atlasProvider.CreateIcon(0, 981, 501, 16, 16),
            atlasProvider.CreateIcon(0, 1001, 501, 16, 16),
            atlasProvider.CreateIcon(0, 1, 521, 16, 16),
            atlasProvider.CreateIcon(0, 21, 521, 16, 16),
            atlasProvider.CreateIcon(0, 41, 521, 16, 16),
            atlasProvider.CreateIcon(0, 61, 521, 16, 16),
            atlasProvider.CreateIcon(0, 81, 521, 16, 16),
            atlasProvider.CreateIcon(0, 101, 521, 16, 16),
            atlasProvider.CreateIcon(0, 121, 521, 16, 16),
            atlasProvider.CreateIcon(0, 141, 521, 16, 16),
            atlasProvider.CreateIcon(0, 161, 521, 16, 16),
            atlasProvider.CreateIcon(0, 181, 521, 16, 16),
            atlasProvider.CreateIcon(0, 201, 521, 16, 16),
            atlasProvider.CreateIcon(0, 221, 521, 16, 16),
            atlasProvider.CreateIcon(0, 241, 521, 16, 16),
            atlasProvider.CreateIcon(0, 261, 521, 16, 16),
            atlasProvider.CreateIcon(0, 281, 521, 16, 16),
            atlasProvider.CreateIcon(0, 301, 521, 16, 16),
            atlasProvider.CreateIcon(0, 321, 521, 16, 16),
            atlasProvider.CreateIcon(0, 341, 521, 16, 16),
            atlasProvider.CreateIcon(0, 361, 521, 16, 16),
            atlasProvider.CreateIcon(0, 381, 521, 16, 16),
            atlasProvider.CreateIcon(0, 401, 521, 16, 16),
            atlasProvider.CreateIcon(0, 421, 521, 16, 16),
            atlasProvider.CreateIcon(0, 441, 521, 16, 16),
            atlasProvider.CreateIcon(0, 461, 521, 16, 16),
            atlasProvider.CreateIcon(0, 481, 521, 16, 16),
            atlasProvider.CreateIcon(0, 501, 521, 16, 16),
            atlasProvider.CreateIcon(0, 521, 521, 16, 16),
            atlasProvider.CreateIcon(0, 541, 521, 16, 16),
            atlasProvider.CreateIcon(0, 561, 521, 16, 16),
            atlasProvider.CreateIcon(0, 581, 521, 16, 16),
            atlasProvider.CreateIcon(0, 601, 521, 16, 16),
            atlasProvider.CreateIcon(0, 621, 521, 16, 16),
            atlasProvider.CreateIcon(0, 641, 521, 16, 16),
            atlasProvider.CreateIcon(0, 661, 521, 16, 16),
            atlasProvider.CreateIcon(0, 681, 521, 16, 16),
            atlasProvider.CreateIcon(0, 701, 521, 16, 16),
            atlasProvider.CreateIcon(0, 721, 521, 16, 16),
            atlasProvider.CreateIcon(0, 741, 521, 16, 16),
            atlasProvider.CreateIcon(0, 761, 521, 16, 16),
            atlasProvider.CreateIcon(0, 781, 521, 16, 16),
            atlasProvider.CreateIcon(0, 801, 521, 16, 16),
            atlasProvider.CreateIcon(0, 821, 521, 16, 16),
            atlasProvider.CreateIcon(0, 841, 521, 16, 16),
            atlasProvider.CreateIcon(0, 861, 521, 16, 16),
            atlasProvider.CreateIcon(0, 881, 521, 16, 16),
            atlasProvider.CreateIcon(0, 901, 521, 16, 16),
            atlasProvider.CreateIcon(0, 921, 521, 16, 16),
            atlasProvider.CreateIcon(0, 941, 521, 16, 16),
            atlasProvider.CreateIcon(0, 961, 521, 16, 16),
            atlasProvider.CreateIcon(0, 981, 521, 16, 16),
            atlasProvider.CreateIcon(0, 1001, 521, 16, 16),
            atlasProvider.CreateIcon(0, 1, 541, 16, 16),
            atlasProvider.CreateIcon(0, 21, 541, 16, 16),
            atlasProvider.CreateIcon(0, 41, 541, 16, 16),
            atlasProvider.CreateIcon(0, 61, 541, 16, 16),
            atlasProvider.CreateIcon(0, 81, 541, 16, 16),
            atlasProvider.CreateIcon(0, 101, 541, 16, 16),
            atlasProvider.CreateIcon(0, 121, 541, 16, 16),
            atlasProvider.CreateIcon(0, 141, 541, 16, 16),
            atlasProvider.CreateIcon(0, 161, 541, 16, 16),
            atlasProvider.CreateIcon(0, 181, 541, 16, 16),
            atlasProvider.CreateIcon(0, 201, 541, 16, 16),
            atlasProvider.CreateIcon(0, 221, 541, 16, 16),
            atlasProvider.CreateIcon(0, 241, 541, 16, 16),
            atlasProvider.CreateIcon(0, 261, 541, 16, 16),
            atlasProvider.CreateIcon(0, 281, 541, 16, 16),
            atlasProvider.CreateIcon(0, 301, 541, 16, 16),
            atlasProvider.CreateIcon(0, 321, 541, 16, 16),
            atlasProvider.CreateIcon(0, 341, 541, 16, 16),
            atlasProvider.CreateIcon(0, 361, 541, 16, 16),
            atlasProvider.CreateIcon(0, 381, 541, 16, 16),
            atlasProvider.CreateIcon(0, 401, 541, 16, 16),
            atlasProvider.CreateIcon(0, 421, 541, 16, 16),
            atlasProvider.CreateIcon(0, 441, 541, 16, 16),
            atlasProvider.CreateIcon(0, 461, 541, 16, 16),
            atlasProvider.CreateIcon(0, 481, 541, 16, 16),
            atlasProvider.CreateIcon(0, 501, 541, 16, 16),
            atlasProvider.CreateIcon(0, 521, 541, 16, 16),
            atlasProvider.CreateIcon(0, 541, 541, 16, 16),
            atlasProvider.CreateIcon(0, 561, 541, 16, 16),
            atlasProvider.CreateIcon(0, 581, 541, 16, 16),
            atlasProvider.CreateIcon(0, 601, 541, 16, 16),
            atlasProvider.CreateIcon(0, 621, 541, 16, 16),
            atlasProvider.CreateIcon(0, 641, 541, 16, 16),
            atlasProvider.CreateIcon(0, 661, 541, 16, 16),
            atlasProvider.CreateIcon(0, 681, 541, 16, 16),
            atlasProvider.CreateIcon(0, 701, 541, 16, 16),
            atlasProvider.CreateIcon(0, 721, 541, 16, 16),
            atlasProvider.CreateIcon(0, 741, 541, 16, 16),
            atlasProvider.CreateIcon(0, 761, 541, 16, 16),
            atlasProvider.CreateIcon(0, 781, 541, 16, 16),
            atlasProvider.CreateIcon(0, 801, 541, 16, 16),
            atlasProvider.CreateIcon(0, 821, 541, 16, 16),
            atlasProvider.CreateIcon(0, 841, 541, 16, 16),
            atlasProvider.CreateIcon(0, 861, 541, 16, 16),
            atlasProvider.CreateIcon(0, 881, 541, 16, 16),
            atlasProvider.CreateIcon(0, 901, 541, 16, 16),
            atlasProvider.CreateIcon(0, 921, 541, 16, 16),
            atlasProvider.CreateIcon(0, 941, 541, 16, 16),
            atlasProvider.CreateIcon(0, 961, 541, 16, 16),
            atlasProvider.CreateIcon(0, 981, 541, 16, 16),
            atlasProvider.CreateIcon(0, 1001, 541, 16, 16),
            atlasProvider.CreateIcon(0, 1, 561, 16, 16),
            atlasProvider.CreateIcon(0, 21, 561, 16, 16),
            atlasProvider.CreateIcon(0, 41, 561, 16, 16),
            atlasProvider.CreateIcon(0, 61, 561, 16, 16),
            atlasProvider.CreateIcon(0, 81, 561, 16, 16),
            atlasProvider.CreateIcon(0, 101, 561, 16, 16),
            atlasProvider.CreateIcon(0, 121, 561, 16, 16),
            atlasProvider.CreateIcon(0, 141, 561, 16, 16),
            atlasProvider.CreateIcon(0, 161, 561, 16, 16),
            atlasProvider.CreateIcon(0, 181, 561, 16, 16),
            atlasProvider.CreateIcon(0, 201, 561, 16, 16),
            atlasProvider.CreateIcon(0, 221, 561, 16, 16),
            atlasProvider.CreateIcon(0, 241, 561, 16, 16),
            atlasProvider.CreateIcon(0, 261, 561, 16, 16),
            atlasProvider.CreateIcon(0, 281, 561, 16, 16),
            atlasProvider.CreateIcon(0, 301, 561, 16, 16),
            atlasProvider.CreateIcon(0, 321, 561, 16, 16),
            atlasProvider.CreateIcon(0, 341, 561, 16, 16),
            atlasProvider.CreateIcon(0, 361, 561, 16, 16),
            atlasProvider.CreateIcon(0, 381, 561, 16, 16),
            atlasProvider.CreateIcon(0, 401, 561, 16, 16),
            atlasProvider.CreateIcon(0, 421, 561, 16, 16),
            atlasProvider.CreateIcon(0, 441, 561, 16, 16),
            atlasProvider.CreateIcon(0, 461, 561, 16, 16),
            atlasProvider.CreateIcon(0, 481, 561, 16, 16),
            atlasProvider.CreateIcon(0, 501, 561, 16, 16),
            atlasProvider.CreateIcon(0, 521, 561, 16, 16),
            atlasProvider.CreateIcon(0, 541, 561, 16, 16),
            atlasProvider.CreateIcon(0, 561, 561, 16, 16),
            atlasProvider.CreateIcon(0, 581, 561, 16, 16),
            atlasProvider.CreateIcon(0, 601, 561, 16, 16),
            atlasProvider.CreateIcon(0, 621, 561, 16, 16),
            atlasProvider.CreateIcon(0, 641, 561, 16, 16),
            atlasProvider.CreateIcon(0, 661, 561, 16, 16),
            atlasProvider.CreateIcon(0, 681, 561, 16, 16),
            atlasProvider.CreateIcon(0, 701, 561, 16, 16),
            atlasProvider.CreateIcon(0, 721, 561, 16, 16),
            atlasProvider.CreateIcon(0, 741, 561, 16, 16),
            atlasProvider.CreateIcon(0, 761, 561, 16, 16),
            atlasProvider.CreateIcon(0, 781, 561, 16, 16),
            atlasProvider.CreateIcon(0, 801, 561, 16, 16),
            atlasProvider.CreateIcon(0, 821, 561, 16, 16),
            atlasProvider.CreateIcon(0, 841, 561, 16, 16),
            atlasProvider.CreateIcon(0, 861, 561, 16, 16),
            atlasProvider.CreateIcon(0, 881, 561, 16, 16),
            atlasProvider.CreateIcon(0, 901, 561, 16, 16),
            atlasProvider.CreateIcon(0, 921, 561, 16, 16),
            atlasProvider.CreateIcon(0, 941, 561, 16, 16),
        ];
    }

    public static class Alchemy
    {
        public static IconDefinition AlembicCraftingBrewingStationEmpty => IconDefinitions.GetIcon(0);
        public static IconDefinition AlembicCraftingBrewingStationFull => IconDefinitions.GetIcon(1);
        public static IconDefinition Antimony => IconDefinitions.GetIcon(2);
        public static IconDefinition Arsenic => IconDefinitions.GetIcon(3);
        public static IconDefinition BrimstoneBlackSulfurLeviathanCross => IconDefinitions.GetIcon(4);
        public static IconDefinition CancelDecline => IconDefinitions.GetIcon(5);
        public static IconDefinition CopperVenusFemaleGender => IconDefinitions.GetIcon(6);
        public static IconDefinition Creation => IconDefinitions.GetIcon(7);
        public static IconDefinition DeathOmega => IconDefinitions.GetIcon(8);
        public static IconDefinition ElementAir => IconDefinitions.GetIcon(9);
        public static IconDefinition ElementEarth => IconDefinitions.GetIcon(10);
        public static IconDefinition ElementFire => IconDefinitions.GetIcon(11);
        public static IconDefinition ElementWater => IconDefinitions.GetIcon(12);
        public static IconDefinition GoldSolSun => IconDefinitions.GetIcon(13);
        public static IconDefinition Infinity => IconDefinitions.GetIcon(14);
        public static IconDefinition IronMarsMaleGender => IconDefinitions.GetIcon(15);
        public static IconDefinition LeadSaturn => IconDefinitions.GetIcon(16);
        public static IconDefinition Life => IconDefinitions.GetIcon(17);
        public static IconDefinition MercuryMind => IconDefinitions.GetIcon(18);
        public static IconDefinition Nitre => IconDefinitions.GetIcon(19);
        public static IconDefinition PotionVialBottleCloverLuckButterflyFairyEmpty => IconDefinitions.GetIcon(20);
        public static IconDefinition PotionVialBottleCloverLuckButterflyFairyFull => IconDefinitions.GetIcon(21);
        public static IconDefinition PotionVialBottleEmpty => IconDefinitions.GetIcon(22);
        public static IconDefinition PotionVialBottleFull => IconDefinitions.GetIcon(23);
        public static IconDefinition PotionVialBottleHeartHealthLifeEmpty => IconDefinitions.GetIcon(24);
        public static IconDefinition PotionVialBottleHeartHealthLifeFull => IconDefinitions.GetIcon(25);
        public static IconDefinition PotionVialBottleHugeCubeSquareEmpty => IconDefinitions.GetIcon(26);
        public static IconDefinition PotionVialBottleHugeCubeSquareFull => IconDefinitions.GetIcon(27);
        public static IconDefinition PotionVialBottleLargeRoundEmpty => IconDefinitions.GetIcon(28);
        public static IconDefinition PotionVialBottleLargeRoundFull => IconDefinitions.GetIcon(29);
        public static IconDefinition PotionVialBottleLightningBoltZapSpeedEmpty => IconDefinitions.GetIcon(30);
        public static IconDefinition PotionVialBottleLightningBoltZapSpeedFull => IconDefinitions.GetIcon(31);
        public static IconDefinition PotionVialBottleMediumTriangleEmpty => IconDefinitions.GetIcon(32);
        public static IconDefinition PotionVialBottleMediumTriangleFull => IconDefinitions.GetIcon(33);
        public static IconDefinition PotionVialBottleSmallEmpty => IconDefinitions.GetIcon(34);
        public static IconDefinition PotionVialBottleSmallFull => IconDefinitions.GetIcon(35);
        public static IconDefinition PotionVialBottleStarManaEmpty => IconDefinitions.GetIcon(36);
        public static IconDefinition PotionVialBottleStarManaFull => IconDefinitions.GetIcon(37);
        public static IconDefinition PotionVialBottleTriangleEmpty => IconDefinitions.GetIcon(38);
        public static IconDefinition PotionVialBottleTriangleFull => IconDefinitions.GetIcon(39);
        public static IconDefinition SaltBody => IconDefinitions.GetIcon(40);
        public static IconDefinition SilverLunaMoon => IconDefinitions.GetIcon(41);
        public static IconDefinition SulphurSulfurSoul => IconDefinitions.GetIcon(42);
        public static IconDefinition TinJupiter => IconDefinitions.GetIcon(43);
        public static IconDefinition ZodiacAquarius => IconDefinitions.GetIcon(44);
        public static IconDefinition ZodiacAries => IconDefinitions.GetIcon(45);
        public static IconDefinition ZodiacCancer => IconDefinitions.GetIcon(46);
        public static IconDefinition ZodiacCapricornus => IconDefinitions.GetIcon(47);
        public static IconDefinition ZodiacGemini => IconDefinitions.GetIcon(48);
        public static IconDefinition ZodiacLeo => IconDefinitions.GetIcon(49);
        public static IconDefinition ZodiacLibra => IconDefinitions.GetIcon(50);
        public static IconDefinition ZodiacPisces => IconDefinitions.GetIcon(51);
        public static IconDefinition ZodiacSagittarius => IconDefinitions.GetIcon(52);
        public static IconDefinition ZodiacScorpius => IconDefinitions.GetIcon(53);
        public static IconDefinition ZodiacTaurus => IconDefinitions.GetIcon(54);
        public static IconDefinition ZodiacVirgo => IconDefinitions.GetIcon(55);
    }

    public static class Arrows
    {
        public static IconDefinition DoubleDiagonalNortheastSouthwest => IconDefinitions.GetIcon(56);
        public static IconDefinition DoubleDiagonalNorthwestSoutheast => IconDefinitions.GetIcon(57);
        public static IconDefinition DoubleHorizontalLeftRight => IconDefinitions.GetIcon(58);
        public static IconDefinition DoubleVerticalUpDown => IconDefinitions.GetIcon(59);
        public static IconDefinition DownLeftSouthwest => IconDefinitions.GetIcon(60);
        public static IconDefinition DownRightSoutheast => IconDefinitions.GetIcon(61);
        public static IconDefinition DownSouth => IconDefinitions.GetIcon(62);
        public static IconDefinition GoBackReturnPrevious => IconDefinitions.GetIcon(63);
        public static IconDefinition LeftWest => IconDefinitions.GetIcon(64);
        public static IconDefinition MediaControlsFastForward => IconDefinitions.GetIcon(65);
        public static IconDefinition MediaControlsLeftPrevious => IconDefinitions.GetIcon(66);
        public static IconDefinition MediaControlsLoopReloadRefresh => IconDefinitions.GetIcon(67);
        public static IconDefinition MediaControlsNext => IconDefinitions.GetIcon(68);
        public static IconDefinition MediaControlsPause => IconDefinitions.GetIcon(69);
        public static IconDefinition MediaControlsPauseCircled => IconDefinitions.GetIcon(70);
        public static IconDefinition MediaControlsPlayCircled => IconDefinitions.GetIcon(71);
        public static IconDefinition MediaControlsPlayTriangle => IconDefinitions.GetIcon(72);
        public static IconDefinition MediaControlsPrevious => IconDefinitions.GetIcon(73);
        public static IconDefinition MediaControlsRecord => IconDefinitions.GetIcon(74);
        public static IconDefinition MediaControlsRewind => IconDefinitions.GetIcon(75);
        public static IconDefinition MediaControlsRightNext => IconDefinitions.GetIcon(76);
        public static IconDefinition MediaControlsStop => IconDefinitions.GetIcon(77);
        public static IconDefinition MediaControlsSwapShuffle => IconDefinitions.GetIcon(78);
        public static IconDefinition MediaControlsUploadUp => IconDefinitions.GetIcon(79);
        public static IconDefinition MovementCursorDragDiagonal => IconDefinitions.GetIcon(80);
        public static IconDefinition MovementCursorDragOrthogonal => IconDefinitions.GetIcon(81);
        public static IconDefinition PointerDownLeftSouthwest => IconDefinitions.GetIcon(82);
        public static IconDefinition PointerDownRightSoutheast => IconDefinitions.GetIcon(83);
        public static IconDefinition PointerDownSouth => IconDefinitions.GetIcon(84);
        public static IconDefinition PointerLeftWest => IconDefinitions.GetIcon(85);
        public static IconDefinition PointerRightEast => IconDefinitions.GetIcon(86);
        public static IconDefinition PointerUpLeftNorthwest => IconDefinitions.GetIcon(87);
        public static IconDefinition PointerUpNorth => IconDefinitions.GetIcon(88);
        public static IconDefinition PointerUpRightNortheast => IconDefinitions.GetIcon(89);
        public static IconDefinition PowerButtonSwitchTurnOnOff => IconDefinitions.GetIcon(90);
        public static IconDefinition RecycleTriangleTrashGarbageRubbishReuse => IconDefinitions.GetIcon(91);
        public static IconDefinition ReloadRefreshRotateClockwise => IconDefinitions.GetIcon(92);
        public static IconDefinition ReloadRefreshRotateCounterclockwise => IconDefinitions.GetIcon(93);
        public static IconDefinition RightEast => IconDefinitions.GetIcon(94);
        public static IconDefinition RoundaboutRotationCircleReloadRefreshLoop => IconDefinitions.GetIcon(95);
        public static IconDefinition UpLeftNorthwest => IconDefinitions.GetIcon(96);
        public static IconDefinition UpNorth => IconDefinitions.GetIcon(97);
        public static IconDefinition UpRightNortheast => IconDefinitions.GetIcon(98);
    }

    public static class Boardgames
    {
        public static IconDefinition Card1One => IconDefinitions.GetIcon(99);
        public static IconDefinition Card10Ten => IconDefinitions.GetIcon(100);
        public static IconDefinition Card2Two => IconDefinitions.GetIcon(101);
        public static IconDefinition Card3Three => IconDefinitions.GetIcon(102);
        public static IconDefinition Card4Four => IconDefinitions.GetIcon(103);
        public static IconDefinition Card5Five => IconDefinitions.GetIcon(104);
        public static IconDefinition Card6Six => IconDefinitions.GetIcon(105);
        public static IconDefinition Card7Seven => IconDefinitions.GetIcon(106);
        public static IconDefinition Card8Eight => IconDefinitions.GetIcon(107);
        public static IconDefinition Card9Nine => IconDefinitions.GetIcon(108);
        public static IconDefinition CardAceA => IconDefinitions.GetIcon(109);
        public static IconDefinition CardAttackSword => IconDefinitions.GetIcon(110);
        public static IconDefinition CardBack => IconDefinitions.GetIcon(111);
        public static IconDefinition CardDefenseShield => IconDefinitions.GetIcon(112);
        public static IconDefinition CardDiscardArrow => IconDefinitions.GetIcon(113);
        public static IconDefinition CardDiscardXCross => IconDefinitions.GetIcon(114);
        public static IconDefinition CardDrawHand => IconDefinitions.GetIcon(115);
        public static IconDefinition CardDrawPlus => IconDefinitions.GetIcon(116);
        public static IconDefinition CardJJack => IconDefinitions.GetIcon(117);
        public static IconDefinition CardJokerFace => IconDefinitions.GetIcon(118);
        public static IconDefinition CardKKing => IconDefinitions.GetIcon(119);
        public static IconDefinition CardQQueen => IconDefinitions.GetIcon(120);
        public static IconDefinition CardStar => IconDefinitions.GetIcon(121);
        public static IconDefinition CardSuitClubs => IconDefinitions.GetIcon(122);
        public static IconDefinition CardSuitDiamonds => IconDefinitions.GetIcon(123);
        public static IconDefinition CardSuitHearts => IconDefinitions.GetIcon(124);
        public static IconDefinition CardSuitSpades => IconDefinitions.GetIcon(125);
        public static IconDefinition CardsDeckPile => IconDefinitions.GetIcon(126);
        public static IconDefinition ChessClockTimer => IconDefinitions.GetIcon(127);
        public static IconDefinition ChessPieceBishopBig => IconDefinitions.GetIcon(128);
        public static IconDefinition ChessPieceBishopSmall => IconDefinitions.GetIcon(129);
        public static IconDefinition ChessPieceKingBig => IconDefinitions.GetIcon(130);
        public static IconDefinition ChessPieceKingSmall => IconDefinitions.GetIcon(131);
        public static IconDefinition ChessPieceKnightBig => IconDefinitions.GetIcon(132);
        public static IconDefinition ChessPieceKnightSmall => IconDefinitions.GetIcon(133);
        public static IconDefinition ChessPiecePawn => IconDefinitions.GetIcon(134);
        public static IconDefinition ChessPieceQueenBig => IconDefinitions.GetIcon(135);
        public static IconDefinition ChessPieceQueenSmall => IconDefinitions.GetIcon(136);
        public static IconDefinition ChessPieceRookBig => IconDefinitions.GetIcon(137);
        public static IconDefinition ChessPieceRookSmall => IconDefinitions.GetIcon(138);
        public static IconDefinition ChipTokenCircle1One => IconDefinitions.GetIcon(139);
        public static IconDefinition ChipTokenCircle10Ten => IconDefinitions.GetIcon(140);
        public static IconDefinition ChipTokenCircle2Two => IconDefinitions.GetIcon(141);
        public static IconDefinition ChipTokenCircle3Three => IconDefinitions.GetIcon(142);
        public static IconDefinition ChipTokenCircle4Four => IconDefinitions.GetIcon(143);
        public static IconDefinition ChipTokenCircle5Five => IconDefinitions.GetIcon(144);
        public static IconDefinition ChipTokenCircle6Six => IconDefinitions.GetIcon(145);
        public static IconDefinition ChipTokenCircle7Seven => IconDefinitions.GetIcon(146);
        public static IconDefinition ChipTokenCircle8Eight => IconDefinitions.GetIcon(147);
        public static IconDefinition ChipTokenCircle9Nine => IconDefinitions.GetIcon(148);
        public static IconDefinition ChipTokenCoinCounter => IconDefinitions.GetIcon(149);
        public static IconDefinition D6DiceFace1One => IconDefinitions.GetIcon(150);
        public static IconDefinition D6DiceFace2Two => IconDefinitions.GetIcon(151);
        public static IconDefinition D6DiceFace3Three => IconDefinitions.GetIcon(152);
        public static IconDefinition D6DiceFace4Four => IconDefinitions.GetIcon(153);
        public static IconDefinition D6DiceFace5Five => IconDefinitions.GetIcon(154);
        public static IconDefinition D6DiceFace6Six => IconDefinitions.GetIcon(155);
        public static IconDefinition DiceCubeD6SixClean => IconDefinitions.GetIcon(156);
        public static IconDefinition DiceCubeD6SixNumber => IconDefinitions.GetIcon(157);
        public static IconDefinition DiceCubeD6SixPipsDots => IconDefinitions.GetIcon(158);
        public static IconDefinition DiceDecahedronD10TenClean => IconDefinitions.GetIcon(159);
        public static IconDefinition DiceDecahedronD10TenNumber => IconDefinitions.GetIcon(160);
        public static IconDefinition DiceDecahedronD10TenPercentile => IconDefinitions.GetIcon(161);
        public static IconDefinition DiceDecahedronD100HundredNumber => IconDefinitions.GetIcon(162);
        public static IconDefinition DiceDodecahedronD12TwelveClean => IconDefinitions.GetIcon(163);
        public static IconDefinition DiceDodecahedronD12TwelveNumber => IconDefinitions.GetIcon(164);
        public static IconDefinition DiceIcosahedronD20TwentyClean => IconDefinitions.GetIcon(165);
        public static IconDefinition DiceIcosahedronD20TwentyNumber => IconDefinitions.GetIcon(166);
        public static IconDefinition DiceOctahedronD8EightClean => IconDefinitions.GetIcon(167);
        public static IconDefinition DiceOctahedronD8EightNumber => IconDefinitions.GetIcon(168);
        public static IconDefinition DicePyramidD4FourClean => IconDefinitions.GetIcon(169);
        public static IconDefinition DicePyramidD4FourNumber => IconDefinitions.GetIcon(170);
        public static IconDefinition DicePyramidD4FourPipsDots => IconDefinitions.GetIcon(171);
        public static IconDefinition DominoPiece => IconDefinitions.GetIcon(172);
        public static IconDefinition MahjongPiece => IconDefinitions.GetIcon(173);
        public static IconDefinition MeepleBig => IconDefinitions.GetIcon(174);
        public static IconDefinition MeepleBig3D => IconDefinitions.GetIcon(175);
        public static IconDefinition MeeplePlayingPiecePawnFigure => IconDefinitions.GetIcon(176);
        public static IconDefinition MeepleSmall => IconDefinitions.GetIcon(177);
        public static IconDefinition MeepleSmall3D => IconDefinitions.GetIcon(178);
        public static IconDefinition PuzzlePiece1 => IconDefinitions.GetIcon(179);
        public static IconDefinition PuzzlePiece2 => IconDefinitions.GetIcon(180);
        public static IconDefinition PuzzlePiece3 => IconDefinitions.GetIcon(181);
        public static IconDefinition ScrabblePiece => IconDefinitions.GetIcon(182);
        public static IconDefinition SuitClubs => IconDefinitions.GetIcon(183);
        public static IconDefinition SuitDiamonds => IconDefinitions.GetIcon(184);
        public static IconDefinition SuitHearts => IconDefinitions.GetIcon(185);
        public static IconDefinition SuitSpades => IconDefinitions.GetIcon(186);
        public static IconDefinition TetrisPieceBlock => IconDefinitions.GetIcon(187);
        public static IconDefinition TetrisPieceTetrominoCube => IconDefinitions.GetIcon(188);
        public static IconDefinition TetrisPieceTetrominoI1 => IconDefinitions.GetIcon(189);
        public static IconDefinition TetrisPieceTetrominoI2 => IconDefinitions.GetIcon(190);
        public static IconDefinition TetrisPieceTetrominoJ1 => IconDefinitions.GetIcon(191);
        public static IconDefinition TetrisPieceTetrominoJ2 => IconDefinitions.GetIcon(192);
        public static IconDefinition TetrisPieceTetrominoJ3 => IconDefinitions.GetIcon(193);
        public static IconDefinition TetrisPieceTetrominoJ4 => IconDefinitions.GetIcon(194);
        public static IconDefinition TetrisPieceTetrominoL1 => IconDefinitions.GetIcon(195);
        public static IconDefinition TetrisPieceTetrominoL2 => IconDefinitions.GetIcon(196);
        public static IconDefinition TetrisPieceTetrominoL3 => IconDefinitions.GetIcon(197);
        public static IconDefinition TetrisPieceTetrominoL4 => IconDefinitions.GetIcon(198);
        public static IconDefinition TetrisPieceTetrominoS1 => IconDefinitions.GetIcon(199);
        public static IconDefinition TetrisPieceTetrominoS2 => IconDefinitions.GetIcon(200);
        public static IconDefinition TetrisPieceTetrominoT1 => IconDefinitions.GetIcon(201);
        public static IconDefinition TetrisPieceTetrominoT2 => IconDefinitions.GetIcon(202);
        public static IconDefinition TetrisPieceTetrominoT3 => IconDefinitions.GetIcon(203);
        public static IconDefinition TetrisPieceTetrominoT4 => IconDefinitions.GetIcon(204);
        public static IconDefinition TetrisPieceTetrominoZ1 => IconDefinitions.GetIcon(205);
        public static IconDefinition TetrisPieceTetrominoZ2 => IconDefinitions.GetIcon(206);
    }

    public static class Controller
    {
        public static IconDefinition ButtonA => IconDefinitions.GetIcon(207);
        public static IconDefinition ButtonASmall => IconDefinitions.GetIcon(208);
        public static IconDefinition ButtonB => IconDefinitions.GetIcon(209);
        public static IconDefinition ButtonBSmall => IconDefinitions.GetIcon(210);
        public static IconDefinition ButtonCircle => IconDefinitions.GetIcon(211);
        public static IconDefinition ButtonCross => IconDefinitions.GetIcon(212);
        public static IconDefinition ButtonSquare => IconDefinitions.GetIcon(213);
        public static IconDefinition ButtonTriangle => IconDefinitions.GetIcon(214);
        public static IconDefinition ButtonX => IconDefinitions.GetIcon(215);
        public static IconDefinition ButtonXSmall => IconDefinitions.GetIcon(216);
        public static IconDefinition ButtonY => IconDefinitions.GetIcon(217);
        public static IconDefinition ButtonYSmall => IconDefinitions.GetIcon(218);
        public static IconDefinition ButtonsBackPreviousMenu => IconDefinitions.GetIcon(219);
        public static IconDefinition ButtonsLeftShoulderL1 => IconDefinitions.GetIcon(220);
        public static IconDefinition ButtonsLeftShoulderLB => IconDefinitions.GetIcon(221);
        public static IconDefinition ButtonsLeftTriggerL2 => IconDefinitions.GetIcon(222);
        public static IconDefinition ButtonsLeftTriggerLT => IconDefinitions.GetIcon(223);
        public static IconDefinition ButtonsMenuOptionsSettings => IconDefinitions.GetIcon(224);
        public static IconDefinition ButtonsMenuPauseSelect => IconDefinitions.GetIcon(225);
        public static IconDefinition ButtonsRightShoulderR1 => IconDefinitions.GetIcon(226);
        public static IconDefinition ButtonsRightShoulderRB => IconDefinitions.GetIcon(227);
        public static IconDefinition ButtonsRightTriggerR2 => IconDefinitions.GetIcon(228);
        public static IconDefinition ButtonsRightTriggerRT => IconDefinitions.GetIcon(229);
        public static IconDefinition ButtonsStartNextPlay => IconDefinitions.GetIcon(230);
        public static IconDefinition ButtonsViewWindowCast => IconDefinitions.GetIcon(231);
        public static IconDefinition DpadArrows1 => IconDefinitions.GetIcon(232);
        public static IconDefinition DpadArrows1Down => IconDefinitions.GetIcon(233);
        public static IconDefinition DpadArrows1Left => IconDefinitions.GetIcon(234);
        public static IconDefinition DpadArrows1Right => IconDefinitions.GetIcon(235);
        public static IconDefinition DpadArrows1Up => IconDefinitions.GetIcon(236);
        public static IconDefinition DpadArrows2 => IconDefinitions.GetIcon(237);
        public static IconDefinition DpadArrows2Down => IconDefinitions.GetIcon(238);
        public static IconDefinition DpadArrows2Left => IconDefinitions.GetIcon(239);
        public static IconDefinition DpadArrows2Right => IconDefinitions.GetIcon(240);
        public static IconDefinition DpadArrows2Up => IconDefinitions.GetIcon(241);
        public static IconDefinition DpadArrows3 => IconDefinitions.GetIcon(242);
        public static IconDefinition DpadArrows3Down => IconDefinitions.GetIcon(243);
        public static IconDefinition DpadArrows3Left => IconDefinitions.GetIcon(244);
        public static IconDefinition DpadArrows3Right => IconDefinitions.GetIcon(245);
        public static IconDefinition DpadArrows3Up => IconDefinitions.GetIcon(246);
        public static IconDefinition FaceButtonsBlank => IconDefinitions.GetIcon(247);
        public static IconDefinition FaceButtonsBlankDown => IconDefinitions.GetIcon(248);
        public static IconDefinition FaceButtonsBlankLeft => IconDefinitions.GetIcon(249);
        public static IconDefinition FaceButtonsBlankRight => IconDefinitions.GetIcon(250);
        public static IconDefinition FaceButtonsBlankUp => IconDefinitions.GetIcon(251);
        public static IconDefinition FaceButtonsNintendo => IconDefinitions.GetIcon(252);
        public static IconDefinition FaceButtonsNintendoA => IconDefinitions.GetIcon(253);
        public static IconDefinition FaceButtonsNintendoB => IconDefinitions.GetIcon(254);
        public static IconDefinition FaceButtonsNintendoX => IconDefinitions.GetIcon(255);
        public static IconDefinition FaceButtonsNintendoY => IconDefinitions.GetIcon(256);
        public static IconDefinition FaceButtonsNumbers => IconDefinitions.GetIcon(257);
        public static IconDefinition FaceButtonsNumbers1 => IconDefinitions.GetIcon(258);
        public static IconDefinition FaceButtonsNumbers2 => IconDefinitions.GetIcon(259);
        public static IconDefinition FaceButtonsNumbers3 => IconDefinitions.GetIcon(260);
        public static IconDefinition FaceButtonsNumbers4 => IconDefinitions.GetIcon(261);
        public static IconDefinition FaceButtonsPlaystation => IconDefinitions.GetIcon(262);
        public static IconDefinition FaceButtonsPlaystationCircle => IconDefinitions.GetIcon(263);
        public static IconDefinition FaceButtonsPlaystationCross => IconDefinitions.GetIcon(264);
        public static IconDefinition FaceButtonsPlaystationSquare => IconDefinitions.GetIcon(265);
        public static IconDefinition FaceButtonsPlaystationTriangle => IconDefinitions.GetIcon(266);
        public static IconDefinition FaceButtonsXbox => IconDefinitions.GetIcon(267);
        public static IconDefinition FaceButtonsXboxA => IconDefinitions.GetIcon(268);
        public static IconDefinition FaceButtonsXboxB => IconDefinitions.GetIcon(269);
        public static IconDefinition FaceButtonsXboxX => IconDefinitions.GetIcon(270);
        public static IconDefinition FaceButtonsXboxY => IconDefinitions.GetIcon(271);
        public static IconDefinition Gamepad => IconDefinitions.GetIcon(272);
        public static IconDefinition GamepadHapticsVibration => IconDefinitions.GetIcon(273);
        public static IconDefinition JoyconsNintendoSwitch => IconDefinitions.GetIcon(274);
        public static IconDefinition Joystick1 => IconDefinitions.GetIcon(275);
        public static IconDefinition Joystick2 => IconDefinitions.GetIcon(276);
        public static IconDefinition Stick2Center => IconDefinitions.GetIcon(277);
        public static IconDefinition Stick2Down => IconDefinitions.GetIcon(278);
        public static IconDefinition Stick2Left => IconDefinitions.GetIcon(279);
        public static IconDefinition Stick2Right => IconDefinitions.GetIcon(280);
        public static IconDefinition Stick2Up => IconDefinitions.GetIcon(281);
        public static IconDefinition StickCenter => IconDefinitions.GetIcon(282);
        public static IconDefinition StickDown => IconDefinitions.GetIcon(283);
        public static IconDefinition StickLCenter => IconDefinitions.GetIcon(284);
        public static IconDefinition StickLDown => IconDefinitions.GetIcon(285);
        public static IconDefinition StickLLeft => IconDefinitions.GetIcon(286);
        public static IconDefinition StickLRight => IconDefinitions.GetIcon(287);
        public static IconDefinition StickLUp => IconDefinitions.GetIcon(288);
        public static IconDefinition StickLeft => IconDefinitions.GetIcon(289);
        public static IconDefinition StickRCenter => IconDefinitions.GetIcon(290);
        public static IconDefinition StickRDown => IconDefinitions.GetIcon(291);
        public static IconDefinition StickRLeft => IconDefinitions.GetIcon(292);
        public static IconDefinition StickRRight => IconDefinitions.GetIcon(293);
        public static IconDefinition StickRUp => IconDefinitions.GetIcon(294);
        public static IconDefinition StickRight => IconDefinitions.GetIcon(295);
        public static IconDefinition StickUp => IconDefinitions.GetIcon(296);
    }

    public static class Cosmetics
    {
        public static IconDefinition BathShower1 => IconDefinitions.GetIcon(297);
        public static IconDefinition BathShower2 => IconDefinitions.GetIcon(298);
        public static IconDefinition BathtubBubblesFoam => IconDefinitions.GetIcon(299);
        public static IconDefinition CremeCream => IconDefinitions.GetIcon(300);
        public static IconDefinition HairBrush1 => IconDefinitions.GetIcon(301);
        public static IconDefinition HairBrush2 => IconDefinitions.GetIcon(302);
        public static IconDefinition HandMirror1 => IconDefinitions.GetIcon(303);
        public static IconDefinition HandMirror2 => IconDefinitions.GetIcon(304);
        public static IconDefinition LipsLipstickKissHeart => IconDefinitions.GetIcon(305);
        public static IconDefinition LipsLipstickMouth => IconDefinitions.GetIcon(306);
        public static IconDefinition LipsMouthVampireFangs => IconDefinitions.GetIcon(307);
        public static IconDefinition Lipstick => IconDefinitions.GetIcon(308);
        public static IconDefinition MakeupBrush => IconDefinitions.GetIcon(309);
        public static IconDefinition Mascara => IconDefinitions.GetIcon(310);
        public static IconDefinition NailPolishBottle => IconDefinitions.GetIcon(311);
        public static IconDefinition PerfumeBottleAromaSmell1 => IconDefinitions.GetIcon(312);
        public static IconDefinition PerfumeBottleAromaSmell2 => IconDefinitions.GetIcon(313);
        public static IconDefinition PerfumeBottleAromaSmellCologne => IconDefinitions.GetIcon(314);
        public static IconDefinition PowderMirror => IconDefinitions.GetIcon(315);
        public static IconDefinition ShavingRazorBladeShave => IconDefinitions.GetIcon(316);
        public static IconDefinition SoapBar => IconDefinitions.GetIcon(317);
        public static IconDefinition SoapBarBubblesFoam => IconDefinitions.GetIcon(318);
        public static IconDefinition SoapLiquidCremeCream => IconDefinitions.GetIcon(319);
        public static IconDefinition ToiletBowlShitter => IconDefinitions.GetIcon(320);
        public static IconDefinition ToiletBowlShitterPooper => IconDefinitions.GetIcon(321);
        public static IconDefinition ToiletPaper => IconDefinitions.GetIcon(322);
        public static IconDefinition ToolCombHairdresserHaircut => IconDefinitions.GetIcon(323);
        public static IconDefinition ToolPlunger1 => IconDefinitions.GetIcon(324);
        public static IconDefinition ToolPlunger2 => IconDefinitions.GetIcon(325);
        public static IconDefinition ToolScissorsHairdresserHaircut => IconDefinitions.GetIcon(326);
        public static IconDefinition Toothbrush => IconDefinitions.GetIcon(327);
        public static IconDefinition ToothpasteTube => IconDefinitions.GetIcon(328);
        public static IconDefinition Tube => IconDefinitions.GetIcon(329);
        public static IconDefinition TubeToothpaste => IconDefinitions.GetIcon(330);
    }

    public static class Emoji
    {
        public static IconDefinition FaceAngelHalo => IconDefinitions.GetIcon(331);
        public static IconDefinition FaceAngryAnger => IconDefinitions.GetIcon(332);
        public static IconDefinition FaceDemonDevilHorns => IconDefinitions.GetIcon(333);
        public static IconDefinition FaceEvilLaughGloating => IconDefinitions.GetIcon(334);
        public static IconDefinition FaceGrinning => IconDefinitions.GetIcon(335);
        public static IconDefinition FaceHappy => IconDefinitions.GetIcon(336);
        public static IconDefinition FaceLaughingJoy => IconDefinitions.GetIcon(337);
        public static IconDefinition FaceNeutral => IconDefinitions.GetIcon(338);
        public static IconDefinition FaceSad => IconDefinitions.GetIcon(339);
        public static IconDefinition FaceSadFrown => IconDefinitions.GetIcon(340);
        public static IconDefinition FaceSleepingTired => IconDefinitions.GetIcon(341);
        public static IconDefinition FaceSmilingSmiley => IconDefinitions.GetIcon(342);
        public static IconDefinition FaceSurprisedShocked => IconDefinitions.GetIcon(343);
        public static IconDefinition FaceTongueOut => IconDefinitions.GetIcon(344);
        public static IconDefinition FaceUnhappyGrossedOut => IconDefinitions.GetIcon(345);
        public static IconDefinition HandFistCursorPanGrabClosed => IconDefinitions.GetIcon(346);
        public static IconDefinition HandMiddleFinger => IconDefinitions.GetIcon(347);
        public static IconDefinition HandPointerCursorLinkIndexFinger => IconDefinitions.GetIcon(348);
        public static IconDefinition HandRocknrollDevilHorns => IconDefinitions.GetIcon(349);
        public static IconDefinition HandThumbsDown => IconDefinitions.GetIcon(350);
        public static IconDefinition HandThumbsUp => IconDefinitions.GetIcon(351);
        public static IconDefinition HandWaveCursorPanOpen => IconDefinitions.GetIcon(352);
        public static IconDefinition HandsHighFiveClapPrayer => IconDefinitions.GetIcon(353);
        public static IconDefinition PoopShiteDoodooPoopooBrownMousseCreamCreme => IconDefinitions.GetIcon(354);
    }

    public static class Food
    {
        public static IconDefinition AlcoholDrinkBeerMugTavern => IconDefinitions.GetIcon(355);
        public static IconDefinition AlcoholDrinkCocktailStrawJuice => IconDefinitions.GetIcon(356);
        public static IconDefinition AlcoholDrinkMartiniCocktail => IconDefinitions.GetIcon(357);
        public static IconDefinition AlcoholDrinkMartiniCocktailOlive => IconDefinitions.GetIcon(358);
        public static IconDefinition AlcoholDrinkWineGlass => IconDefinitions.GetIcon(359);
        public static IconDefinition BabyBottleFeederPacifier => IconDefinitions.GetIcon(360);
        public static IconDefinition BabyPacifierEasy => IconDefinitions.GetIcon(361);
        public static IconDefinition BowlSoup => IconDefinitions.GetIcon(362);
        public static IconDefinition BreadLoaf => IconDefinitions.GetIcon(363);
        public static IconDefinition Candy => IconDefinitions.GetIcon(364);
        public static IconDefinition CandyLollipop => IconDefinitions.GetIcon(365);
        public static IconDefinition CannedPreservedPickled => IconDefinitions.GetIcon(366);
        public static IconDefinition Cheese => IconDefinitions.GetIcon(367);
        public static IconDefinition CoffeeCafeTea => IconDefinitions.GetIcon(368);
        public static IconDefinition CookieBiscuit => IconDefinitions.GetIcon(369);
        public static IconDefinition CookingHeatGloveOvenMitten => IconDefinitions.GetIcon(370);
        public static IconDefinition CookingPotCauldron => IconDefinitions.GetIcon(371);
        public static IconDefinition DonutDoughnutPastry => IconDefinitions.GetIcon(372);
        public static IconDefinition DrinkGlassJuiceCocktail => IconDefinitions.GetIcon(373);
        public static IconDefinition DrinkGlassWaterJuice => IconDefinitions.GetIcon(374);
        public static IconDefinition FishBonesTrash => IconDefinitions.GetIcon(375);
        public static IconDefinition FlourBag => IconDefinitions.GetIcon(376);
        public static IconDefinition FruitApple => IconDefinitions.GetIcon(377);
        public static IconDefinition GrainCropPlant => IconDefinitions.GetIcon(378);
        public static IconDefinition Hamburger => IconDefinitions.GetIcon(379);
        public static IconDefinition Hotdog => IconDefinitions.GetIcon(380);
        public static IconDefinition MeatChickenLegDrumstick => IconDefinitions.GetIcon(381);
        public static IconDefinition Mushroom => IconDefinitions.GetIcon(382);
        public static IconDefinition PepperGrinder => IconDefinitions.GetIcon(383);
        public static IconDefinition Pizza => IconDefinitions.GetIcon(384);
        public static IconDefinition RestaurantEatingUtensilsChopsticks => IconDefinitions.GetIcon(385);
        public static IconDefinition RestaurantEatingUtensilsCookingForkKnife => IconDefinitions.GetIcon(386);
        public static IconDefinition RestaurantEatingUtensilsFork => IconDefinitions.GetIcon(387);
        public static IconDefinition RestaurantEatingUtensilsForkKnife => IconDefinitions.GetIcon(388);
        public static IconDefinition RestaurantEatingUtensilsKnife => IconDefinitions.GetIcon(389);
        public static IconDefinition RestaurantEatingUtensilsPlateForkKnife => IconDefinitions.GetIcon(390);
        public static IconDefinition RestaurantEatingUtensilsSpoon => IconDefinitions.GetIcon(391);
        public static IconDefinition SaltShaker => IconDefinitions.GetIcon(392);
        public static IconDefinition SodaCanFizzyDrink1 => IconDefinitions.GetIcon(393);
        public static IconDefinition SodaCanFizzyDrink2 => IconDefinitions.GetIcon(394);
        public static IconDefinition SushiMakiRoll => IconDefinitions.GetIcon(395);
        public static IconDefinition SushiRiceball => IconDefinitions.GetIcon(396);
        public static IconDefinition SushiTakoTamakoNigiri => IconDefinitions.GetIcon(397);
    }

    public static class Hats
    {
        public static IconDefinition AstronautHelmSpaceSuit => IconDefinitions.GetIcon(398);
        public static IconDefinition BalloonParty => IconDefinitions.GetIcon(399);
        public static IconDefinition BaseballCap1 => IconDefinitions.GetIcon(400);
        public static IconDefinition BaseballCap2 => IconDefinitions.GetIcon(401);
        public static IconDefinition Bow => IconDefinitions.GetIcon(402);
        public static IconDefinition BowRibbon => IconDefinitions.GetIcon(403);
        public static IconDefinition BowTie => IconDefinitions.GetIcon(404);
        public static IconDefinition Bowler => IconDefinitions.GetIcon(405);
        public static IconDefinition ChefCookingKitchen => IconDefinitions.GetIcon(406);
        public static IconDefinition CostumeBowTie => IconDefinitions.GetIcon(407);
        public static IconDefinition Cowboy => IconDefinitions.GetIcon(408);
        public static IconDefinition CrownKingMonarchRulerEmperor => IconDefinitions.GetIcon(409);
        public static IconDefinition CrownQueenTiara => IconDefinitions.GetIcon(410);
        public static IconDefinition DetectiveSherlockHolmesDeerstalker => IconDefinitions.GetIcon(411);
        public static IconDefinition DominoMaskIncognitoPrivatePrivacy => IconDefinitions.GetIcon(412);
        public static IconDefinition Fedora => IconDefinitions.GetIcon(413);
        public static IconDefinition GasMaskCommando => IconDefinitions.GetIcon(414);
        public static IconDefinition GlassesIncognitoSpyHackerHidden => IconDefinitions.GetIcon(415);
        public static IconDefinition GlassesSpectacles => IconDefinitions.GetIcon(416);
        public static IconDefinition HoodCloakCapeRogue => IconDefinitions.GetIcon(417);
        public static IconDefinition KnightHelmetArmor => IconDefinitions.GetIcon(418);
        public static IconDefinition KnightHelmetArmorMedieval => IconDefinitions.GetIcon(419);
        public static IconDefinition MasksHappySadTheatherStageScene => IconDefinitions.GetIcon(420);
        public static IconDefinition MedicalMaskDoctor => IconDefinitions.GetIcon(421);
        public static IconDefinition MinerMiningHelmetSafety => IconDefinitions.GetIcon(422);
        public static IconDefinition MonocleClassySir => IconDefinitions.GetIcon(423);
        public static IconDefinition MustacheSirDisguise => IconDefinitions.GetIcon(424);
        public static IconDefinition NoseDisguiseFakeMustache => IconDefinitions.GetIcon(425);
        public static IconDefinition NoseSmellScent => IconDefinitions.GetIcon(426);
        public static IconDefinition PartyPrincessCone => IconDefinitions.GetIcon(427);
        public static IconDefinition PlagueDoctorMask => IconDefinitions.GetIcon(428);
        public static IconDefinition PolicemanStar => IconDefinitions.GetIcon(429);
        public static IconDefinition RangerSheriff => IconDefinitions.GetIcon(430);
        public static IconDefinition Ribbon => IconDefinitions.GetIcon(431);
        public static IconDefinition SailorNavalSeaman => IconDefinitions.GetIcon(432);
        public static IconDefinition SoldierHelm => IconDefinitions.GetIcon(433);
        public static IconDefinition StudentGraduateSchoolUniversity => IconDefinitions.GetIcon(434);
        public static IconDefinition SummerLadyStraw => IconDefinitions.GetIcon(435);
        public static IconDefinition SummerLadyStrawBowRibbon => IconDefinitions.GetIcon(436);
        public static IconDefinition Sunglasses => IconDefinitions.GetIcon(437);
        public static IconDefinition Tie => IconDefinitions.GetIcon(438);
        public static IconDefinition TopCylinderMagician => IconDefinitions.GetIcon(439);
        public static IconDefinition TricornePirateCaptain => IconDefinitions.GetIcon(440);
        public static IconDefinition TurbanDesertArabic => IconDefinitions.GetIcon(441);
        public static IconDefinition VikingHelmetArmor => IconDefinitions.GetIcon(442);
        public static IconDefinition Winter => IconDefinitions.GetIcon(443);
        public static IconDefinition WizardMageMagicianSorcerer => IconDefinitions.GetIcon(444);
        public static IconDefinition WizardMageMagicianSorcererCone => IconDefinitions.GetIcon(445);
    }

    public static class MapMarkers
    {
        public static IconDefinition BannerHeraldry => IconDefinitions.GetIcon(446);
        public static IconDefinition BannerHeraldryHanging => IconDefinitions.GetIcon(447);
        public static IconDefinition BeachUmbrellaSeaside => IconDefinitions.GetIcon(448);
        public static IconDefinition BuildingBankGreekTemple => IconDefinitions.GetIcon(449);
        public static IconDefinition BuildingCastleFortressCity => IconDefinitions.GetIcon(450);
        public static IconDefinition BuildingCastleFortressCityRoof => IconDefinitions.GetIcon(451);
        public static IconDefinition BuildingChurchFaithTemple => IconDefinitions.GetIcon(452);
        public static IconDefinition BuildingCircusTent => IconDefinitions.GetIcon(453);
        public static IconDefinition BuildingFarmlandBarn => IconDefinitions.GetIcon(454);
        public static IconDefinition BuildingFarmlandCrops1 => IconDefinitions.GetIcon(455);
        public static IconDefinition BuildingFarmlandCrops2 => IconDefinitions.GetIcon(456);
        public static IconDefinition BuildingFountainParkWater => IconDefinitions.GetIcon(457);
        public static IconDefinition BuildingHomeHouse => IconDefinitions.GetIcon(458);
        public static IconDefinition BuildingHospitalClinic => IconDefinitions.GetIcon(459);
        public static IconDefinition BuildingLampPost1 => IconDefinitions.GetIcon(460);
        public static IconDefinition BuildingLampPost2 => IconDefinitions.GetIcon(461);
        public static IconDefinition BuildingLampPost3 => IconDefinitions.GetIcon(462);
        public static IconDefinition BuildingLighthouse => IconDefinitions.GetIcon(463);
        public static IconDefinition BuildingObservatoryAstronomyAstrology => IconDefinitions.GetIcon(464);
        public static IconDefinition BuildingOutpostTowerLookout => IconDefinitions.GetIcon(465);
        public static IconDefinition BuildingShopStorefront => IconDefinitions.GetIcon(466);
        public static IconDefinition BuildingStoneWallFortification => IconDefinitions.GetIcon(467);
        public static IconDefinition BuildingStoneWallGateDoor => IconDefinitions.GetIcon(468);
        public static IconDefinition BuildingTentCampsite => IconDefinitions.GetIcon(469);
        public static IconDefinition BuildingTentYurt => IconDefinitions.GetIcon(470);
        public static IconDefinition BuildingTower => IconDefinitions.GetIcon(471);
        public static IconDefinition BuildingTowerRoof => IconDefinitions.GetIcon(472);
        public static IconDefinition BuildingTreasurePotOfGoldLuck => IconDefinitions.GetIcon(473);
        public static IconDefinition BuildingTribalHut => IconDefinitions.GetIcon(474);
        public static IconDefinition BuildingWindmillFarms => IconDefinitions.GetIcon(475);
        public static IconDefinition BuildingWoodenPalisadeWall => IconDefinitions.GetIcon(476);
        public static IconDefinition BuildingsHousesHomesVillageTown => IconDefinitions.GetIcon(477);
        public static IconDefinition CactusDesert => IconDefinitions.GetIcon(478);
        public static IconDefinition CaveCavernEnteranceExit => IconDefinitions.GetIcon(479);
        public static IconDefinition CompassRose1 => IconDefinitions.GetIcon(480);
        public static IconDefinition CompassRose2 => IconDefinitions.GetIcon(481);
        public static IconDefinition CompassRose3 => IconDefinitions.GetIcon(482);
        public static IconDefinition CompassRose4 => IconDefinitions.GetIcon(483);
        public static IconDefinition DoorwayEnteranceExitClosedBarsPrison => IconDefinitions.GetIcon(484);
        public static IconDefinition DoorwayEnteranceExitClosedCrossedOutDisabled => IconDefinitions.GetIcon(485);
        public static IconDefinition DoorwayEnteranceExitDoor => IconDefinitions.GetIcon(486);
        public static IconDefinition DoorwayEnteranceExitLocked => IconDefinitions.GetIcon(487);
        public static IconDefinition DoorwayEnteranceExitOpen => IconDefinitions.GetIcon(488);
        public static IconDefinition EnteranceExitDoorway => IconDefinitions.GetIcon(489);
        public static IconDefinition EnteranceExitStairsDown => IconDefinitions.GetIcon(490);
        public static IconDefinition EnteranceExitStairsUp => IconDefinitions.GetIcon(491);
        public static IconDefinition FarmlandAnimals => IconDefinitions.GetIcon(492);
        public static IconDefinition FarmlandAnimalsPennedFence => IconDefinitions.GetIcon(493);
        public static IconDefinition Flagpole => IconDefinitions.GetIcon(494);
        public static IconDefinition FlagpoleTriangleMinesweeper => IconDefinitions.GetIcon(495);
        public static IconDefinition GraveyardGravestoneDeath1 => IconDefinitions.GetIcon(496);
        public static IconDefinition GraveyardGravestoneDeath2 => IconDefinitions.GetIcon(497);
        public static IconDefinition GraveyardGravestoneDeath3 => IconDefinitions.GetIcon(498);
        public static IconDefinition GraveyardGravestoneDeath4 => IconDefinitions.GetIcon(499);
        public static IconDefinition GraveyardGravestoneDeath5 => IconDefinitions.GetIcon(500);
        public static IconDefinition HoleTrap => IconDefinitions.GetIcon(501);
        public static IconDefinition LocationPinBig => IconDefinitions.GetIcon(502);
        public static IconDefinition LocationPinSmall => IconDefinitions.GetIcon(503);
        public static IconDefinition MountainsHillsCliffsTerrain => IconDefinitions.GetIcon(504);
        public static IconDefinition PowerlinesTowerElectricity => IconDefinitions.GetIcon(505);
        public static IconDefinition PriceTagStore => IconDefinitions.GetIcon(506);
        public static IconDefinition PriceTagStoreDollarSign => IconDefinitions.GetIcon(507);
        public static IconDefinition RainbowLuck => IconDefinitions.GetIcon(508);
        public static IconDefinition SatelliteDish => IconDefinitions.GetIcon(509);
        public static IconDefinition SatelliteSpacecraft => IconDefinitions.GetIcon(510);
        public static IconDefinition ScannerSweepRadarDetection => IconDefinitions.GetIcon(511);
        public static IconDefinition ScrollMapBlank => IconDefinitions.GetIcon(512);
        public static IconDefinition ScrollMapLocation => IconDefinitions.GetIcon(513);
        public static IconDefinition SignEnteranceTavernShop => IconDefinitions.GetIcon(514);
        public static IconDefinition SignText => IconDefinitions.GetIcon(515);
        public static IconDefinition SignTextDouble => IconDefinitions.GetIcon(516);
        public static IconDefinition Signpost => IconDefinitions.GetIcon(517);
        public static IconDefinition SignpostDouble => IconDefinitions.GetIcon(518);
        public static IconDefinition Stairs => IconDefinitions.GetIcon(519);
        public static IconDefinition StairsDown => IconDefinitions.GetIcon(520);
        public static IconDefinition StairsUp => IconDefinitions.GetIcon(521);
        public static IconDefinition StoreShoppingBag1 => IconDefinitions.GetIcon(522);
        public static IconDefinition StoreShoppingBag2 => IconDefinitions.GetIcon(523);
        public static IconDefinition TravelMapFolded => IconDefinitions.GetIcon(524);
        public static IconDefinition TreasureMapPaperParchment => IconDefinitions.GetIcon(525);
        public static IconDefinition TreeForest => IconDefinitions.GetIcon(526);
        public static IconDefinition TreeForestDecidous1 => IconDefinitions.GetIcon(527);
        public static IconDefinition TreeForestDecidous2 => IconDefinitions.GetIcon(528);
        public static IconDefinition TreeForestDecidousBranches => IconDefinitions.GetIcon(529);
        public static IconDefinition TreeForestPalmBeach => IconDefinitions.GetIcon(530);
        public static IconDefinition TreeForestPine => IconDefinitions.GetIcon(531);
        public static IconDefinition Volcano => IconDefinitions.GetIcon(532);
        public static IconDefinition Waterfall => IconDefinitions.GetIcon(533);
    }

    public static class Media
    {
        public static IconDefinition AudioEarHearing => IconDefinitions.GetIcon(534);
        public static IconDefinition AudioEarHearingVolume0DeafDisabledMuted => IconDefinitions.GetIcon(535);
        public static IconDefinition AudioEarHearingVolume1Low => IconDefinitions.GetIcon(536);
        public static IconDefinition AudioEarHearingVolume2Medium => IconDefinitions.GetIcon(537);
        public static IconDefinition AudioEarHearingVolume3High => IconDefinitions.GetIcon(538);
        public static IconDefinition AudioSoundVolume0 => IconDefinitions.GetIcon(539);
        public static IconDefinition AudioSoundVolume1 => IconDefinitions.GetIcon(540);
        public static IconDefinition AudioSoundVolume2 => IconDefinitions.GetIcon(541);
        public static IconDefinition AudioSoundVolume3 => IconDefinitions.GetIcon(542);
        public static IconDefinition AudioSoundVolumeMinusDecrease => IconDefinitions.GetIcon(543);
        public static IconDefinition AudioSoundVolumePlusIncrease => IconDefinitions.GetIcon(544);
        public static IconDefinition AudioSoundVolumeXDisabled => IconDefinitions.GetIcon(545);
        public static IconDefinition AudioVisualizerVUMeters => IconDefinitions.GetIcon(546);
        public static IconDefinition CameraMovieVideo => IconDefinitions.GetIcon(547);
        public static IconDefinition CameraPhotoShoot1 => IconDefinitions.GetIcon(548);
        public static IconDefinition CameraPhotoShoot2 => IconDefinitions.GetIcon(549);
        public static IconDefinition CameraPhotoShootShutter => IconDefinitions.GetIcon(550);
        public static IconDefinition CameraWebcam1 => IconDefinitions.GetIcon(551);
        public static IconDefinition CameraWebcam1DisabledOff => IconDefinitions.GetIcon(552);
        public static IconDefinition CameraWebcam2 => IconDefinitions.GetIcon(553);
        public static IconDefinition CameraWebcam2DisabledOff => IconDefinitions.GetIcon(554);
        public static IconDefinition CarHornHonk => IconDefinitions.GetIcon(555);
        public static IconDefinition Cassette => IconDefinitions.GetIcon(556);
        public static IconDefinition DiscCDDVDVinylRecord1 => IconDefinitions.GetIcon(557);
        public static IconDefinition DiscCDDVDVinylRecord2 => IconDefinitions.GetIcon(558);
        public static IconDefinition DiscoBall => IconDefinitions.GetIcon(559);
        public static IconDefinition EyeballVisionClosedSleeping => IconDefinitions.GetIcon(560);
        public static IconDefinition EyeballVisionHiddenDisabledOff => IconDefinitions.GetIcon(561);
        public static IconDefinition EyeballVisionShown => IconDefinitions.GetIcon(562);
        public static IconDefinition FilmMovieVideoClapperboard => IconDefinitions.GetIcon(563);
        public static IconDefinition FilmMovieVideoClapperboardOpen => IconDefinitions.GetIcon(564);
        public static IconDefinition FilmReelMovieVideoPhotos => IconDefinitions.GetIcon(565);
        public static IconDefinition FilmReelMovieVideoPhotosNegative => IconDefinitions.GetIcon(566);
        public static IconDefinition FilmReelVideoMovie => IconDefinitions.GetIcon(567);
        public static IconDefinition Headphones => IconDefinitions.GetIcon(568);
        public static IconDefinition HeadphonesEarbudsWireless => IconDefinitions.GetIcon(569);
        public static IconDefinition HeadphonesMicrophone => IconDefinitions.GetIcon(570);
        public static IconDefinition Loudspeaker1 => IconDefinitions.GetIcon(571);
        public static IconDefinition Loudspeaker2 => IconDefinitions.GetIcon(572);
        public static IconDefinition MicrophoneNewsReporter => IconDefinitions.GetIcon(573);
        public static IconDefinition MicrophoneSingingVocalConcert => IconDefinitions.GetIcon(574);
        public static IconDefinition MicrophoneVoiceAudioRecording => IconDefinitions.GetIcon(575);
        public static IconDefinition MicrophoneVoiceAudioRecordingOffDisabled => IconDefinitions.GetIcon(576);
        public static IconDefinition MicrophoneVoiceAudioRecordingOn => IconDefinitions.GetIcon(577);
        public static IconDefinition MusicalInstrumentAccordion1 => IconDefinitions.GetIcon(578);
        public static IconDefinition MusicalInstrumentAccordion2 => IconDefinitions.GetIcon(579);
        public static IconDefinition MusicalInstrumentBagpipes => IconDefinitions.GetIcon(580);
        public static IconDefinition MusicalInstrumentBanjo => IconDefinitions.GetIcon(581);
        public static IconDefinition MusicalInstrumentClarinet => IconDefinitions.GetIcon(582);
        public static IconDefinition MusicalInstrumentClassicalGuitar => IconDefinitions.GetIcon(583);
        public static IconDefinition MusicalInstrumentCymbals => IconDefinitions.GetIcon(584);
        public static IconDefinition MusicalInstrumentDrum => IconDefinitions.GetIcon(585);
        public static IconDefinition MusicalInstrumentDrumConga => IconDefinitions.GetIcon(586);
        public static IconDefinition MusicalInstrumentDrums => IconDefinitions.GetIcon(587);
        public static IconDefinition MusicalInstrumentElectricGuitar => IconDefinitions.GetIcon(588);
        public static IconDefinition MusicalInstrumentFlute1 => IconDefinitions.GetIcon(589);
        public static IconDefinition MusicalInstrumentFlute2 => IconDefinitions.GetIcon(590);
        public static IconDefinition MusicalInstrumentHarmonica => IconDefinitions.GetIcon(591);
        public static IconDefinition MusicalInstrumentHarp => IconDefinitions.GetIcon(592);
        public static IconDefinition MusicalInstrumentHarpLyre => IconDefinitions.GetIcon(593);
        public static IconDefinition MusicalInstrumentLeatherDrum => IconDefinitions.GetIcon(594);
        public static IconDefinition MusicalInstrumentMaracas => IconDefinitions.GetIcon(595);
        public static IconDefinition MusicalInstrumentMarimbaXylophone => IconDefinitions.GetIcon(596);
        public static IconDefinition MusicalInstrumentOcarina => IconDefinitions.GetIcon(597);
        public static IconDefinition MusicalInstrumentPanpipesSyrinx => IconDefinitions.GetIcon(598);
        public static IconDefinition MusicalInstrumentPiano => IconDefinitions.GetIcon(599);
        public static IconDefinition MusicalInstrumentPianoKeyboardSynthesizer => IconDefinitions.GetIcon(600);
        public static IconDefinition MusicalInstrumentSaxophone => IconDefinitions.GetIcon(601);
        public static IconDefinition MusicalInstrumentTambourine => IconDefinitions.GetIcon(602);
        public static IconDefinition MusicalInstrumentTriangle => IconDefinitions.GetIcon(603);
        public static IconDefinition MusicalInstrumentTrumpet => IconDefinitions.GetIcon(604);
        public static IconDefinition MusicalInstrumentTrumpetFanfare => IconDefinitions.GetIcon(605);
        public static IconDefinition MusicalInstrumentTuningFork => IconDefinitions.GetIcon(606);
        public static IconDefinition MusicalInstrumentViolin => IconDefinitions.GetIcon(607);
        public static IconDefinition MusicalInstrumentWhistle => IconDefinitions.GetIcon(608);
        public static IconDefinition MusicalNoteBeam => IconDefinitions.GetIcon(609);
        public static IconDefinition MusicalNoteQuaver => IconDefinitions.GetIcon(610);
        public static IconDefinition MusicalNoteTrebleClef => IconDefinitions.GetIcon(611);
        public static IconDefinition MusicalNotesheet => IconDefinitions.GetIcon(612);
        public static IconDefinition Radio => IconDefinitions.GetIcon(613);
        public static IconDefinition SpeakerSoundAudio => IconDefinitions.GetIcon(614);
        public static IconDefinition SpeakerTower => IconDefinitions.GetIcon(615);
        public static IconDefinition SurveillanceSecurityCamera1 => IconDefinitions.GetIcon(616);
        public static IconDefinition SurveillanceSecurityCamera2 => IconDefinitions.GetIcon(617);
    }

    public static class Misc
    {
        public static IconDefinition AirBubbleBreath => IconDefinitions.GetIcon(618);
        public static IconDefinition BandageWoundBleedingHealthMedicine => IconDefinitions.GetIcon(619);
        public static IconDefinition BandaidWoundBleedingHealthMedicine => IconDefinitions.GetIcon(620);
        public static IconDefinition DNABiologyGenesGenetic => IconDefinitions.GetIcon(621);
        public static IconDefinition EgyptAnkh => IconDefinitions.GetIcon(622);
        public static IconDefinition EgyptEyeOfHorus => IconDefinitions.GetIcon(623);
        public static IconDefinition EgyptPyramid => IconDefinitions.GetIcon(624);
        public static IconDefinition EgyptScarab => IconDefinitions.GetIcon(625);
        public static IconDefinition FireExtinguisherEmergencyFlame => IconDefinitions.GetIcon(626);
        public static IconDefinition HeartbeatLine1 => IconDefinitions.GetIcon(627);
        public static IconDefinition HeartbeatLine2 => IconDefinitions.GetIcon(628);
        public static IconDefinition IlluminatiTrianglePyramidEyeball => IconDefinitions.GetIcon(629);
        public static IconDefinition MedicineSignSnake => IconDefinitions.GetIcon(630);
        public static IconDefinition MedkitMedicineHealthPickup => IconDefinitions.GetIcon(631);
        public static IconDefinition MedkitMedicineHealthSuitcase => IconDefinitions.GetIcon(632);
        public static IconDefinition OrganLungsBreathingBreath => IconDefinitions.GetIcon(633);
        public static IconDefinition PeaceSignHippie => IconDefinitions.GetIcon(634);
        public static IconDefinition PeaceTreatyWhiteDoveBird => IconDefinitions.GetIcon(635);
        public static IconDefinition PillsMedicineHealth1 => IconDefinitions.GetIcon(636);
        public static IconDefinition PillsMedicineHealth2 => IconDefinitions.GetIcon(637);
        public static IconDefinition PillsMedicineHealth3 => IconDefinitions.GetIcon(638);
        public static IconDefinition PoisonBottleVenomPesticide => IconDefinitions.GetIcon(639);
        public static IconDefinition PoisonVenomSkullDropDeath => IconDefinitions.GetIcon(640);
        public static IconDefinition ReligionBuddhaBuddhismMeditation => IconDefinitions.GetIcon(641);
        public static IconDefinition ReligionChristianityBibleBookCrossTomeLibram => IconDefinitions.GetIcon(642);
        public static IconDefinition ReligionChristianityCross => IconDefinitions.GetIcon(643);
        public static IconDefinition ReligionChristianityCrossHolyGrailChaliceRelic => IconDefinitions.GetIcon(644);
        public static IconDefinition ReligionIslamCrescentStar1 => IconDefinitions.GetIcon(645);
        public static IconDefinition ReligionIslamCrescentStar2 => IconDefinitions.GetIcon(646);
        public static IconDefinition ReligionJudaismJewishDavidStar => IconDefinitions.GetIcon(647);
        public static IconDefinition ReligionJudaismJewishHannukahCandles => IconDefinitions.GetIcon(648);
        public static IconDefinition SnakeViperCobraPoison1 => IconDefinitions.GetIcon(649);
        public static IconDefinition SnakeViperCobraPoison2 => IconDefinitions.GetIcon(650);
        public static IconDefinition StethoscopeDoctorMedicTool => IconDefinitions.GetIcon(651);
        public static IconDefinition SyringeDrugsMedicine1 => IconDefinitions.GetIcon(652);
        public static IconDefinition SyringeDrugsMedicine2 => IconDefinitions.GetIcon(653);
        public static IconDefinition ThermometerMedical1 => IconDefinitions.GetIcon(654);
        public static IconDefinition ThermometerMedical2 => IconDefinitions.GetIcon(655);
        public static IconDefinition YinYangBalanceBig => IconDefinitions.GetIcon(656);
        public static IconDefinition YinYangBalanceSmall => IconDefinitions.GetIcon(657);
    }

    public static class Platforms
    {
        public static IconDefinition _3DSMax => IconDefinitions.GetIcon(658);
        public static IconDefinition Accrescent1 => IconDefinitions.GetIcon(659);
        public static IconDefinition Accrescent2 => IconDefinitions.GetIcon(660);
        public static IconDefinition Adobe => IconDefinitions.GetIcon(661);
        public static IconDefinition AdobeAfterEffects => IconDefinitions.GetIcon(662);
        public static IconDefinition AdobeBehance => IconDefinitions.GetIcon(663);
        public static IconDefinition AdobeIllustrator => IconDefinitions.GetIcon(664);
        public static IconDefinition AdobeInDesign => IconDefinitions.GetIcon(665);
        public static IconDefinition AdobeLightroom => IconDefinitions.GetIcon(666);
        public static IconDefinition AdobePhotoshop => IconDefinitions.GetIcon(667);
        public static IconDefinition AdobePremiere => IconDefinitions.GetIcon(668);
        public static IconDefinition Affinity => IconDefinitions.GetIcon(669);
        public static IconDefinition AffinityDesigner => IconDefinitions.GetIcon(670);
        public static IconDefinition AffinityPhoto => IconDefinitions.GetIcon(671);
        public static IconDefinition AffinityPublisher => IconDefinitions.GetIcon(672);
        public static IconDefinition Amazon1 => IconDefinitions.GetIcon(673);
        public static IconDefinition Amazon2 => IconDefinitions.GetIcon(674);
        public static IconDefinition AndroidAOSPMobilePhone => IconDefinitions.GetIcon(675);
        public static IconDefinition AppleAppstore => IconDefinitions.GetIcon(676);
        public static IconDefinition AppleIOSMacOSIPadOS => IconDefinitions.GetIcon(677);
        public static IconDefinition AppleMacOSFace => IconDefinitions.GetIcon(678);
        public static IconDefinition AppleMusic => IconDefinitions.GetIcon(679);
        public static IconDefinition Artstation => IconDefinitions.GetIcon(680);
        public static IconDefinition Aseprite => IconDefinitions.GetIcon(681);
        public static IconDefinition Bandcamp => IconDefinitions.GetIcon(682);
        public static IconDefinition Blender => IconDefinitions.GetIcon(683);
        public static IconDefinition Bluesky => IconDefinitions.GetIcon(684);
        public static IconDefinition BrowsersBrave => IconDefinitions.GetIcon(685);
        public static IconDefinition BrowsersChrome => IconDefinitions.GetIcon(686);
        public static IconDefinition BrowsersDuckDuckGoSearch => IconDefinitions.GetIcon(687);
        public static IconDefinition BrowsersEdge => IconDefinitions.GetIcon(688);
        public static IconDefinition BrowsersFirefox => IconDefinitions.GetIcon(689);
        public static IconDefinition BrowsersOpera => IconDefinitions.GetIcon(690);
        public static IconDefinition BrowsersSafari => IconDefinitions.GetIcon(691);
        public static IconDefinition BrowsersTorOnion => IconDefinitions.GetIcon(692);
        public static IconDefinition BrowsersVivaldi => IconDefinitions.GetIcon(693);
        public static IconDefinition BuyMeACoffee => IconDefinitions.GetIcon(694);
        public static IconDefinition Cinema4D => IconDefinitions.GetIcon(695);
        public static IconDefinition CodeBerg => IconDefinitions.GetIcon(696);
        public static IconDefinition Coindrop => IconDefinitions.GetIcon(697);
        public static IconDefinition Dailymotion1 => IconDefinitions.GetIcon(698);
        public static IconDefinition Dailymotion2 => IconDefinitions.GetIcon(699);
        public static IconDefinition DavinciResolve => IconDefinitions.GetIcon(700);
        public static IconDefinition Deezer1 => IconDefinitions.GetIcon(701);
        public static IconDefinition Deezer2 => IconDefinitions.GetIcon(702);
        public static IconDefinition Discord => IconDefinitions.GetIcon(703);
        public static IconDefinition EpicGames => IconDefinitions.GetIcon(704);
        public static IconDefinition Facebook => IconDefinitions.GetIcon(705);
        public static IconDefinition FDroidOpensource => IconDefinitions.GetIcon(706);
        public static IconDefinition Figma => IconDefinitions.GetIcon(707);
        public static IconDefinition GameEnginesGamemakerStudio => IconDefinitions.GetIcon(708);
        public static IconDefinition GameEnginesGodot => IconDefinitions.GetIcon(709);
        public static IconDefinition GameEnginesUnity => IconDefinitions.GetIcon(710);
        public static IconDefinition GameEnginesUnreal => IconDefinitions.GetIcon(711);
        public static IconDefinition Gamejolt => IconDefinitions.GetIcon(712);
        public static IconDefinition GIMP => IconDefinitions.GetIcon(713);
        public static IconDefinition Git => IconDefinitions.GetIcon(714);
        public static IconDefinition GitHub => IconDefinitions.GetIcon(715);
        public static IconDefinition GitLab => IconDefinitions.GetIcon(716);
        public static IconDefinition GOGCom => IconDefinitions.GetIcon(717);
        public static IconDefinition Google => IconDefinitions.GetIcon(718);
        public static IconDefinition GooglePlayAndroid => IconDefinitions.GetIcon(719);
        public static IconDefinition Houdini => IconDefinitions.GetIcon(720);
        public static IconDefinition HTML5 => IconDefinitions.GetIcon(721);
        public static IconDefinition HuaweiStore => IconDefinitions.GetIcon(722);
        public static IconDefinition HumbleBundleStore => IconDefinitions.GetIcon(723);
        public static IconDefinition Inkscape => IconDefinitions.GetIcon(724);
        public static IconDefinition Instagram => IconDefinitions.GetIcon(725);
        public static IconDefinition Itchio => IconDefinitions.GetIcon(726);
        public static IconDefinition IzzyOnDroidRepo => IconDefinitions.GetIcon(727);
        public static IconDefinition KoFi => IconDefinitions.GetIcon(728);
        public static IconDefinition Krita => IconDefinitions.GetIcon(729);
        public static IconDefinition LBRY => IconDefinitions.GetIcon(730);
        public static IconDefinition Lemmy => IconDefinitions.GetIcon(731);
        public static IconDefinition Liberapay => IconDefinitions.GetIcon(732);
        public static IconDefinition LinuxGNUPenguinFull => IconDefinitions.GetIcon(733);
        public static IconDefinition LinuxGNUPenguinHead => IconDefinitions.GetIcon(734);
        public static IconDefinition LMMS => IconDefinitions.GetIcon(735);
        public static IconDefinition Mastercard => IconDefinitions.GetIcon(736);
        public static IconDefinition Mastodon => IconDefinitions.GetIcon(737);
        public static IconDefinition MatrixChatProtocol => IconDefinitions.GetIcon(738);
        public static IconDefinition Maya => IconDefinitions.GetIcon(739);
        public static IconDefinition NintendoSwitch => IconDefinitions.GetIcon(740);
        public static IconDefinition Obtainium => IconDefinitions.GetIcon(741);
        public static IconDefinition Onlyfans1 => IconDefinitions.GetIcon(742);
        public static IconDefinition Onlyfans2 => IconDefinitions.GetIcon(743);
        public static IconDefinition OpenCollective => IconDefinitions.GetIcon(744);
        public static IconDefinition OpenSourceFOSSLibre => IconDefinitions.GetIcon(745);
        public static IconDefinition Patreon1 => IconDefinitions.GetIcon(746);
        public static IconDefinition Patreon2 => IconDefinitions.GetIcon(747);
        public static IconDefinition Patreon3 => IconDefinitions.GetIcon(748);
        public static IconDefinition Paypal => IconDefinitions.GetIcon(749);
        public static IconDefinition PeerTube => IconDefinitions.GetIcon(750);
        public static IconDefinition PlaystationPS => IconDefinitions.GetIcon(751);
        public static IconDefinition Qobuz => IconDefinitions.GetIcon(752);
        public static IconDefinition RedditSubreddit => IconDefinitions.GetIcon(753);
        public static IconDefinition RetroArchEmulators => IconDefinitions.GetIcon(754);
        public static IconDefinition RSSFeed1 => IconDefinitions.GetIcon(755);
        public static IconDefinition RSSFeed2 => IconDefinitions.GetIcon(756);
        public static IconDefinition Scribus => IconDefinitions.GetIcon(757);
        public static IconDefinition Snapchat => IconDefinitions.GetIcon(758);
        public static IconDefinition Soundcloud => IconDefinitions.GetIcon(759);
        public static IconDefinition Spotify => IconDefinitions.GetIcon(760);
        public static IconDefinition SteamValve => IconDefinitions.GetIcon(761);
        public static IconDefinition Subscribestar => IconDefinitions.GetIcon(762);
        public static IconDefinition Substance => IconDefinitions.GetIcon(763);
        public static IconDefinition Telegram => IconDefinitions.GetIcon(764);
        public static IconDefinition Threads => IconDefinitions.GetIcon(765);
        public static IconDefinition Tidal => IconDefinitions.GetIcon(766);
        public static IconDefinition Tiktok => IconDefinitions.GetIcon(767);
        public static IconDefinition Tumblr => IconDefinitions.GetIcon(768);
        public static IconDefinition TwitchStreaming => IconDefinitions.GetIcon(769);
        public static IconDefinition Twitter => IconDefinitions.GetIcon(770);
        public static IconDefinition Vimeo1 => IconDefinitions.GetIcon(771);
        public static IconDefinition Vimeo2 => IconDefinitions.GetIcon(772);
        public static IconDefinition Visa => IconDefinitions.GetIcon(773);
        public static IconDefinition Windows11 => IconDefinitions.GetIcon(774);
        public static IconDefinition Windows810 => IconDefinitions.GetIcon(775);
        public static IconDefinition WindowsXPVista7 => IconDefinitions.GetIcon(776);
        public static IconDefinition Wordpress1 => IconDefinitions.GetIcon(777);
        public static IconDefinition Wordpress2 => IconDefinitions.GetIcon(778);
        public static IconDefinition XTwitter => IconDefinitions.GetIcon(779);
        public static IconDefinition XBOX => IconDefinitions.GetIcon(780);
        public static IconDefinition YoutubeBig => IconDefinitions.GetIcon(781);
        public static IconDefinition YoutubeMusic => IconDefinitions.GetIcon(782);
        public static IconDefinition YoutubeSmall => IconDefinitions.GetIcon(783);
        public static IconDefinition ZBrush => IconDefinitions.GetIcon(784);
    }

    public static class RPG
    {
        public static IconDefinition BanknoteMoneyCurrencyDollarBill => IconDefinitions.GetIcon(785);
        public static IconDefinition BanknotesMoneyCurrencyDollarBills => IconDefinitions.GetIcon(786);
        public static IconDefinition BanknotesMoneyCurrencyDollarBillsStack => IconDefinitions.GetIcon(787);
        public static IconDefinition BuffBlinkTeleportInvisibility => IconDefinitions.GetIcon(788);
        public static IconDefinition BuffEnragedAngerBloodlustTaunt => IconDefinitions.GetIcon(789);
        public static IconDefinition BuffEnragedAngerBloodlustTauntSmall => IconDefinitions.GetIcon(790);
        public static IconDefinition CharacterHumanoid => IconDefinitions.GetIcon(791);
        public static IconDefinition CoinGoldCurrencyMoneyGP => IconDefinitions.GetIcon(792);
        public static IconDefinition CoinGoldCurrencyMoneyGPDollarCent => IconDefinitions.GetIcon(793);
        public static IconDefinition CoinGoldCurrencyMoneyGPOne => IconDefinitions.GetIcon(794);
        public static IconDefinition CoinsGoldCurrencyMoneyGP1 => IconDefinitions.GetIcon(795);
        public static IconDefinition CoinsGoldCurrencyMoneyGP2 => IconDefinitions.GetIcon(796);
        public static IconDefinition CombatTypesSwordArrowStaffMeleeRangedMagic => IconDefinitions.GetIcon(797);
        public static IconDefinition CreatureArchetypesBeastWolfHowling => IconDefinitions.GetIcon(798);
        public static IconDefinition CreatureArchetypesBirdAvianFlying => IconDefinitions.GetIcon(799);
        public static IconDefinition CreatureArchetypesDragon => IconDefinitions.GetIcon(800);
        public static IconDefinition CreatureArchetypesDragonkin => IconDefinitions.GetIcon(801);
        public static IconDefinition CreatureArchetypesElemental => IconDefinitions.GetIcon(802);
        public static IconDefinition CreatureArchetypesGhostSpecterPoltergeist => IconDefinitions.GetIcon(803);
        public static IconDefinition CreatureArchetypesGiantOgreTrollCyclopsMonster => IconDefinitions.GetIcon(804);
        public static IconDefinition CreatureArchetypesHumanoid => IconDefinitions.GetIcon(805);
        public static IconDefinition CreatureArchetypesInsectSpider => IconDefinitions.GetIcon(806);
        public static IconDefinition CreatureArchetypesRobotMechanical => IconDefinitions.GetIcon(807);
        public static IconDefinition CreatureArchetypesUndeadSkullDeath => IconDefinitions.GetIcon(808);
        public static IconDefinition CrossedSwordsDuelPvPCombatBattleWar => IconDefinitions.GetIcon(809);
        public static IconDefinition CrossedSwordsShieldCombatBattleWar => IconDefinitions.GetIcon(810);
        public static IconDefinition DebuffHallucinationIllusionMindControl => IconDefinitions.GetIcon(811);
        public static IconDefinition DebuffStunnedDisabledCCCrowdControl => IconDefinitions.GetIcon(812);
        public static IconDefinition DebuffZzSleepStatus => IconDefinitions.GetIcon(813);
        public static IconDefinition DebuffZzzSleepStatus => IconDefinitions.GetIcon(814);
        public static IconDefinition Difficulty1TrivialDecayedWoodenShield => IconDefinitions.GetIcon(815);
        public static IconDefinition Difficulty2EasyWoodenShield => IconDefinitions.GetIcon(816);
        public static IconDefinition Difficulty3MediumBucklerTargeShield => IconDefinitions.GetIcon(817);
        public static IconDefinition Difficulty4HardKnightlyKiteHeaterShield => IconDefinitions.GetIcon(818);
        public static IconDefinition Difficulty5BrutalMonsterDemonBossSkullShield => IconDefinitions.GetIcon(819);
        public static IconDefinition GemJewelcraftingDiamondPointsCurrency => IconDefinitions.GetIcon(820);
        public static IconDefinition GiftPresent => IconDefinitions.GetIcon(821);
        public static IconDefinition ItemAccessoryArmorEquipmentSlotCapeCloakClothing => IconDefinitions.GetIcon(822);
        public static IconDefinition ItemAccessoryArmorEquipmentSlotWaistBelt => IconDefinitions.GetIcon(823);
        public static IconDefinition ItemAccessoryTrinketEquipmentSlotFingerRingJewelry => IconDefinitions.GetIcon(824);
        public static IconDefinition ItemAccessoryTrinketEquipmentSlotNecklaceAmuletTalismanJewelry => IconDefinitions.GetIcon(825);
        public static IconDefinition ItemArmorEquipmentSlotChestBreastplateBody => IconDefinitions.GetIcon(826);
        public static IconDefinition ItemArmorEquipmentSlotChestplateBodyArmour => IconDefinitions.GetIcon(827);
        public static IconDefinition ItemArmorEquipmentSlotFeetBootsLegplates => IconDefinitions.GetIcon(828);
        public static IconDefinition ItemArmorEquipmentSlotHandsGlovesGauntlets => IconDefinitions.GetIcon(829);
        public static IconDefinition ItemArmorEquipmentSlotHeadHelmet => IconDefinitions.GetIcon(830);
        public static IconDefinition ItemArmorEquipmentSlotLegsLeggingsLegplates => IconDefinitions.GetIcon(831);
        public static IconDefinition ItemArmorEquipmentSlotShoulders => IconDefinitions.GetIcon(832);
        public static IconDefinition ItemBombGrenadeExplosive => IconDefinitions.GetIcon(833);
        public static IconDefinition ItemLanternLampLight => IconDefinitions.GetIcon(834);
        public static IconDefinition ItemMagicLampDjinn => IconDefinitions.GetIcon(835);
        public static IconDefinition ItemStatBrokenShieldArmorPenetration => IconDefinitions.GetIcon(836);
        public static IconDefinition ItemStatShieldDefenseArmor => IconDefinitions.GetIcon(837);
        public static IconDefinition ItemWeaponArrowRangedPierceDamage => IconDefinitions.GetIcon(838);
        public static IconDefinition ItemWeaponBattleaxeChopping => IconDefinitions.GetIcon(839);
        public static IconDefinition ItemWeaponBowDrawnRangedShooting => IconDefinitions.GetIcon(840);
        public static IconDefinition ItemWeaponBowRangedShooting => IconDefinitions.GetIcon(841);
        public static IconDefinition ItemWeaponBulletAmmoRangedPierceDamage => IconDefinitions.GetIcon(842);
        public static IconDefinition ItemWeaponCrossbowBoltRangedPierceDamage => IconDefinitions.GetIcon(843);
        public static IconDefinition ItemWeaponCrossbowRangedDamage => IconDefinitions.GetIcon(844);
        public static IconDefinition ItemWeaponDaggerKnife => IconDefinitions.GetIcon(845);
        public static IconDefinition ItemWeaponHammerMaceCrushingDamage => IconDefinitions.GetIcon(846);
        public static IconDefinition ItemWeaponMaceSpikedBallMorningstar => IconDefinitions.GetIcon(847);
        public static IconDefinition ItemWeaponPistolGunRanged => IconDefinitions.GetIcon(848);
        public static IconDefinition ItemWeaponShortswordMelee => IconDefinitions.GetIcon(849);
        public static IconDefinition ItemWeaponSlingshotRanged => IconDefinitions.GetIcon(850);
        public static IconDefinition ItemWeaponSpearPikePolearm => IconDefinitions.GetIcon(851);
        public static IconDefinition ItemWeaponStaffMagic => IconDefinitions.GetIcon(852);
        public static IconDefinition ItemWeaponStaffMagicOrb => IconDefinitions.GetIcon(853);
        public static IconDefinition ItemWeaponSwordAttackMeleeSlashingDamage => IconDefinitions.GetIcon(854);
        public static IconDefinition ItemWeaponThrownKunaiRanged => IconDefinitions.GetIcon(855);
        public static IconDefinition ItemWeaponTorchLightFlameFire => IconDefinitions.GetIcon(856);
        public static IconDefinition ItemWeaponWandMagicGlowDamage => IconDefinitions.GetIcon(857);
        public static IconDefinition ItemWeaponWandMagicOrb => IconDefinitions.GetIcon(858);
        public static IconDefinition ItemWeaponWandMagicStarDamage => IconDefinitions.GetIcon(859);
        public static IconDefinition JudgeGavelJusticeLawCourtroom => IconDefinitions.GetIcon(860);
        public static IconDefinition LootBagMoneyCoinsPurse => IconDefinitions.GetIcon(861);
        public static IconDefinition LootBagMoneyCoinsPurseDollarsBank => IconDefinitions.GetIcon(862);
        public static IconDefinition MagicCrystalBallClairvoyanceOmnipotence => IconDefinitions.GetIcon(863);
        public static IconDefinition MagicManaHearthStone => IconDefinitions.GetIcon(864);
        public static IconDefinition MagicSparklesEnchantment => IconDefinitions.GetIcon(865);
        public static IconDefinition MinesweeperBombNavalUnderwater => IconDefinitions.GetIcon(866);
        public static IconDefinition RoyalFloralMotifEmblemRegalHeraldry => IconDefinitions.GetIcon(867);
        public static IconDefinition SkillBearTrapFootholdSpikesGrippingCripple => IconDefinitions.GetIcon(868);
        public static IconDefinition SkillBearTrapFootholdSpikesGrippingCripple2 => IconDefinitions.GetIcon(869);
        public static IconDefinition SkillClawScratchRakeMaulAttackDamage => IconDefinitions.GetIcon(870);
        public static IconDefinition SkillCrushingBlowBrokenCrackedSkull => IconDefinitions.GetIcon(871);
        public static IconDefinition SkillDashDodgeMovementSpeedRunSprint => IconDefinitions.GetIcon(872);
        public static IconDefinition SkillExplosiveShotBombArrow => IconDefinitions.GetIcon(873);
        public static IconDefinition SkillFlamingShotFireArrow => IconDefinitions.GetIcon(874);
        public static IconDefinition SkillHarpoonShotHookingPullingArrow => IconDefinitions.GetIcon(875);
        public static IconDefinition SkillKillshotBowRangedAttackSkull => IconDefinitions.GetIcon(876);
        public static IconDefinition SkillMultishotArrowsRangedAttack => IconDefinitions.GetIcon(877);
        public static IconDefinition SkillPoisonArrowBleedingShot => IconDefinitions.GetIcon(878);
        public static IconDefinition SkillStrikeAttackSwordSlashCleave => IconDefinitions.GetIcon(879);
        public static IconDefinition SkillTeethFangsBiteBeastVampireBloodLeechDamage => IconDefinitions.GetIcon(880);
        public static IconDefinition SkullDeathDeadBonesPirates => IconDefinitions.GetIcon(881);
        public static IconDefinition SkullDeathDeadSmall => IconDefinitions.GetIcon(882);
        public static IconDefinition SpellCursePentagramDarkMagicRitualSacrifice => IconDefinitions.GetIcon(883);
        public static IconDefinition SpellCursePentagramDarkMagicRitualSacrificeDevilDiablo => IconDefinitions.GetIcon(884);
        public static IconDefinition SpellMagicCircleRitualPentagram => IconDefinitions.GetIcon(885);
        public static IconDefinition SpellSkillMagicArcaneMissilesMultishot => IconDefinitions.GetIcon(886);
        public static IconDefinition SpellSkillMagicChainLightningLink => IconDefinitions.GetIcon(887);
        public static IconDefinition SpellSkillMagicExplosiveExplosion => IconDefinitions.GetIcon(888);
        public static IconDefinition SpellSkillMagicFireballFlameBolt => IconDefinitions.GetIcon(889);
        public static IconDefinition SpellSkillMagicIceHailstormBlizzardFrost => IconDefinitions.GetIcon(890);
        public static IconDefinition SpellSkillMeteoriteStrikeComet => IconDefinitions.GetIcon(891);
        public static IconDefinition StatAccuracyRangedTarget => IconDefinitions.GetIcon(892);
        public static IconDefinition StatAccuracyRangedTargetArrow => IconDefinitions.GetIcon(893);
        public static IconDefinition StatDexterityAgilityBootsMovementSpeed => IconDefinitions.GetIcon(894);
        public static IconDefinition StatDexterityAgilityBootsMovementSpeedSmall => IconDefinitions.GetIcon(895);
        public static IconDefinition StatHPHealthHeart => IconDefinitions.GetIcon(896);
        public static IconDefinition StatHPHealthHeartSmall => IconDefinitions.GetIcon(897);
        public static IconDefinition StatIntelligenceIntellectBrainWisdomThinkingIQ => IconDefinitions.GetIcon(898);
        public static IconDefinition StatIntelligenceIntellectBrainWisdomThinkingIQSmall => IconDefinitions.GetIcon(899);
        public static IconDefinition StatLuckFourLeafClover => IconDefinitions.GetIcon(900);
        public static IconDefinition StatLuckFourLeafClover2 => IconDefinitions.GetIcon(901);
        public static IconDefinition StatLuckFourLeafClover2Small => IconDefinitions.GetIcon(902);
        public static IconDefinition StatLuckFourLeafCloverSmall => IconDefinitions.GetIcon(903);
        public static IconDefinition StatLuckyHorseshoe => IconDefinitions.GetIcon(904);
        public static IconDefinition StatMagnetism => IconDefinitions.GetIcon(905);
        public static IconDefinition StatMPManaStar => IconDefinitions.GetIcon(906);
        public static IconDefinition StatMPManaStarSmall => IconDefinitions.GetIcon(907);
        public static IconDefinition StatPetPawAnimalHandlingTameBeastMastery => IconDefinitions.GetIcon(908);
        public static IconDefinition StatPetPawAnimalHandlingTameBeastMasterySmall => IconDefinitions.GetIcon(909);
        public static IconDefinition StatStrengthFistMeleeAttack => IconDefinitions.GetIcon(910);
        public static IconDefinition StatStrengthFistMeleeAttackSmall => IconDefinitions.GetIcon(911);
        public static IconDefinition TeleportationStone => IconDefinitions.GetIcon(912);
        public static IconDefinition TradeHandshakeDealExchange => IconDefinitions.GetIcon(913);
        public static IconDefinition TradeLibraScalesBalancedEvenFairLawJusticeJudge => IconDefinitions.GetIcon(914);
        public static IconDefinition TradeLibraScalesLeft => IconDefinitions.GetIcon(915);
        public static IconDefinition TradeLibraScalesRight => IconDefinitions.GetIcon(916);
    }

    public static class Software
    {
        public static IconDefinition BarcodeScan => IconDefinitions.GetIcon(917);
        public static IconDefinition BatteryPowerLevel => IconDefinitions.GetIcon(918);
        public static IconDefinition BatteryPowerLevel0Empty => IconDefinitions.GetIcon(919);
        public static IconDefinition BatteryPowerLevel1 => IconDefinitions.GetIcon(920);
        public static IconDefinition BatteryPowerLevel2 => IconDefinitions.GetIcon(921);
        public static IconDefinition BatteryPowerLevel3Full => IconDefinitions.GetIcon(922);
        public static IconDefinition BatteryPowerLevelCharging => IconDefinitions.GetIcon(923);
        public static IconDefinition BatteryPowerLevelNoneDisabled => IconDefinitions.GetIcon(924);
        public static IconDefinition BluetoothSignal0 => IconDefinitions.GetIcon(925);
        public static IconDefinition BluetoothSignal1 => IconDefinitions.GetIcon(926);
        public static IconDefinition BluetoothSignal2 => IconDefinitions.GetIcon(927);
        public static IconDefinition BluetoothSignalNoneDisconnected => IconDefinitions.GetIcon(928);
        public static IconDefinition BookmarkFlag => IconDefinitions.GetIcon(929);
        public static IconDefinition BugInsectCockroachErrorReport => IconDefinitions.GetIcon(930);
        public static IconDefinition Bytecode1010OnesZeroesProgramming => IconDefinitions.GetIcon(931);
        public static IconDefinition CalculatorAppMaths => IconDefinitions.GetIcon(932);
        public static IconDefinition CalendarDatesOrganizerMonth1 => IconDefinitions.GetIcon(933);
        public static IconDefinition CalendarDatesOrganizerMonth2 => IconDefinitions.GetIcon(934);
        public static IconDefinition CalendarDatesOrganizerMonth3 => IconDefinitions.GetIcon(935);
        public static IconDefinition CheckboxCheckmarkedYesDoneTodo => IconDefinitions.GetIcon(936);
        public static IconDefinition CheckboxCrossedNoTodo => IconDefinitions.GetIcon(937);
        public static IconDefinition CheckboxEmptyTodo => IconDefinitions.GetIcon(938);
        public static IconDefinition ClipbaordListFileCopyPaste => IconDefinitions.GetIcon(939);
        public static IconDefinition ClipboardTodoTasksDoneCheckmark => IconDefinitions.GetIcon(940);
        public static IconDefinition ClockTimeWait1 => IconDefinitions.GetIcon(941);
        public static IconDefinition ClockTimeWait2 => IconDefinitions.GetIcon(942);
        public static IconDefinition ClockTimeWaitAlarmSleepWakeUp => IconDefinitions.GetIcon(943);
        public static IconDefinition ClockTimeWaitChronometerTimerCountdown => IconDefinitions.GetIcon(944);
        public static IconDefinition ClockTimeWaitWristWatchWearableAccessory => IconDefinitions.GetIcon(945);
        public static IconDefinition CreditDebitCardPaymentCashMoneyShopping => IconDefinitions.GetIcon(946);
        public static IconDefinition DiscDiskCDDVDBluRayStorage1 => IconDefinitions.GetIcon(947);
        public static IconDefinition DiscDiskCDDVDBluRayStorage2 => IconDefinitions.GetIcon(948);
        public static IconDefinition EmailMailboxUnreadNewMessages => IconDefinitions.GetIcon(949);
        public static IconDefinition EmailMessageBurnDelete => IconDefinitions.GetIcon(950);
        public static IconDefinition EmailMessageDeleteCross => IconDefinitions.GetIcon(951);
        public static IconDefinition EmailMessageForwardSend => IconDefinitions.GetIcon(952);
        public static IconDefinition EmailMessageReadOpened => IconDefinitions.GetIcon(953);
        public static IconDefinition EmailMessageReadOpenedDocumentText => IconDefinitions.GetIcon(954);
        public static IconDefinition EmailMessageReplyReturn => IconDefinitions.GetIcon(955);
        public static IconDefinition EmailMessageSendPaperPlane => IconDefinitions.GetIcon(956);
        public static IconDefinition EmailMessageTrashBinJunkRubbishDelete => IconDefinitions.GetIcon(957);
        public static IconDefinition EmailMessageUnreadClosed => IconDefinitions.GetIcon(958);
        public static IconDefinition ExitQuitCrossoutButton => IconDefinitions.GetIcon(959);
        public static IconDefinition ExitQuitDoorwayButton => IconDefinitions.GetIcon(960);
        public static IconDefinition FileArchiveCompressedZIPRAR => IconDefinitions.GetIcon(961);
        public static IconDefinition FileDocumentPageArrowSendExport => IconDefinitions.GetIcon(962);
        public static IconDefinition FileDocumentPageArrowSendImport => IconDefinitions.GetIcon(963);
        public static IconDefinition FileDocumentPageBlank => IconDefinitions.GetIcon(964);
        public static IconDefinition FileDocumentPagePlusAddNew => IconDefinitions.GetIcon(965);
        public static IconDefinition FileDocumentPageTextWord => IconDefinitions.GetIcon(966);
        public static IconDefinition FileFolderArchiveCompressedZIPRAR => IconDefinitions.GetIcon(967);
        public static IconDefinition FileFolderDirectoryExplorer => IconDefinitions.GetIcon(968);
        public static IconDefinition FileFolderDirectoryExplorerOpen => IconDefinitions.GetIcon(969);
        public static IconDefinition FileFolderDirectoryExplorerPlusAddNew => IconDefinitions.GetIcon(970);
        public static IconDefinition FilterSortFunnel => IconDefinitions.GetIcon(971);
        public static IconDefinition FlashlightTorchIlluminationLighting => IconDefinitions.GetIcon(972);
        public static IconDefinition HardwareCalculatorMaths => IconDefinitions.GetIcon(973);
        public static IconDefinition HardwareCPUProcessorComputing => IconDefinitions.GetIcon(974);
        public static IconDefinition HardwareGraphicsCardGPUVideoRendering => IconDefinitions.GetIcon(975);
        public static IconDefinition HardwareKeyboardButtonKeyInput => IconDefinitions.GetIcon(976);
        public static IconDefinition HardwareKeyboardKeysTextInput => IconDefinitions.GetIcon(977);
        public static IconDefinition HardwareKeyboardTextInput => IconDefinitions.GetIcon(978);
        public static IconDefinition HardwareLaptopPCComputer => IconDefinitions.GetIcon(979);
        public static IconDefinition HardwareMobileSmartphone => IconDefinitions.GetIcon(980);
        public static IconDefinition HardwareMobileSmartphoneTouchscreenInput => IconDefinitions.GetIcon(981);
        public static IconDefinition HardwareMobileSmartphoneVibration => IconDefinitions.GetIcon(982);
        public static IconDefinition HardwareMonitorDisplayPCComputer => IconDefinitions.GetIcon(983);
        public static IconDefinition HardwareMouseClickInput => IconDefinitions.GetIcon(984);
        public static IconDefinition HardwarePCComputerTower => IconDefinitions.GetIcon(985);
        public static IconDefinition HardwarePrinterScannerFax1 => IconDefinitions.GetIcon(986);
        public static IconDefinition HardwarePrinterScannerFax2 => IconDefinitions.GetIcon(987);
        public static IconDefinition HardwareSIMCardESIMMobileConnection => IconDefinitions.GetIcon(988);
        public static IconDefinition HardwareStorageDiskDiscDriveHDDSSD => IconDefinitions.GetIcon(989);
        public static IconDefinition HardwareStorageSDCard => IconDefinitions.GetIcon(990);
        public static IconDefinition HardwareUSBCableConnector => IconDefinitions.GetIcon(991);
        public static IconDefinition HarwareRAMStickMemory => IconDefinitions.GetIcon(992);
        public static IconDefinition HourglassSandTimeWait => IconDefinitions.GetIcon(993);
        public static IconDefinition HourglassSandTimeWaitBottom => IconDefinitions.GetIcon(994);
        public static IconDefinition HourglassSandTimeWaitMiddle => IconDefinitions.GetIcon(995);
        public static IconDefinition HourglassSandTimeWaitTop => IconDefinitions.GetIcon(996);
        public static IconDefinition ImageFilePictureFramedPaintingLandscapePhotoDecoration => IconDefinitions.GetIcon(997);
        public static IconDefinition InternetDownloadFromCloud => IconDefinitions.GetIcon(998);
        public static IconDefinition InternetDownloadSaveToDisk => IconDefinitions.GetIcon(999);
        public static IconDefinition InternetUploadFromDisk => IconDefinitions.GetIcon(1000);
        public static IconDefinition InternetUploadToCloudStorage => IconDefinitions.GetIcon(1001);
        public static IconDefinition LightingBulbIdeaBrainstormingElectricityDimOff => IconDefinitions.GetIcon(1002);
        public static IconDefinition LightingBulbIdeaBrainstormingElectricityLitOn => IconDefinitions.GetIcon(1003);
        public static IconDefinition LinkChainShortcutCombo => IconDefinitions.GetIcon(1004);
        public static IconDefinition MagnifierZoomLookingMagnifyingGlass => IconDefinitions.GetIcon(1005);
        public static IconDefinition MagnifierZoomLookingMagnifyingGlassMinusOut => IconDefinitions.GetIcon(1006);
        public static IconDefinition MagnifierZoomLookingMagnifyingGlassPlusIn => IconDefinitions.GetIcon(1007);
        public static IconDefinition MobileCarrierSignal1 => IconDefinitions.GetIcon(1008);
        public static IconDefinition MobileCarrierSignal2 => IconDefinitions.GetIcon(1009);
        public static IconDefinition MobileCarrierSignal3 => IconDefinitions.GetIcon(1010);
        public static IconDefinition MobileCarrierSignal4Full => IconDefinitions.GetIcon(1011);
        public static IconDefinition MobileCarrierSignalNoneDisabled => IconDefinitions.GetIcon(1012);
        public static IconDefinition MonitorDisplayBrightnessSun => IconDefinitions.GetIcon(1013);
        public static IconDefinition MonitorDisplayContrast => IconDefinitions.GetIcon(1014);
        public static IconDefinition MouseCursorPointerBig => IconDefinitions.GetIcon(1015);
        public static IconDefinition MouseCursorPointerSmall => IconDefinitions.GetIcon(1016);
        public static IconDefinition NetworkCableInternetConnectionEthernetRJ45 => IconDefinitions.GetIcon(1017);
        public static IconDefinition NetworkFirewallProtection => IconDefinitions.GetIcon(1018);
        public static IconDefinition NetworkPortInternetConnectionEthernetRJ45 => IconDefinitions.GetIcon(1019);
        public static IconDefinition NetworkRouterWiFiWirelessInternetEthernetConnection => IconDefinitions.GetIcon(1020);
        public static IconDefinition NotepadWordpadTextEditor => IconDefinitions.GetIcon(1021);
        public static IconDefinition OptionsSettingsCogwheelGearMechanics => IconDefinitions.GetIcon(1022);
        public static IconDefinition OptionsSettingsSlidersKnobsAudio => IconDefinitions.GetIcon(1023);
        public static IconDefinition OptionsSettingsToolsMechanicsWrench => IconDefinitions.GetIcon(1024);
        public static IconDefinition OptionsSettingsToolsMechanicsWrenchBolt => IconDefinitions.GetIcon(1025);
        public static IconDefinition PackageBoxCrateArchiveClosedSealed => IconDefinitions.GetIcon(1026);
        public static IconDefinition PackageBoxCrateArchiveOpen => IconDefinitions.GetIcon(1027);
        public static IconDefinition PaperClipAttachmentFile => IconDefinitions.GetIcon(1028);
        public static IconDefinition PenPaperNotesEditText => IconDefinitions.GetIcon(1029);
        public static IconDefinition PinBoard1 => IconDefinitions.GetIcon(1030);
        public static IconDefinition PinBoard2 => IconDefinitions.GetIcon(1031);
        public static IconDefinition PlanetGeographyLocalizationGlobalLanguageTranslation1 => IconDefinitions.GetIcon(1032);
        public static IconDefinition PlanetGeographyLocalizationGlobalLanguageTranslation2 => IconDefinitions.GetIcon(1033);
        public static IconDefinition PlanetGeographyLocalizationGlobalLanguageTranslation3 => IconDefinitions.GetIcon(1034);
        public static IconDefinition PowerElectricityBatteryThunderLightningBoltZap => IconDefinitions.GetIcon(1035);
        public static IconDefinition PowerElectricityBatteryThunderLightningBoltZapDanger => IconDefinitions.GetIcon(1036);
        public static IconDefinition PowerPluggedCordElectricity => IconDefinitions.GetIcon(1037);
        public static IconDefinition QRCodeScanLarge => IconDefinitions.GetIcon(1038);
        public static IconDefinition QRCodeScanSmall => IconDefinitions.GetIcon(1039);
        public static IconDefinition SaveButtonFloppyDisk => IconDefinitions.GetIcon(1040);
        public static IconDefinition SaveButtonFloppyDiskPlusNewAs => IconDefinitions.GetIcon(1041);
        public static IconDefinition ShareButtonSocialMediaSendConnection1 => IconDefinitions.GetIcon(1042);
        public static IconDefinition ShareButtonSocialMediaSendConnection2 => IconDefinitions.GetIcon(1043);
        public static IconDefinition ShoppingBasket => IconDefinitions.GetIcon(1044);
        public static IconDefinition ShoppingCart => IconDefinitions.GetIcon(1045);
        public static IconDefinition ShoppingPurchaseReceiptPrices => IconDefinitions.GetIcon(1046);
        public static IconDefinition SignCopyrightAttributionIntellectualProperty => IconDefinitions.GetIcon(1047);
        public static IconDefinition SignCrossoutCancelForbiddenIllegal1 => IconDefinitions.GetIcon(1048);
        public static IconDefinition SignCrossoutCancelForbiddenIllegal2 => IconDefinitions.GetIcon(1049);
        public static IconDefinition SignRegisteredTrademarkRights => IconDefinitions.GetIcon(1050);
        public static IconDefinition SignsCheckmarkCheckboxTickedTodo => IconDefinitions.GetIcon(1051);
        public static IconDefinition SignsMathsDivisionDivideFraction => IconDefinitions.GetIcon(1052);
        public static IconDefinition SignsMathsMinusSubtractDrawbackRemoveDeleteDash => IconDefinitions.GetIcon(1053);
        public static IconDefinition SignsMathsMultiplicationXCrossoutCheckmarkCancel => IconDefinitions.GetIcon(1054);
        public static IconDefinition SignsMathsPlusAdditionBonusAddNew => IconDefinitions.GetIcon(1055);
        public static IconDefinition SignsMathsSquareRoot => IconDefinitions.GetIcon(1056);
        public static IconDefinition SpeechBubbleALanguageLocalization => IconDefinitions.GetIcon(1057);
        public static IconDefinition SpeechBubbleExclaimationMarkQuestNew => IconDefinitions.GetIcon(1058);
        public static IconDefinition SpeechBubbleForeignLanguageTranslationLocalization => IconDefinitions.GetIcon(1059);
        public static IconDefinition SpeechBubbleInformationGuideTutorial => IconDefinitions.GetIcon(1060);
        public static IconDefinition SpeechBubbleQuestionMarkQuestReturnFinished => IconDefinitions.GetIcon(1061);
        public static IconDefinition SpeechBubbleThreeDotsDialogue => IconDefinitions.GetIcon(1062);
        public static IconDefinition StatisticsStatsGraphsBars => IconDefinitions.GetIcon(1063);
        public static IconDefinition StatisticsStatsGraphsGrowth => IconDefinitions.GetIcon(1064);
        public static IconDefinition StorageDrivesDiscsDisksServer1 => IconDefinitions.GetIcon(1065);
        public static IconDefinition StorageDrivesDiscsDisksServer2 => IconDefinitions.GetIcon(1066);
        public static IconDefinition TelephoneCallHandset => IconDefinitions.GetIcon(1067);
        public static IconDefinition TelephoneCallHandsetSignalNoneDisabledHangup => IconDefinitions.GetIcon(1068);
        public static IconDefinition TelephoneCallHandsetSignalRinging => IconDefinitions.GetIcon(1069);
        public static IconDefinition TelephoneOldStationary1 => IconDefinitions.GetIcon(1070);
        public static IconDefinition TelephoneOldStationary2 => IconDefinitions.GetIcon(1071);
        public static IconDefinition TerminalWindowCMDCommandLineDevelopmentCodeProgramming => IconDefinitions.GetIcon(1072);
        public static IconDefinition TextDocumentCreditsRollAttributions => IconDefinitions.GetIcon(1073);
        public static IconDefinition TrashcanGarbageBinRubbishDeleteErase1 => IconDefinitions.GetIcon(1074);
        public static IconDefinition TrashcanGarbageBinRubbishDeleteErase2 => IconDefinitions.GetIcon(1075);
        public static IconDefinition WarningSignCircleCrossoutErrorBugCrash => IconDefinitions.GetIcon(1076);
        public static IconDefinition WarningSignCircleExclaimationMarkError => IconDefinitions.GetIcon(1077);
        public static IconDefinition WarningSignCircleInformationHelp => IconDefinitions.GetIcon(1078);
        public static IconDefinition WarningSignCircleQuestionMarkHelp => IconDefinitions.GetIcon(1079);
        public static IconDefinition WarningSignTriangleExclaimationMarkError => IconDefinitions.GetIcon(1080);
        public static IconDefinition WiFiWirelessSignal1 => IconDefinitions.GetIcon(1081);
        public static IconDefinition WiFiWirelessSignal2 => IconDefinitions.GetIcon(1082);
        public static IconDefinition WiFiWirelessSignal3 => IconDefinitions.GetIcon(1083);
        public static IconDefinition WiFiWirelessSignalNoneDisabled => IconDefinitions.GetIcon(1084);
        public static IconDefinition WindowFullscreenModeSelect1 => IconDefinitions.GetIcon(1085);
        public static IconDefinition WindowFullscreenModeSelect2 => IconDefinitions.GetIcon(1086);
        public static IconDefinition WindowMaximizeButton1 => IconDefinitions.GetIcon(1087);
        public static IconDefinition WindowMaximizeButton2 => IconDefinitions.GetIcon(1088);
        public static IconDefinition WindowMinimizeButton => IconDefinitions.GetIcon(1089);
        public static IconDefinition WindowedModeFloatingMaximize => IconDefinitions.GetIcon(1090);
        public static IconDefinition WindowedModeFloatingMinimize1 => IconDefinitions.GetIcon(1091);
        public static IconDefinition WindowedModeFloatingMinimize2 => IconDefinitions.GetIcon(1092);
    }

    public static class Sports
    {
        public static IconDefinition AmericanFootballRugby => IconDefinitions.GetIcon(1093);
        public static IconDefinition AmericanFootballRugbyHelmet => IconDefinitions.GetIcon(1094);
        public static IconDefinition BadmintonShuttlecock => IconDefinitions.GetIcon(1095);
        public static IconDefinition Baseball => IconDefinitions.GetIcon(1096);
        public static IconDefinition BaseballBat => IconDefinitions.GetIcon(1097);
        public static IconDefinition Basketball => IconDefinitions.GetIcon(1098);
        public static IconDefinition BasketballHoop => IconDefinitions.GetIcon(1099);
        public static IconDefinition BicycleBikeRiding => IconDefinitions.GetIcon(1100);
        public static IconDefinition BilliardsSnooker8EightBall => IconDefinitions.GetIcon(1101);
        public static IconDefinition BilliardsSnookerCueBallBlankWhite => IconDefinitions.GetIcon(1102);
        public static IconDefinition BowlingBall => IconDefinitions.GetIcon(1103);
        public static IconDefinition BowlingPin => IconDefinitions.GetIcon(1104);
        public static IconDefinition BowlingPins => IconDefinitions.GetIcon(1105);
        public static IconDefinition BoxingGlove => IconDefinitions.GetIcon(1106);
        public static IconDefinition DartsThrownWeapon => IconDefinitions.GetIcon(1107);
        public static IconDefinition FitnessDumbbellWeights1 => IconDefinitions.GetIcon(1108);
        public static IconDefinition FitnessDumbbellWeights2 => IconDefinitions.GetIcon(1109);
        public static IconDefinition FitnessKettlebellWeight => IconDefinitions.GetIcon(1110);
        public static IconDefinition FootballRefereeShirt => IconDefinitions.GetIcon(1111);
        public static IconDefinition FootballSoccer => IconDefinitions.GetIcon(1112);
        public static IconDefinition FootballSoccerGateGoal => IconDefinitions.GetIcon(1113);
        public static IconDefinition GolfHoleFlag => IconDefinitions.GetIcon(1114);
        public static IconDefinition GolfTeeBall => IconDefinitions.GetIcon(1115);
        public static IconDefinition IceHockey => IconDefinitions.GetIcon(1116);
        public static IconDefinition IceSkatingSkates => IconDefinitions.GetIcon(1117);
        public static IconDefinition MartialArtsBeltKarateTaekwondo => IconDefinitions.GetIcon(1118);
        public static IconDefinition NetTennisVolleyballBadminton => IconDefinitions.GetIcon(1119);
        public static IconDefinition RacingFinishLine => IconDefinitions.GetIcon(1120);
        public static IconDefinition RacingStartFlag => IconDefinitions.GetIcon(1121);
        public static IconDefinition SkateboardSkating => IconDefinitions.GetIcon(1122);
        public static IconDefinition Ski => IconDefinitions.GetIcon(1123);
        public static IconDefinition TableTennisRacket => IconDefinitions.GetIcon(1124);
        public static IconDefinition TennisBadmintonRacket => IconDefinitions.GetIcon(1125);
        public static IconDefinition TennisBall => IconDefinitions.GetIcon(1126);
        public static IconDefinition Volleyball => IconDefinitions.GetIcon(1127);
        public static IconDefinition WinnerAwardCupAchievementTrophy => IconDefinitions.GetIcon(1128);
        public static IconDefinition WinnerAwardCupAchievementTrophy1stFirstPlace => IconDefinitions.GetIcon(1129);
        public static IconDefinition WinnerAwardCupAchievementTrophy2ndSecondPlace => IconDefinitions.GetIcon(1130);
        public static IconDefinition WinnerAwardCupAchievementTrophy3rdThirdPlace => IconDefinitions.GetIcon(1131);
        public static IconDefinition WinnerAwardMedal => IconDefinitions.GetIcon(1132);
        public static IconDefinition WinnerAwardMedal1stFirstPlaceGold => IconDefinitions.GetIcon(1133);
        public static IconDefinition WinnerAwardMedal2ndSecondPlaceSilver => IconDefinitions.GetIcon(1134);
        public static IconDefinition WinnerAwardMedal3rdThirdPlaceBronze => IconDefinitions.GetIcon(1135);
        public static IconDefinition WinnerTop3PlacementLadder => IconDefinitions.GetIcon(1136);
    }

    public static class ToolsCrafting
    {
        public static IconDefinition ArchaeologyBrush => IconDefinitions.GetIcon(1137);
        public static IconDefinition ArchaeologyGreekRuinsColumn => IconDefinitions.GetIcon(1138);
        public static IconDefinition ArchaeologyUrnPot => IconDefinitions.GetIcon(1139);
        public static IconDefinition BasketForaging => IconDefinitions.GetIcon(1140);
        public static IconDefinition Beekeeping => IconDefinitions.GetIcon(1141);
        public static IconDefinition BeekeepingHive => IconDefinitions.GetIcon(1142);
        public static IconDefinition BeekeepingHiveWild => IconDefinitions.GetIcon(1143);
        public static IconDefinition BeekeepingHoneyDipperSpoon => IconDefinitions.GetIcon(1144);
        public static IconDefinition BeekeepingHoneyJarJamFood => IconDefinitions.GetIcon(1145);
        public static IconDefinition BeekeepingWax => IconDefinitions.GetIcon(1146);
        public static IconDefinition BeekeepingWaxSmall => IconDefinitions.GetIcon(1147);
        public static IconDefinition Binoculars => IconDefinitions.GetIcon(1148);
        public static IconDefinition BinocularsTelescope => IconDefinitions.GetIcon(1149);
        public static IconDefinition BinocularsTelescopeStand => IconDefinitions.GetIcon(1150);
        public static IconDefinition BoneSkeletonRemainsBig => IconDefinitions.GetIcon(1151);
        public static IconDefinition BoneSkeletonRemainsSmall => IconDefinitions.GetIcon(1152);
        public static IconDefinition BooksLibrary => IconDefinitions.GetIcon(1153);
        public static IconDefinition BooksManualCodexInstructionsTutorialDocumentation => IconDefinitions.GetIcon(1154);
        public static IconDefinition BooksManualDocumentationReading => IconDefinitions.GetIcon(1155);
        public static IconDefinition BooksPileLibraryReading => IconDefinitions.GetIcon(1156);
        public static IconDefinition BooksScrollPaperDocument => IconDefinitions.GetIcon(1157);
        public static IconDefinition BoxCrateShipping => IconDefinitions.GetIcon(1158);
        public static IconDefinition BroomSweepingCleaning => IconDefinitions.GetIcon(1159);
        public static IconDefinition Bucket => IconDefinitions.GetIcon(1160);
        public static IconDefinition CagePrisonBars => IconDefinitions.GetIcon(1161);
        public static IconDefinition CagePrisonBarsFence => IconDefinitions.GetIcon(1162);
        public static IconDefinition CagePrisonBarsLocked => IconDefinitions.GetIcon(1163);
        public static IconDefinition ChestLockedLoot => IconDefinitions.GetIcon(1164);
        public static IconDefinition ChestLockedLoot2 => IconDefinitions.GetIcon(1165);
        public static IconDefinition ChestLockedLoot3 => IconDefinitions.GetIcon(1166);
        public static IconDefinition ChestLockedLoot4 => IconDefinitions.GetIcon(1167);
        public static IconDefinition Chisel => IconDefinitions.GetIcon(1168);
        public static IconDefinition DiggingShovel => IconDefinitions.GetIcon(1169);
        public static IconDefinition FarmingHoe => IconDefinitions.GetIcon(1170);
        public static IconDefinition FarmingPitchfork => IconDefinitions.GetIcon(1171);
        public static IconDefinition FarmingPlantCrop => IconDefinitions.GetIcon(1172);
        public static IconDefinition FarmingScytheReap => IconDefinitions.GetIcon(1173);
        public static IconDefinition FarmingWateringCan => IconDefinitions.GetIcon(1174);
        public static IconDefinition FishingBig => IconDefinitions.GetIcon(1175);
        public static IconDefinition FishingHarpoonSpear => IconDefinitions.GetIcon(1176);
        public static IconDefinition FishingRod => IconDefinitions.GetIcon(1177);
        public static IconDefinition FishingRodHook => IconDefinitions.GetIcon(1178);
        public static IconDefinition FishingSmall => IconDefinitions.GetIcon(1179);
        public static IconDefinition GraphicDesignEraser => IconDefinitions.GetIcon(1180);
        public static IconDefinition GraphicDesignEyedropperColorPicker => IconDefinitions.GetIcon(1181);
        public static IconDefinition GraphicDesignFontTextLigatures => IconDefinitions.GetIcon(1182);
        public static IconDefinition GraphicDesignFontTextTypingA => IconDefinitions.GetIcon(1183);
        public static IconDefinition GraphicDesignFontTextTypingT => IconDefinitions.GetIcon(1184);
        public static IconDefinition GraphicDesignGradient => IconDefinitions.GetIcon(1185);
        public static IconDefinition GraphicDesignLineDraw => IconDefinitions.GetIcon(1186);
        public static IconDefinition GraphicDesignMeasurementCompassCircleDrawing => IconDefinitions.GetIcon(1187);
        public static IconDefinition GraphicDesignMeasurementRuler => IconDefinitions.GetIcon(1188);
        public static IconDefinition GraphicDesignMeasurementTriangleRuler => IconDefinitions.GetIcon(1189);
        public static IconDefinition GraphicDesignPaintBucketFill => IconDefinitions.GetIcon(1190);
        public static IconDefinition GraphicDesignPaintColorPalette => IconDefinitions.GetIcon(1191);
        public static IconDefinition GraphicDesignPaintbrush => IconDefinitions.GetIcon(1192);
        public static IconDefinition GraphicDesignPenInkBallpointWriting => IconDefinitions.GetIcon(1193);
        public static IconDefinition GraphicDesignPenVectorPath => IconDefinitions.GetIcon(1194);
        public static IconDefinition GraphicDesignPencil => IconDefinitions.GetIcon(1195);
        public static IconDefinition GraphicDesignSelectionCircleOval => IconDefinitions.GetIcon(1196);
        public static IconDefinition GraphicDesignSelectionLassoFreeform => IconDefinitions.GetIcon(1197);
        public static IconDefinition GraphicDesignSelectionLassoPolygonal => IconDefinitions.GetIcon(1198);
        public static IconDefinition GraphicDesignSelectionMagicWand => IconDefinitions.GetIcon(1199);
        public static IconDefinition GraphicDesignSelectionRectangle => IconDefinitions.GetIcon(1200);
        public static IconDefinition GraphicDesignShapesCircle => IconDefinitions.GetIcon(1201);
        public static IconDefinition GraphicDesignShapesCircleFilled => IconDefinitions.GetIcon(1202);
        public static IconDefinition GraphicDesignShapesCircleOutlined => IconDefinitions.GetIcon(1203);
        public static IconDefinition GraphicDesignShapesHexagon => IconDefinitions.GetIcon(1204);
        public static IconDefinition GraphicDesignShapesHexagonFilled => IconDefinitions.GetIcon(1205);
        public static IconDefinition GraphicDesignShapesHexagonOutlined => IconDefinitions.GetIcon(1206);
        public static IconDefinition GraphicDesignShapesOctagon => IconDefinitions.GetIcon(1207);
        public static IconDefinition GraphicDesignShapesOctagonFilled => IconDefinitions.GetIcon(1208);
        public static IconDefinition GraphicDesignShapesOctagonOutlined => IconDefinitions.GetIcon(1209);
        public static IconDefinition GraphicDesignShapesParallelogram => IconDefinitions.GetIcon(1210);
        public static IconDefinition GraphicDesignShapesParallelogramFilled => IconDefinitions.GetIcon(1211);
        public static IconDefinition GraphicDesignShapesParallelogramOutlined => IconDefinitions.GetIcon(1212);
        public static IconDefinition GraphicDesignShapesPolygon => IconDefinitions.GetIcon(1213);
        public static IconDefinition GraphicDesignShapesPolygonFilled => IconDefinitions.GetIcon(1214);
        public static IconDefinition GraphicDesignShapesPolygonOutlined => IconDefinitions.GetIcon(1215);
        public static IconDefinition GraphicDesignShapesRhombus => IconDefinitions.GetIcon(1216);
        public static IconDefinition GraphicDesignShapesRhombusFilled => IconDefinitions.GetIcon(1217);
        public static IconDefinition GraphicDesignShapesRhombusOutlined => IconDefinitions.GetIcon(1218);
        public static IconDefinition GraphicDesignShapesSquare => IconDefinitions.GetIcon(1219);
        public static IconDefinition GraphicDesignShapesSquareFilled => IconDefinitions.GetIcon(1220);
        public static IconDefinition GraphicDesignShapesSquareOutlined => IconDefinitions.GetIcon(1221);
        public static IconDefinition GraphicDesignShapesTrapezoid => IconDefinitions.GetIcon(1222);
        public static IconDefinition GraphicDesignShapesTrapezoidFilled => IconDefinitions.GetIcon(1223);
        public static IconDefinition GraphicDesignShapesTrapezoidOutlined => IconDefinitions.GetIcon(1224);
        public static IconDefinition GraphicDesignShapesTriangle => IconDefinitions.GetIcon(1225);
        public static IconDefinition GraphicDesignShapesTriangleFilled => IconDefinitions.GetIcon(1226);
        public static IconDefinition GraphicDesignShapesTriangleOutlined => IconDefinitions.GetIcon(1227);
        public static IconDefinition GraphicDesignSprayPaintCanGraffiti => IconDefinitions.GetIcon(1228);
        public static IconDefinition GraphicDesignVectorPathEditNodes => IconDefinitions.GetIcon(1229);
        public static IconDefinition GrapplingHook => IconDefinitions.GetIcon(1230);
        public static IconDefinition JointsBolt => IconDefinitions.GetIcon(1231);
        public static IconDefinition JointsNail => IconDefinitions.GetIcon(1232);
        public static IconDefinition JointsNut => IconDefinitions.GetIcon(1233);
        public static IconDefinition JointsScrew => IconDefinitions.GetIcon(1234);
        public static IconDefinition KeyUnlock1 => IconDefinitions.GetIcon(1235);
        public static IconDefinition KeyUnlock2 => IconDefinitions.GetIcon(1236);
        public static IconDefinition KeyUnlock3 => IconDefinitions.GetIcon(1237);
        public static IconDefinition KeyUnlock4 => IconDefinitions.GetIcon(1238);
        public static IconDefinition LeatherworkingHideTanningMaterials => IconDefinitions.GetIcon(1239);
        public static IconDefinition MiningPickaxe => IconDefinitions.GetIcon(1240);
        public static IconDefinition MortarAndPestle => IconDefinitions.GetIcon(1241);
        public static IconDefinition MortarAndPestleHerbalismHerbalMedicine => IconDefinitions.GetIcon(1242);
        public static IconDefinition Newspaper => IconDefinitions.GetIcon(1243);
        public static IconDefinition NewspaperScroll => IconDefinitions.GetIcon(1244);
        public static IconDefinition Padlock => IconDefinitions.GetIcon(1245);
        public static IconDefinition PadlockLocked => IconDefinitions.GetIcon(1246);
        public static IconDefinition PadlockUnlocked1 => IconDefinitions.GetIcon(1247);
        public static IconDefinition PadlockUnlocked2 => IconDefinitions.GetIcon(1248);
        public static IconDefinition PaintRoller => IconDefinitions.GetIcon(1249);
        public static IconDefinition PaintingCanvasArtExhibition => IconDefinitions.GetIcon(1250);
        public static IconDefinition ProfessionFarmingSickleCropsWheatFood => IconDefinitions.GetIcon(1251);
        public static IconDefinition ProfessionHuntingBowMeatGame => IconDefinitions.GetIcon(1252);
        public static IconDefinition ProfessionMiningOreRocksStoneGoldPickaxe => IconDefinitions.GetIcon(1253);
        public static IconDefinition ProfessionWoodcuttingLumberTreesWoodChoppingAxeHatchet => IconDefinitions.GetIcon(1254);
        public static IconDefinition RoseFlowerDecoration => IconDefinitions.GetIcon(1255);
        public static IconDefinition Screwdriver => IconDefinitions.GetIcon(1256);
        public static IconDefinition SewerPipesBend1 => IconDefinitions.GetIcon(1257);
        public static IconDefinition SewerPipesBend2 => IconDefinitions.GetIcon(1258);
        public static IconDefinition SewerPipesBend3 => IconDefinitions.GetIcon(1259);
        public static IconDefinition SewerPipesBend4 => IconDefinitions.GetIcon(1260);
        public static IconDefinition SewerPipesCrossed1 => IconDefinitions.GetIcon(1261);
        public static IconDefinition SewerPipesCrossed2 => IconDefinitions.GetIcon(1262);
        public static IconDefinition SewerPipesHorizontal => IconDefinitions.GetIcon(1263);
        public static IconDefinition SewerPipesValvePort => IconDefinitions.GetIcon(1264);
        public static IconDefinition SewerPipesValveWheel1 => IconDefinitions.GetIcon(1265);
        public static IconDefinition SewerPipesValveWheel2 => IconDefinitions.GetIcon(1266);
        public static IconDefinition SewerPipesVertical => IconDefinitions.GetIcon(1267);
        public static IconDefinition SmithingAnvil => IconDefinitions.GetIcon(1268);
        public static IconDefinition SmithingAnvilHammer => IconDefinitions.GetIcon(1269);
        public static IconDefinition SmithingForgeBellows => IconDefinitions.GetIcon(1270);
        public static IconDefinition SmithingForgeSmelter => IconDefinitions.GetIcon(1271);
        public static IconDefinition SmithingForgeTongs => IconDefinitions.GetIcon(1272);
        public static IconDefinition SmithingHammer => IconDefinitions.GetIcon(1273);
        public static IconDefinition SmithingMetalBarsMaterials => IconDefinitions.GetIcon(1274);
        public static IconDefinition SunflowerOilCrop => IconDefinitions.GetIcon(1275);
        public static IconDefinition SwitchBlade => IconDefinitions.GetIcon(1276);
        public static IconDefinition TailoringClothSewingMaterials => IconDefinitions.GetIcon(1277);
        public static IconDefinition TailoringKnittingWoolThreadMaterials => IconDefinitions.GetIcon(1278);
        public static IconDefinition TailoringSewingNeedleThread => IconDefinitions.GetIcon(1279);
        public static IconDefinition TailoringSewingThread => IconDefinitions.GetIcon(1280);
        public static IconDefinition TrowelBrickLaying => IconDefinitions.GetIcon(1281);
        public static IconDefinition WaxCandleFlameLighting => IconDefinitions.GetIcon(1282);
        public static IconDefinition WaxCandleFlameLightingHolder => IconDefinitions.GetIcon(1283);
        public static IconDefinition WheelbarrowHandCart1 => IconDefinitions.GetIcon(1284);
        public static IconDefinition WheelbarrowHandCart2 => IconDefinitions.GetIcon(1285);
        public static IconDefinition WoodcuttingAxeHatchetLumberjack => IconDefinitions.GetIcon(1286);
        public static IconDefinition WoodcuttingPlankMaterials => IconDefinitions.GetIcon(1287);
        public static IconDefinition WoodcuttingSawLumberjack => IconDefinitions.GetIcon(1288);
        public static IconDefinition WoodcuttingTreeLogMaterials => IconDefinitions.GetIcon(1289);
        public static IconDefinition WoodcuttingTreeStump => IconDefinitions.GetIcon(1290);
        public static IconDefinition Wrench => IconDefinitions.GetIcon(1291);
        public static IconDefinition WrenchMechanics => IconDefinitions.GetIcon(1292);
        public static IconDefinition WritingInkwell => IconDefinitions.GetIcon(1293);
        public static IconDefinition WritingParchmentScrollDocument => IconDefinitions.GetIcon(1294);
        public static IconDefinition WritingParchmentScrollDocumentQuillPen => IconDefinitions.GetIcon(1295);
        public static IconDefinition WritingParchmentScrollDocumentSealed => IconDefinitions.GetIcon(1296);
        public static IconDefinition WritingPenQuillFeather => IconDefinitions.GetIcon(1297);
        public static IconDefinition WritingPenQuillFeatherInkwell => IconDefinitions.GetIcon(1298);
    }

    public static class Travel
    {
        public static IconDefinition AirBalloon => IconDefinitions.GetIcon(1299);
        public static IconDefinition AirConditionerFansVentilation => IconDefinitions.GetIcon(1300);
        public static IconDefinition AirplaneAirportWindSocks => IconDefinitions.GetIcon(1301);
        public static IconDefinition BabySmallChildren => IconDefinitions.GetIcon(1302);
        public static IconDefinition BackpackBagBedroll => IconDefinitions.GetIcon(1303);
        public static IconDefinition BackpackBagPouchSmall => IconDefinitions.GetIcon(1304);
        public static IconDefinition BackpackBagSchool => IconDefinitions.GetIcon(1305);
        public static IconDefinition BagLuggageZipperArchive => IconDefinitions.GetIcon(1306);
        public static IconDefinition BagSuitcase => IconDefinitions.GetIcon(1307);
        public static IconDefinition BaggageSuitcaseLuggage => IconDefinitions.GetIcon(1308);
        public static IconDefinition BellAlarmAlertDisaster => IconDefinitions.GetIcon(1309);
        public static IconDefinition BellHandleTownCrierNews => IconDefinitions.GetIcon(1310);
        public static IconDefinition BellHotelDeskReception => IconDefinitions.GetIcon(1311);
        public static IconDefinition BellNotificationRinging => IconDefinitions.GetIcon(1312);
        public static IconDefinition Bridge1 => IconDefinitions.GetIcon(1313);
        public static IconDefinition Bridge2 => IconDefinitions.GetIcon(1314);
        public static IconDefinition Bridge3 => IconDefinitions.GetIcon(1315);
        public static IconDefinition Bridge4Suspension => IconDefinitions.GetIcon(1316);
        public static IconDefinition Bridge5 => IconDefinitions.GetIcon(1317);
        public static IconDefinition CarDrivingSpeedometerGraph => IconDefinitions.GetIcon(1318);
        public static IconDefinition CarDrivingSteeringWheel => IconDefinitions.GetIcon(1319);
        public static IconDefinition CarDrivingWheelsTiresTyres => IconDefinitions.GetIcon(1320);
        public static IconDefinition CarVeichleAccumulatorBattery => IconDefinitions.GetIcon(1321);
        public static IconDefinition CarVeichleEngine => IconDefinitions.GetIcon(1322);
        public static IconDefinition CarVeichleFuelGasBenzine => IconDefinitions.GetIcon(1323);
        public static IconDefinition CarVeichleGearshiftStick => IconDefinitions.GetIcon(1324);
        public static IconDefinition CaravanCarriageCart => IconDefinitions.GetIcon(1325);
        public static IconDefinition CarriageCart => IconDefinitions.GetIcon(1326);
        public static IconDefinition CigaretteElectronicVapeSmoking => IconDefinitions.GetIcon(1327);
        public static IconDefinition CigaretteTobacoSmoking => IconDefinitions.GetIcon(1328);
        public static IconDefinition ConstructionBricksWall => IconDefinitions.GetIcon(1329);
        public static IconDefinition ConstructionBricksWallBig1 => IconDefinitions.GetIcon(1330);
        public static IconDefinition ConstructionBricksWallBig2 => IconDefinitions.GetIcon(1331);
        public static IconDefinition ConstructionCraneBuilding => IconDefinitions.GetIcon(1332);
        public static IconDefinition ConstructionCraneHookBuilding => IconDefinitions.GetIcon(1333);
        public static IconDefinition ConstructionRoadblockCone => IconDefinitions.GetIcon(1334);
        public static IconDefinition ConstructionRoadblockSign => IconDefinitions.GetIcon(1335);
        public static IconDefinition ElevatorEscalatorUpDown => IconDefinitions.GetIcon(1336);
        public static IconDefinition FootstepTracks => IconDefinitions.GetIcon(1337);
        public static IconDefinition FootstepsShoesTracks => IconDefinitions.GetIcon(1338);
        public static IconDefinition GasStationRefuel => IconDefinitions.GetIcon(1339);
        public static IconDefinition HikingMountainWalkHike => IconDefinitions.GetIcon(1340);
        public static IconDefinition HorseRiding => IconDefinitions.GetIcon(1341);
        public static IconDefinition HorsebackRidingSaddle => IconDefinitions.GetIcon(1342);
        public static IconDefinition MiningMinecart => IconDefinitions.GetIcon(1343);
        public static IconDefinition MiningMinecartFullGoldOreGemstones => IconDefinitions.GetIcon(1344);
        public static IconDefinition MiningMinecartSmall => IconDefinitions.GetIcon(1345);
        public static IconDefinition MiningMinecartSmallFullGoldOreGemstones => IconDefinitions.GetIcon(1346);
        public static IconDefinition PersonManMaleWCToilet => IconDefinitions.GetIcon(1347);
        public static IconDefinition PersonManSingle => IconDefinitions.GetIcon(1348);
        public static IconDefinition PersonPeopleThree => IconDefinitions.GetIcon(1349);
        public static IconDefinition PersonPeopleTwo => IconDefinitions.GetIcon(1350);
        public static IconDefinition PersonPlayerCharacterSingle => IconDefinitions.GetIcon(1351);
        public static IconDefinition PersonPlayerCharacterThreePeopleMultiplayer => IconDefinitions.GetIcon(1352);
        public static IconDefinition PersonPlayerCharactersPeopleTwoCoopMultiplayer => IconDefinitions.GetIcon(1353);
        public static IconDefinition PersonWheelchairAccessiblitySpecialWCToilet => IconDefinitions.GetIcon(1354);
        public static IconDefinition PersonWomanLadyFemaleWCToilet => IconDefinitions.GetIcon(1355);
        public static IconDefinition PetrolOilBarrelFuel => IconDefinitions.GetIcon(1356);
        public static IconDefinition PlanetRingSpace => IconDefinitions.GetIcon(1357);
        public static IconDefinition PlanetRingSpace2 => IconDefinitions.GetIcon(1358);
        public static IconDefinition RailroadTrainRailsBig => IconDefinitions.GetIcon(1359);
        public static IconDefinition RailroadTrainRailsSmall => IconDefinitions.GetIcon(1360);
        public static IconDefinition RailroadTrainRailsSmallBendTurn => IconDefinitions.GetIcon(1361);
        public static IconDefinition RailroadTrainRailsTunnel => IconDefinitions.GetIcon(1362);
        public static IconDefinition RatingStars1 => IconDefinitions.GetIcon(1363);
        public static IconDefinition RatingStars2 => IconDefinitions.GetIcon(1364);
        public static IconDefinition RatingStars3 => IconDefinitions.GetIcon(1365);
        public static IconDefinition RatingStars4 => IconDefinitions.GetIcon(1366);
        public static IconDefinition RatingStars5 => IconDefinitions.GetIcon(1367);
        public static IconDefinition RoadwayHioghwayBridge => IconDefinitions.GetIcon(1368);
        public static IconDefinition RoadwayStraight => IconDefinitions.GetIcon(1369);
        public static IconDefinition RoadwayTunnel => IconDefinitions.GetIcon(1370);
        public static IconDefinition RoadwayTunnel2 => IconDefinitions.GetIcon(1371);
        public static IconDefinition RoadwayTurnCornerCurve => IconDefinitions.GetIcon(1372);
        public static IconDefinition ShipAnchorNavy => IconDefinitions.GetIcon(1373);
        public static IconDefinition ShipDock => IconDefinitions.GetIcon(1374);
        public static IconDefinition ShipFishingBoat => IconDefinitions.GetIcon(1375);
        public static IconDefinition ShipMedievalCaravel => IconDefinitions.GetIcon(1376);
        public static IconDefinition ShipMedievalGalleon => IconDefinitions.GetIcon(1377);
        public static IconDefinition ShipMedievalVikingRaiding => IconDefinitions.GetIcon(1378);
        public static IconDefinition ShipModern1 => IconDefinitions.GetIcon(1379);
        public static IconDefinition ShipModern2 => IconDefinitions.GetIcon(1380);
        public static IconDefinition ShipPirateFlag => IconDefinitions.GetIcon(1381);
        public static IconDefinition ShipPirateFlagBlack => IconDefinitions.GetIcon(1382);
        public static IconDefinition ShipPirateHook => IconDefinitions.GetIcon(1383);
        public static IconDefinition ShipSailingBoat => IconDefinitions.GetIcon(1384);
        public static IconDefinition ShipSailingLifebuoySafetyRescue => IconDefinitions.GetIcon(1385);
        public static IconDefinition ShipSailingWheel => IconDefinitions.GetIcon(1386);
        public static IconDefinition ShipSextantNavigation => IconDefinitions.GetIcon(1387);
        public static IconDefinition SignParking => IconDefinitions.GetIcon(1388);
        public static IconDefinition SignStop => IconDefinitions.GetIcon(1389);
        public static IconDefinition SpaceshipJetShooter => IconDefinitions.GetIcon(1390);
        public static IconDefinition TaxiCabCar => IconDefinitions.GetIcon(1391);
        public static IconDefinition TrafficLights => IconDefinitions.GetIcon(1392);
        public static IconDefinition TrafficLightsAll => IconDefinitions.GetIcon(1393);
        public static IconDefinition TrafficLightsGreen => IconDefinitions.GetIcon(1394);
        public static IconDefinition TrafficLightsRed => IconDefinitions.GetIcon(1395);
        public static IconDefinition TrafficLightsRedYellowOrange => IconDefinitions.GetIcon(1396);
        public static IconDefinition TrafficLightsYellowOrange => IconDefinitions.GetIcon(1397);
        public static IconDefinition UFOAlienSpaceship => IconDefinitions.GetIcon(1398);
        public static IconDefinition VeichleAirplaneFlight => IconDefinitions.GetIcon(1399);
        public static IconDefinition VeichleBus1 => IconDefinitions.GetIcon(1400);
        public static IconDefinition VeichleBus2 => IconDefinitions.GetIcon(1401);
        public static IconDefinition VeichleCar1 => IconDefinitions.GetIcon(1402);
        public static IconDefinition VeichleCar2 => IconDefinitions.GetIcon(1403);
        public static IconDefinition VeichleTrainLocomotiveSteamEngineRailroad1 => IconDefinitions.GetIcon(1404);
        public static IconDefinition VeichleTrainLocomotiveSteamEngineRailroad2 => IconDefinitions.GetIcon(1405);
        public static IconDefinition VeichleTruck1 => IconDefinitions.GetIcon(1406);
        public static IconDefinition VeichleTruck2 => IconDefinitions.GetIcon(1407);
    }

    public static class Warfare
    {
        public static IconDefinition AmmoBulletAssaultRifle => IconDefinitions.GetIcon(1408);
        public static IconDefinition AmmoBulletPistol => IconDefinitions.GetIcon(1409);
        public static IconDefinition AmmoBulletShotgunShells => IconDefinitions.GetIcon(1410);
        public static IconDefinition AmmoBulletSniperRifle => IconDefinitions.GetIcon(1411);
        public static IconDefinition AmmoRevolverSixShooterBulletsBarrel => IconDefinitions.GetIcon(1412);
        public static IconDefinition AmmoRocketMissileRPG => IconDefinitions.GetIcon(1413);
        public static IconDefinition CrosshairMarkedSniperHeadshotAccuracy1 => IconDefinitions.GetIcon(1414);
        public static IconDefinition CrosshairMarkedSniperHeadshotAccuracy2 => IconDefinitions.GetIcon(1415);
        public static IconDefinition DynamiteDetonatorExplosiveSwitch => IconDefinitions.GetIcon(1416);
        public static IconDefinition DynamiteStickExplosive => IconDefinitions.GetIcon(1417);
        public static IconDefinition DynamiteSticksExplosivesBundle => IconDefinitions.GetIcon(1418);
        public static IconDefinition DynamiteTNTExplosivesCrateBundle => IconDefinitions.GetIcon(1419);
        public static IconDefinition ExplosionBomb => IconDefinitions.GetIcon(1420);
        public static IconDefinition ExplosionNukeNuclearAtomicBombMushroomCloud => IconDefinitions.GetIcon(1421);
        public static IconDefinition MedalAwardAchievementRank => IconDefinitions.GetIcon(1422);
        public static IconDefinition MedievalSiegeEngineBallistaScorpion => IconDefinitions.GetIcon(1423);
        public static IconDefinition MedievalSiegeEngineBallistaTurret => IconDefinitions.GetIcon(1424);
        public static IconDefinition MedievalSiegeEngineBatteringRam => IconDefinitions.GetIcon(1425);
        public static IconDefinition MedievalSiegeEngineCannonGunpowder => IconDefinitions.GetIcon(1426);
        public static IconDefinition MedievalSiegeEngineCatapultMangonel => IconDefinitions.GetIcon(1427);
        public static IconDefinition MedievalSiegeEngineTower => IconDefinitions.GetIcon(1428);
        public static IconDefinition MedievalSiegeEngineTrebuchetCatapult => IconDefinitions.GetIcon(1429);
        public static IconDefinition ParachuteAirDrop1 => IconDefinitions.GetIcon(1430);
        public static IconDefinition ParachuteAirDrop2 => IconDefinitions.GetIcon(1431);
        public static IconDefinition RocketMissileBomb => IconDefinitions.GetIcon(1432);
        public static IconDefinition SoldierSkullKillsFrags => IconDefinitions.GetIcon(1433);
        public static IconDefinition VeichleAirplaneFighterJet => IconDefinitions.GetIcon(1434);
        public static IconDefinition VeichleHelicopterChopper => IconDefinitions.GetIcon(1435);
        public static IconDefinition VeichleTank => IconDefinitions.GetIcon(1436);
        public static IconDefinition WeaponAssaultRifleSubmachineGun => IconDefinitions.GetIcon(1437);
        public static IconDefinition WeaponCombatKnifeMelee => IconDefinitions.GetIcon(1438);
        public static IconDefinition WeaponHandGrenadeBombShrapnel => IconDefinitions.GetIcon(1439);
        public static IconDefinition WeaponHandStickGrenadeBombShrapnel => IconDefinitions.GetIcon(1440);
        public static IconDefinition WeaponMagnumRevolverPistolGunSidearm => IconDefinitions.GetIcon(1441);
        public static IconDefinition WeaponPistolGunSidearm => IconDefinitions.GetIcon(1442);
        public static IconDefinition WeaponRocketLauncherRPG => IconDefinitions.GetIcon(1443);
        public static IconDefinition WeaponShotgun => IconDefinitions.GetIcon(1444);
        public static IconDefinition WeaponSniperRifleGun => IconDefinitions.GetIcon(1445);
    }

    public static class Weather
    {
        public static IconDefinition AtomicEnergyNuclearPowerPlant => IconDefinitions.GetIcon(1446);
        public static IconDefinition AutumnFallLeafSeason1 => IconDefinitions.GetIcon(1447);
        public static IconDefinition AutumnFallLeafSeason2 => IconDefinitions.GetIcon(1448);
        public static IconDefinition BiohazardBiologicalDangerSign => IconDefinitions.GetIcon(1449);
        public static IconDefinition CampfireCampingSiteRest => IconDefinitions.GetIcon(1450);
        public static IconDefinition CloudyOvercast => IconDefinitions.GetIcon(1451);
        public static IconDefinition FlowerSnowdropSpringSeason => IconDefinitions.GetIcon(1452);
        public static IconDefinition FlowerSpringSeason => IconDefinitions.GetIcon(1453);
        public static IconDefinition HeatHotDesertBaking => IconDefinitions.GetIcon(1454);
        public static IconDefinition MoonNightCrescentDarknessModeTwilightBig => IconDefinitions.GetIcon(1455);
        public static IconDefinition MoonNightCrescentDarknessModeTwilightSmall => IconDefinitions.GetIcon(1456);
        public static IconDefinition NatureLeafAutumnFallElement => IconDefinitions.GetIcon(1457);
        public static IconDefinition NatureTreeRootsEntangleElement => IconDefinitions.GetIcon(1458);
        public static IconDefinition RadioactiveNuclearExplosionNukeAtomicDanger => IconDefinitions.GetIcon(1459);
        public static IconDefinition RainingCloudWet => IconDefinitions.GetIcon(1460);
        public static IconDefinition SnowflakeFreezeColdSnowstormFrozenFrostElementWinterSeason => IconDefinitions.GetIcon(1461);
        public static IconDefinition SnowstormCloudWinterColdFreeze => IconDefinitions.GetIcon(1462);
        public static IconDefinition SunHolyLightRaysSummerSeason => IconDefinitions.GetIcon(1463);
        public static IconDefinition SunnyCloudyPartial => IconDefinitions.GetIcon(1464);
        public static IconDefinition SunnyWarmHotSummerSeason => IconDefinitions.GetIcon(1465);
        public static IconDefinition ThermometherTemperatureCelsiusFahrenheitKelvin1 => IconDefinitions.GetIcon(1466);
        public static IconDefinition ThermometherTemperatureCelsiusFahrenheitKelvin2 => IconDefinitions.GetIcon(1467);
        public static IconDefinition ThunderstormCloudLightningZap => IconDefinitions.GetIcon(1468);
        public static IconDefinition TornadoCycloneWhirlwindNaturalDisaster => IconDefinitions.GetIcon(1469);
        public static IconDefinition UmbrellaRainParasol => IconDefinitions.GetIcon(1470);
        public static IconDefinition WaterDropletLiquidRainElementBig => IconDefinitions.GetIcon(1471);
        public static IconDefinition WaterDropletLiquidRainElementSmall => IconDefinitions.GetIcon(1472);
        public static IconDefinition WaterSeaOceanWavesWavy => IconDefinitions.GetIcon(1473);
        public static IconDefinition WildfireFlameElementHotBurn => IconDefinitions.GetIcon(1474);
        public static IconDefinition WindyAirElement => IconDefinitions.GetIcon(1475);
    }
}
