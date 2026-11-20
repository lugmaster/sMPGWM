using Godot;

namespace sMPGWM.Scripts.UiSystem.HudSystem;

internal static class ShipRelationPalette
{
    internal static readonly Color Hostile = new(1f, .25f, .25f);
    internal static readonly Color Allied = new(.5f, .8f, 1f);
    internal static Color For(bool allied) => allied ? Allied : Hostile;
}
