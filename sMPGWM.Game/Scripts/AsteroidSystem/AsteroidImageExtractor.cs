using System;
using System.Collections.Generic;
using Godot;

namespace sMPGWM.Scripts.AsteroidSystem;

public static class AsteroidImageExtractor
{
    public static Image Extract(Image atlas, Rect2I rect, IReadOnlyList<Vector2I> canonicalCells,
        int packingRotationDegrees, int cellSize = 64)
    {
        if (cellSize != 64 || canonicalCells.Count == 0 || packingRotationDegrees is not (0 or 90 or 180 or 270))
            throw new ArgumentException("Expected occupied 64-pixel cells and a quarter-turn packing rotation.");
        var columns = 0;
        var rows = 0;
        var occupied = new HashSet<Vector2I>();
        foreach (var cell in canonicalCells)
        {
            if (cell.X < 0 || cell.Y < 0 || !occupied.Add(cell))
                throw new ArgumentException("Footprint cells must be distinct and nonnegative.");
            columns = Math.Max(columns, checked(cell.X + 1));
            rows = Math.Max(rows, checked(cell.Y + 1));
        }
        var width = checked(columns * cellSize);
        var height = checked(rows * cellSize);
        var packedSize = packingRotationDegrees is 90 or 270 ? new Vector2I(height, width) : new Vector2I(width, height);
        if (width > 8192 || height > 8192 || (long)width * height > 16777216 || rect.Size != packedSize ||
            rect.Position.X < 0 || rect.Position.Y < 0 || (long)rect.Position.X + rect.Size.X > atlas.GetWidth() ||
            (long)rect.Position.Y + rect.Size.Y > atlas.GetHeight())
            throw new ArgumentException("Packed rectangle is out of bounds or does not match the rotated footprint.");

        var result = Image.CreateEmpty(width, height, false, Image.Format.Rgba8);
        result.Fill(Colors.Transparent);
        try
        {
            foreach (var cell in canonicalCells)
            for (var y = cell.Y * cellSize; y < (cell.Y + 1) * cellSize; y++)
            for (var x = cell.X * cellSize; x < (cell.X + 1) * cellSize; x++)
            {
                var packed = packingRotationDegrees switch
                {
                    90 => new Vector2I(height - 1 - y, x),
                    180 => new Vector2I(width - 1 - x, height - 1 - y),
                    270 => new Vector2I(y, width - 1 - x),
                    _ => new Vector2I(x, y)
                };
                result.SetPixel(x, y, atlas.GetPixel(rect.Position.X + packed.X, rect.Position.Y + packed.Y));
            }
            return result;
        }
        catch
        {
            result.Dispose();
            throw;
        }
    }
}
