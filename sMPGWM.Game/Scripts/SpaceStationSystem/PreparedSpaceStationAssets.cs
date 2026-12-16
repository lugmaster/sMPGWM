using System;
using System.Security.Cryptography;
using Godot;
using sMPGWM.Scripts.AsteroidSystem;

namespace sMPGWM.Scripts.SpaceStationSystem;

public sealed class PreparedSpaceStationAssets : IDisposable
{
    public Texture2D Texture { get; }
    public Vector2[][] Polygons { get; }
    public ConvexPolygonShape2D[] Shapes { get; }
    public Vector2 Size { get; }
    public float Radius { get; }
    public string GeometryChecksum { get; }
    internal string PixelChecksum { get; }

    internal PreparedSpaceStationAssets(Image image, Vector2[][] polygons)
    {
        PixelChecksum = Convert.ToHexString(SHA256.HashData(image.GetData()));
        Size = new Vector2(image.GetWidth(), image.GetHeight());
        Polygons = new Vector2[polygons.Length][];
        Shapes = new ConvexPolygonShape2D[polygons.Length];
        Texture = ImageTexture.CreateFromImage(image);
        try
        {
            var radiusSquared = 0f;
            for (var i = 0; i < polygons.Length; i++)
            {
                Polygons[i] = (Vector2[])polygons[i].Clone();
                Shapes[i] = new ConvexPolygonShape2D { Points = Polygons[i] };
                foreach (var point in Polygons[i]) radiusSquared = Math.Max(radiusSquared, point.LengthSquared());
            }
            Radius = MathF.Sqrt(radiusSquared);
            GeometryChecksum = AsteroidColliderCache.GeometryChecksum(Polygons);
        }
        catch { Dispose(); throw; }
    }

    public void Dispose()
    {
        foreach (var shape in Shapes) shape?.Dispose();
        Texture.Dispose();
    }
}
