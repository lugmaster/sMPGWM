using System;

namespace sMPGWM.Scripts.UtilitySystem.UiComponents;

internal sealed partial class IconDefinitions : AbstractSingleton<IconDefinitions>
{
    private IconAtlasProvider _atlasProvider = null!;
    private IconDefinition[] _icons = [];
    private IconAtlasProvider? _atlasProviderTwo;
    private IconDefinition[] _iconsTwo = [];

    protected override void OnEnterTree()
    {
        _icons = IconsOne.LoadDefinitions(out _atlasProvider);
        Cursors.Initialize();
    }

    protected override void OnExitTree()
    {
        _icons = [];
        _iconsTwo = [];
        _atlasProviderTwo = null;
        Cursors.Release();
        _atlasProvider = null!;
    }

    internal static IconDefinition GetIcon(int index)
    {
        if (Instance == null || Instance._icons.Length == 0)
            throw new InvalidOperationException("IconDefinitions must enter the scene tree before accessing icons.");

        return Instance._icons[index];
    }

    internal static IconDefinition GetIconTwo(int index)
    {
        if (Instance == null || Instance._icons.Length == 0)
            throw new InvalidOperationException("IconDefinitions must enter the scene tree before accessing icons.");

        if (Instance._iconsTwo.Length == 0)
            Instance._iconsTwo = IconsTwo.LoadDefinitions(out Instance._atlasProviderTwo);

        return Instance._iconsTwo[index];
    }
}
