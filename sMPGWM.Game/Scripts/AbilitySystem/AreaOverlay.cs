using System.Collections.Generic;
using Godot;

namespace sMPGWM.Scripts.AbilitySystem;

internal partial class AreaOverlay : Node2D
{
    private readonly List<TemporaryArea> _areas;
    internal AreaOverlay(List<TemporaryArea> areas) => _areas = areas;

    public override void _Draw()
    {
        foreach (var area in _areas)
        {
            DrawCircle(area.Centre, area.Radius, new Color(.52f, .22f, .95f, .18f));
            DrawArc(area.Centre, area.Radius, 0, Mathf.Tau, 96, new Color(.72f, .45f, 1, .7f), 2, true);
        }
    }
}
