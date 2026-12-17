using Godot;
using sMPGWM.Scripts.UtilitySystem.UiComponents;

namespace sMPGWM.Tests.UiSystem;

public sealed class IconReferenceTests
{
    [Test]
    public void OnlyQualifiedKeysFromTheMatchingAtlasResolveWithoutTextures()
    {
        const string first = "IconsOne.Software.WarningSignCircleQuestionMarkHelp";
        const string second = "IconsTwo.Andymeneely.PoliceBadge";
        foreach (var key in new[] { first, second })
        {
            Assert.That(IconReferences.IsDefined(key), Is.True, key);
            Assert.That(IconReferences.GetReference(key), Is.Not.Null, key);
        }

        string[] invalid = ["", " ", "Software.WarningSignCircleQuestionMarkHelp",
            "iconsone.Software.WarningSignCircleQuestionMarkHelp", "IconsOne.Andymeneely.PoliceBadge",
            "IconsOne.Software.MissingIcon", first + ".extra", first + "\n"];
        foreach (var key in invalid)
        {
            Assert.That(IconReferences.IsDefined(key), Is.False, key);
            Assert.Throws<ArgumentException>(() => IconReferences.GetReference(key), key);
            Assert.Throws<ArgumentException>(() => IconReferences.Get(key), key);
        }
    }

    [Test]
    [Category("Godot")]
    public void EachPrefixResolvesTheCorrectStaticIconAndAtlas()
    {
        AssertReference("IconsOne.Software.WarningSignCircleQuestionMarkHelp",
            IconsOne.Software.WarningSignCircleQuestionMarkHelp, "res://assets/ui/icons/atlases/icons_1.png", 16);
        AssertReference("IconsTwo.Andymeneely.PoliceBadge",
            IconsTwo.Andymeneely.PoliceBadge, "res://assets/ui/icons/atlases/icons_2.png", 56);
    }

    private static void AssertReference(string key, IconDefinition expected, string atlasPath, int size)
    {
        Assert.That(IconReferences.Get(key), Is.SameAs(expected));
        var texture = IconReferences.GetReference(key).IconTexture;
        Assert.That(texture, Is.SameAs(expected.IconTexture));
        var atlasTexture = (AtlasTexture)texture;
        Assert.That(atlasTexture.Atlas.ResourcePath, Is.EqualTo(atlasPath));
        Assert.That(atlasTexture.Region.Size, Is.EqualTo(new Vector2(size, size)));
    }
}
