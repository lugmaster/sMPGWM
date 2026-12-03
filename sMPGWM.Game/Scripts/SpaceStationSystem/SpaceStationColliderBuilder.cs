using System;
using System.Collections.Generic;
using Godot;

namespace sMPGWM.Scripts.SpaceStationSystem;

public static class SpaceStationColliderBuilder
{
    public const string ProfileVersion = "station-alpha128-outline2-convex128-vertices1024-v1";

    public static Vector2[][] Build(Image image, string identity)
    {
        var width = image.GetWidth();
        var height = image.GetHeight();
        if (width <= 0 || height <= 0 || width > 2048 || height > 2048)
            throw new ArgumentException("Station texture exceeds collision preparation limits: " + identity);
        using var bitmap = new Bitmap();
        bitmap.CreateFromImageAlpha(image, 128f / 255f);
        var contours = bitmap.OpaqueToPolygons(new Rect2I(0, 0, width, height), 2);
        var result = new List<Vector2[]>();
        var vertices = 0;
        var center = new Vector2(width, height) * .5f;
        foreach (var contour in contours)
        {
            if (contour.Length < 3) throw new ArgumentException("Invalid station collision outline: " + identity);
            var pieces = Geometry2D.DecomposePolygonInConvex(contour);
            if (pieces.Count == 0) throw new ArgumentException("Cannot decompose station collision outline: " + identity);
            foreach (var piece in pieces)
            {
                vertices += piece.Length;
                if (piece.Length < 3 || vertices > 1024 || result.Count >= 128)
                    throw new ArgumentException("Station collision geometry exceeds preparation limits: " + identity);
                for (var i = 0; i < piece.Length; i++) piece[i] -= center;
                Canonicalize(piece);
                result.Add(piece);
            }
        }
        if (result.Count == 0) throw new ArgumentException("Station image has no opaque collision geometry: " + identity);
        var polygons = result.ToArray();
        Array.Sort(polygons, Compare);
        return polygons;
    }

    private static void Canonicalize(Vector2[] polygon)
    {
        if (Geometry2D.IsPolygonClockwise(polygon)) Array.Reverse(polygon);
        var first = 0;
        for (var i = 1; i < polygon.Length; i++)
            if (ComparePoint(polygon[i], polygon[first]) < 0) first = i;
        if (first == 0) return;
        var copy = (Vector2[])polygon.Clone();
        for (var i = 0; i < polygon.Length; i++) polygon[i] = copy[(first + i) % copy.Length];
    }

    private static int ComparePoint(Vector2 left, Vector2 right)
    {
        var x = left.X.CompareTo(right.X);
        return x != 0 ? x : left.Y.CompareTo(right.Y);
    }

    private static int Compare(Vector2[] left, Vector2[] right)
    {
        for (var i = 0; i < Math.Min(left.Length, right.Length); i++)
        {
            var comparison = ComparePoint(left[i], right[i]);
            if (comparison != 0) return comparison;
        }
        return left.Length.CompareTo(right.Length);
    }
}
