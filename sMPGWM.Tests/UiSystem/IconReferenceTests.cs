using Godot;
using sMPGWM.Scripts.UtilitySystem.UiComponents;

namespace sMPGWM.Tests.UiSystem;

public sealed class IconReferenceTests
{
    [TestCase("IconsOne.Software.WarningSignCircleQuestionMarkHelp")]
    [TestCase("IconsTwo.Andymeneely.PoliceBadge")]
    public void QualifiedKeysCanBeValidatedAndReferencedWithoutLoadingTextures(string key)
    {
        Assert.That(IconReferences.IsDefined(key), Is.True);
        Assert.That(IconReferences.GetReference(key), Is.Not.Null);
    }

    [TestCase("")]
    [TestCase(" ")]
    [TestCase("Software.WarningSignCircleQuestionMarkHelp")]
    [TestCase("icons0.Software.WarningSignCircleQuestionMarkHelp")]
    [TestCase("Icons1.Software.WarningSignCircleQuestionMarkHelp")]
    [TestCase("icons1.Software.WarningSignCircleQuestionMarkHelp")]
    [TestCase("icons2.Andymeneely.PoliceBadge")]
    [TestCase("iconsone.Software.WarningSignCircleQuestionMarkHelp")]
    [TestCase("IconsOne.Andymeneely.PoliceBadge")]
    [TestCase("IconsTwo.Software.WarningSignCircleQuestionMarkHelp")]
    [TestCase("IconsOne.Software.MissingIcon")]
    [TestCase("IconsOne.Software.WarningSignCircleQuestionMarkHelp.extra")]
    [TestCase("IconsOne.Software.WarningSignCircleQuestionMarkHelp\n")]
    [TestCase("IconsTwo.Andymeneely.PoliceBadge\n")]
    public void InvalidOrUnqualifiedKeysNeverResolve(string key)
    {
        Assert.That(IconReferences.IsDefined(key), Is.False);
        Assert.Throws<ArgumentException>(() => IconReferences.GetReference(key));
        Assert.Throws<ArgumentException>(() => IconReferences.Get(key));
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
