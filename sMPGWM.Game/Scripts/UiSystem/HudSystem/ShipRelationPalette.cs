using Godot;
using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Scripts.UiSystem.HudSystem;

internal static class ShipRelationPalette
{
    internal static readonly Color Hostile = new(1f, .25f, .25f);
    internal static readonly Color Allied = new(.5f, .8f, 1f);
    internal static readonly Color Neutral = new(1f, .6f, .15f);

    internal static Color For(ShipRelation relation) => relation switch
    {
        ShipRelation.Hostile => Hostile,
        ShipRelation.Allied => Allied,
        ShipRelation.Neutral => Neutral,
        _ => throw new System.ArgumentOutOfRangeException(nameof(relation))
    };
}
