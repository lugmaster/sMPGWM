using System;
using Godot;
using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Scripts.UiSystem.HudSystem;

internal static class TargetIndicatorGeometry
{
    internal static float ShipBracketWidth(ShipRelation relation, bool selected) =>
        selected ? 2 : relation == ShipRelation.Hostile ? 1 : 0;

    internal static void WriteCorners(Rect2 rect, Transform2D transform, Span<Vector2> corners)
    {
        corners[0] = transform * rect.Position;
        corners[1] = transform * new Vector2(rect.End.X, rect.Position.Y);
        corners[2] = transform * rect.End;
        corners[3] = transform * new Vector2(rect.Position.X, rect.End.Y);
    }

    internal static Rect2 ProjectBounds(Rect2 rect, Transform2D transform, Span<Vector2> corners)
    {
        WriteCorners(rect, transform, corners);
        var bounds = new Rect2(corners[0], Vector2.Zero);
        for (var i = 1; i < 4; i++) bounds = bounds.Expand(corners[i]);
        return bounds;
    }

    internal static void WriteTriangle(Vector2 target, Rect2 viewport, bool selected, Span<Vector2> points)
    {
        var length = selected ? 13 : 9;
        var center = viewport.GetCenter();
        var direction = (target - center).Normalized();
        if (direction.IsZeroApprox()) direction = Vector2.Up;
        var half = viewport.Size * .5f - new Vector2(16, 16);
        half = new Vector2(Math.Max(1, half.X), Math.Max(1, half.Y));
        var x = direction.X == 0 ? float.PositiveInfinity : half.X / Math.Abs(direction.X);
        var y = direction.Y == 0 ? float.PositiveInfinity : half.Y / Math.Abs(direction.Y);
        var tip = center + direction * Math.Min(x, y);
        var side = new Vector2(-direction.Y, direction.X) * length * .45f;
        points[0] = tip;
        points[1] = tip - direction * length + side;
        points[2] = tip - direction * length - side;
    }
}
