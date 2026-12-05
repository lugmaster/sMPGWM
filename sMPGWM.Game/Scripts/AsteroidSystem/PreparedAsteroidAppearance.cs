using System;
using System.Collections.Generic;
using Godot;

namespace sMPGWM.Scripts.AsteroidSystem;

public sealed class PreparedAsteroidAppearance : IDisposable
{
    public Texture2D Texture { get; }
    public IReadOnlyList<ConvexPolygonShape2D> Shapes { get; }
    public string GeometryChecksum { get; }
    internal Vector2[][] Polygons { get; }
    internal float Radius { get; }

    internal PreparedAsteroidAppearance(Image image, Vector2[][] polygons)
    {
        GeometryChecksum = AsteroidColliderCache.GeometryChecksum(polygons);
        Polygons = new Vector2[polygons.Length][];
        for (var i = 0; i < polygons.Length; i++) Polygons[i] = (Vector2[])polygons[i].Clone();
        foreach (var polygon in Polygons)
            foreach (var point in polygon) Radius = Math.Max(Radius, point.Length());
        var shapes = new ConvexPolygonShape2D[polygons.Length];
        Texture = ImageTexture.CreateFromImage(image);
        try
        {
            for (var i = 0; i < polygons.Length; i++) shapes[i] = new ConvexPolygonShape2D { Points = polygons[i] };
            Shapes = Array.AsReadOnly(shapes);
        }
        catch
        {
            foreach (var shape in shapes) shape?.Dispose();
            Texture.Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        foreach (var shape in Shapes) shape.Dispose();
        Texture.Dispose();
    }
}
