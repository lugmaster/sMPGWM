using System;
using System.Collections.Generic;
using Godot;

namespace sMPGWM.Scripts.AsteroidSystem;

public static class AsteroidColliderBuilder
{
    // Bump this revision whenever collider generation or validation rules change.
    public const string ProfileVersion = "alpha128-speck4-0.005-holefill-outline64-pieces16-vertices128-error3-added0.03-removed0.05-v1";
    private static readonly float[] Tolerances = { 1.5f, 2, 2.5f, 3, 1, 0.5f, 0 };

    public static Vector2[][] Build(Image isolated, string identity)
    {
        var mask = CreateMask(isolated, out var width, out var height);
        using var bitmap = new Bitmap();
        bitmap.Create(new Vector2I(width, height));
        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
            if (mask[y * width + x]) bitmap.SetBit(x, y, true);
        var center = new Vector2(width, height) * 0.5f;
        var failure = "No nonempty contour";
        var attempts = new List<string>();
        foreach (var tolerance in Tolerances)
        {
            var contours = bitmap.OpaqueToPolygons(new Rect2I(0, 0, width, height), tolerance);
            var outlineVertices = 0;
            var pieces = new List<Vector2[]>();
            var acceptable = contours.Count > 0;
            foreach (var contour in contours)
            {
                outlineVertices += contour.Length;
                if (outlineVertices > 64 || !Simple(contour)) { acceptable = false; break; }
                Normalize(contour);
                var decomposed = Geometry2D.DecomposePolygonInConvex(contour);
                if (decomposed.Count == 0) { acceptable = false; break; }
                var decomposedArea = 0d;
                foreach (var piece in decomposed)
                {
                    Normalize(piece);
                    if (!Convex(piece)) { acceptable = false; break; }
                    decomposedArea += Area(piece);
                    pieces.Add(piece);
                }
                if (Math.Abs(decomposedArea - Area(contour)) > 0.01) acceptable = false;
                if (!acceptable) break;
            }
            if (!acceptable) { attempts.Add($"tolerance {tolerance}: invalid topology or outline/decomposition limit ({outlineVertices} outline vertices)"); continue; }
            MergeConvexNeighbors(pieces, tolerance);
            var candidate = pieces.ToArray();
            if (!ValidateUncentered(mask, width, height, candidate, out failure)) { attempts.Add($"tolerance {tolerance}: {failure}"); continue; }
            Array.Sort(candidate, ComparePolygons);
            foreach (var piece in candidate)
                for (var i = 0; i < piece.Length; i++) piece[i] -= center;
            return candidate;
        }
        throw new InvalidOperationException($"Asteroid '{identity}' cannot meet collision profile {ProfileVersion}: {string.Join("; ", attempts)}.");
    }

    public static bool Validate(Image isolated, Vector2[][] centeredPieces, out string failure)
    {
        var mask = CreateMask(isolated, out var width, out var height);
        var center = new Vector2(width, height) * 0.5f;
        if (centeredPieces.Length is 0 or > 16) { failure = "Expected 1..16 convex pieces"; return false; }
        var pieces = new Vector2[centeredPieces.Length][];
        for (var i = 0; i < pieces.Length; i++)
        {
            if (centeredPieces[i].Length is < 3 or > 128) { failure = "Invalid piece vertex count"; return false; }
            pieces[i] = new Vector2[centeredPieces[i].Length];
            for (var j = 0; j < pieces[i].Length; j++) pieces[i][j] = centeredPieces[i][j] + center;
        }
        return ValidateUncentered(mask, width, height, pieces, out failure);
    }

    private static bool[] CreateMask(Image image, out int width, out int height)
    {
        width = image.GetWidth();
        height = image.GetHeight();
        if (width <= 0 || height <= 0 || width > 8192 || height > 8192 || (long)width * height > 16777216)
            throw new ArgumentException("Image exceeds collider preparation admission limits.");
        var mask = new bool[checked(width * height)];
        var opaque = 0;
        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
        {
            var included = image.GetPixel(x, y).A >= 128f / 255f;
            mask[y * width + x] = included;
            if (included) opaque++;
        }
        if (opaque == 0) throw new ArgumentException("Asteroid image has no opaque pixels.");
        var visited = new bool[mask.Length];
        var queue = new int[mask.Length];
        for (var start = 0; start < mask.Length; start++)
        {
            if (!mask[start] || visited[start]) continue;
            var count = Flood(mask, visited, queue, start, width, height, true, out _);
            if (count <= 4 && count <= opaque * 0.005)
                for (var i = 0; i < count; i++) mask[queue[i]] = false;
        }
        Array.Clear(visited);
        for (var start = 0; start < mask.Length; start++)
        {
            if (mask[start] || visited[start]) continue;
            var count = Flood(mask, visited, queue, start, width, height, false, out var exterior);
            if (!exterior)
                for (var i = 0; i < count; i++) mask[queue[i]] = true;
        }
        return mask;
    }

    private static int Flood(bool[] mask, bool[] visited, int[] queue, int start, int width, int height,
        bool value, out bool exterior)
    {
        var count = 1;
        queue[0] = start;
        visited[start] = true;
        exterior = false;
        for (var head = 0; head < count; head++)
        {
            var cell = queue[head];
            var x = cell % width;
            var y = cell / width;
            if (x == 0 || y == 0 || x == width - 1 || y == height - 1) exterior = true;
            if (x > 0) Add(cell - 1);
            if (x < width - 1) Add(cell + 1);
            if (y > 0) Add(cell - width);
            if (y < height - 1) Add(cell + width);
        }
        return count;

        void Add(int cell)
        {
            if (visited[cell] || mask[cell] != value) return;
            visited[cell] = true;
            queue[count++] = cell;
        }
    }

    private static bool ValidateUncentered(bool[] mask, int width, int height, Vector2[][] pieces, out string failure)
    {
        failure = "Invalid convex geometry or complexity limit";
        if (pieces.Length is 0 or > 16) { failure = $"Convex piece count {pieces.Length} exceeds 16"; return false; }
        var vertexCount = 0;
        var polygonArea = 0d;
        foreach (var piece in pieces)
        {
            vertexCount += piece.Length;
            if (vertexCount > 128) { failure = $"Convex vertex count {vertexCount} exceeds 128"; return false; }
            if (!Convex(piece) || !Simple(piece)) { failure = "Invalid convex piece"; return false; }
            polygonArea += Area(piece);
        }
        for (var i = 0; i < pieces.Length; i++)
        for (var j = i + 1; j < pieces.Length; j++)
        {
            var intersection = Geometry2D.IntersectPolygons(pieces[i], pieces[j]);
            foreach (var polygon in intersection)
                if (Area(polygon) > 0.01) { failure = "Convex pieces overlap"; return false; }
        }
        var opaque = 0;
        var covered = 0d;
        var clipA = new Vector2[136];
        var clipB = new Vector2[136];
        var boundaries = new List<(Vector2 A, Vector2 B)>();
        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
        {
            if (!mask[y * width + x]) continue;
            opaque++;
            foreach (var piece in pieces) covered += PixelIntersection(piece, x, y, clipA, clipB);
            if (x == 0 || !mask[y * width + x - 1]) boundaries.Add((new Vector2(x, y), new Vector2(x, y + 1)));
            if (x == width - 1 || !mask[y * width + x + 1]) boundaries.Add((new Vector2(x + 1, y), new Vector2(x + 1, y + 1)));
            if (y == 0 || !mask[(y - 1) * width + x]) boundaries.Add((new Vector2(x, y), new Vector2(x + 1, y)));
            if (y == height - 1 || !mask[(y + 1) * width + x]) boundaries.Add((new Vector2(x, y + 1), new Vector2(x + 1, y + 1)));
        }
        var added = Math.Max(0, polygonArea - covered) / opaque;
        var removed = Math.Max(0, opaque - covered) / opaque;
        if (added > 0.03 || removed > 0.05)
        {
            failure = $"area error: added {added:P3}, removed {removed:P3}";
            return false;
        }
        var exposed = ExposedEdges(pieces);
        var outlineVertices = 0;
        foreach (var edge in exposed)
        {
            var closed = false;
            var straight = false;
            foreach (var next in exposed)
            {
                if (edge.B.DistanceSquaredTo(next.A) > 0.000001f) continue;
                closed = true;
                var incoming = edge.B - edge.A;
                var outgoing = next.B - next.A;
                if (Math.Abs(Cross(incoming, outgoing)) <= 0.0001 && incoming.Dot(outgoing) > 0) straight = true;
            }
            if (!closed) { failure = "Exposed collider outline is open"; return false; }
            if (!straight) outlineVertices++;
        }
        if (outlineVertices > 64) { failure = $"Outline vertex count {outlineVertices} exceeds 64"; return false; }
        // Sample at most one pixel apart; the half-pixel margin bounds displacement between samples.
        foreach (var boundary in boundaries)
            if (DistanceToEdges(boundary.A, exposed) > 2.5f || DistanceToEdges(boundary.B, exposed) > 2.5f)
            { failure = "Removed boundary exceeds 3-pixel displacement"; return false; }
        foreach (var edge in exposed)
        {
            var a = edge.A;
            var b = edge.B;
            var steps = Math.Max(1, (int)Math.Ceiling(a.DistanceTo(b)));
            for (var step = 0; step <= steps; step++)
            {
                var point = a.Lerp(b, (float)step / steps);
                var distance = DistanceToEdges(point, boundaries);
                if (distance > 2.5f) { failure = "Added boundary exceeds 3-pixel displacement"; return false; }
            }
        }
        failure = string.Empty;
        return true;
    }

    private static double PixelIntersection(Vector2[] polygon, int x, int y, Vector2[] a, Vector2[] b)
    {
        var min = polygon[0];
        var max = min;
        foreach (var point in polygon) { min = min.Min(point); max = max.Max(point); }
        if (max.X <= x || max.Y <= y || min.X >= x + 1 || min.Y >= y + 1) return 0;
        Array.Copy(polygon, a, polygon.Length);
        var count = polygon.Length;
        for (var side = 0; side < 4 && count > 0; side++)
        {
            var nextCount = 0;
            var previous = a[count - 1];
            var previousDistance = Plane(previous, side, x, y);
            for (var i = 0; i < count; i++)
            {
                var current = a[i];
                var distance = Plane(current, side, x, y);
                if ((distance >= 0) != (previousDistance >= 0))
                    b[nextCount++] = previous.Lerp(current, previousDistance / (previousDistance - distance));
                if (distance >= 0) b[nextCount++] = current;
                previous = current;
                previousDistance = distance;
            }
            (a, b) = (b, a);
            count = nextCount;
        }
        var sum = 0d;
        for (var i = 0; i < count; i++) sum += Cross(a[i], a[(i + 1) % count]);
        return Math.Abs(sum) * 0.5;
    }

    private static float Plane(Vector2 point, int side, int x, int y) => side switch
    {
        0 => point.X - x, 1 => x + 1 - point.X, 2 => point.Y - y, _ => y + 1 - point.Y
    };

    private static List<(Vector2 A, Vector2 B)> ExposedEdges(Vector2[][] pieces)
    {
        var result = new List<(Vector2 A, Vector2 B)>();
        var cuts = new List<float>();
        foreach (var piece in pieces)
        for (var i = 0; i < piece.Length; i++)
        {
            var a = piece[i];
            var b = piece[(i + 1) % piece.Length];
            var edge = b - a;
            cuts.Clear();
            cuts.Add(0);
            cuts.Add(1);
            foreach (var other in pieces)
            foreach (var vertex in other)
            {
                if (SegmentDistance(vertex, a, b) > 0.0001f) continue;
                var t = (vertex - a).Dot(edge) / edge.LengthSquared();
                if (t > 0 && t < 1) cuts.Add(t);
            }
            cuts.Sort();
            for (var cut = 1; cut < cuts.Count; cut++)
            {
                if (cuts[cut] - cuts[cut - 1] < 0.00001f) continue;
                var start = a.Lerp(b, cuts[cut - 1]);
                var end = a.Lerp(b, cuts[cut]);
                var outside = (start + end) * 0.5f + new Vector2(edge.Y, -edge.X).Normalized() * 0.001f;
                var covered = false;
                foreach (var other in pieces)
                {
                    if (ReferenceEquals(piece, other)) continue;
                    var inside = true;
                    for (var j = 0; j < other.Length; j++)
                        if (Cross(other[(j + 1) % other.Length] - other[j], outside - other[j]) < 0) { inside = false; break; }
                    if (inside) { covered = true; break; }
                }
                if (!covered) result.Add((start, end));
            }
        }
        return result;
    }

    private static float DistanceToEdges(Vector2 point, List<(Vector2 A, Vector2 B)> edges)
    {
        var minimum = float.PositiveInfinity;
        foreach (var edge in edges) minimum = Math.Min(minimum, SegmentDistance(point, edge.A, edge.B));
        return minimum;
    }

    private static float SegmentDistance(Vector2 point, Vector2 a, Vector2 b)
    {
        var edge = b - a;
        var length = edge.LengthSquared();
        var t = length == 0 ? 0 : Math.Clamp((point - a).Dot(edge) / length, 0, 1);
        return point.DistanceTo(a + edge * t);
    }

    private static double Cross(Vector2 a, Vector2 b) => (double)a.X * b.Y - (double)a.Y * b.X;
    private static void MergeConvexNeighbors(List<Vector2[]> pieces, float tolerance)
    {
        // Merge exact convex neighbors first. To meet the piece ceiling, permit local additions up to
        // 2 * tolerance² pixels per merge; the final union still must meet every area and boundary limit.
        while (true)
        {
            var bestIncrease = double.PositiveInfinity;
            var bestI = -1;
            var bestJ = -1;
            Vector2[]? bestHull = null;
            for (var i = 0; i < pieces.Count; i++)
            for (var j = i + 1; j < pieces.Count; j++)
            {
                var shared = 0;
                foreach (var a in pieces[i])
                foreach (var b in pieces[j])
                    if (a == b) shared++;
                if (shared < 2) continue;
                var combined = new Vector2[pieces[i].Length + pieces[j].Length];
                pieces[i].CopyTo(combined, 0);
                pieces[j].CopyTo(combined, pieces[i].Length);
                var closed = Geometry2D.ConvexHull(combined);
                if (closed.Length < 4) continue;
                var hull = new Vector2[closed.Length - 1];
                Array.Copy(closed, hull, hull.Length);
                Normalize(hull);
                var increase = Area(hull) - Area(pieces[i]) - Area(pieces[j]);
                if (increase > 0.001 && (pieces.Count <= 16 || increase > tolerance * tolerance * 2)) continue;
                if (increase >= bestIncrease) continue;
                var overlaps = false;
                for (var k = 0; k < pieces.Count && !overlaps; k++)
                {
                    if (k == i || k == j) continue;
                    var intersections = Geometry2D.IntersectPolygons(hull, pieces[k]);
                    foreach (var intersection in intersections)
                        if (Area(intersection) > 0.01) { overlaps = true; break; }
                }
                if (overlaps) continue;
                bestIncrease = increase;
                bestI = i;
                bestJ = j;
                bestHull = hull;
            }
            if (bestI < 0) return;
            pieces[bestI] = bestHull!;
            pieces.RemoveAt(bestJ);
        }
    }
    private static int ComparePolygons(Vector2[] left, Vector2[] right)
    {
        for (var i = 0; i < Math.Min(left.Length, right.Length); i++)
        {
            var x = left[i].X.CompareTo(right[i].X);
            if (x != 0) return x;
            var y = left[i].Y.CompareTo(right[i].Y);
            if (y != 0) return y;
        }
        return left.Length.CompareTo(right.Length);
    }
    private static double SignedArea(Vector2[] polygon)
    {
        var sum = 0d;
        for (var i = 0; i < polygon.Length; i++) sum += Cross(polygon[i], polygon[(i + 1) % polygon.Length]);
        return sum * 0.5;
    }
    private static double Area(Vector2[] polygon) => Math.Abs(SignedArea(polygon));
    private static void Normalize(Vector2[] polygon)
    {
        if (SignedArea(polygon) < 0) Array.Reverse(polygon);
        var first = 0;
        for (var i = 1; i < polygon.Length; i++)
            if (polygon[i].X < polygon[first].X || polygon[i].X == polygon[first].X && polygon[i].Y < polygon[first].Y) first = i;
        if (first == 0) return;
        var copy = (Vector2[])polygon.Clone();
        for (var i = 0; i < polygon.Length; i++) polygon[i] = copy[(i + first) % copy.Length];
    }

    internal static bool IsUsableConvexPiece(Vector2[] polygon) => Simple(polygon) && Convex(polygon);

    private static bool Convex(Vector2[] polygon)
    {
        if (polygon.Length < 3 || SignedArea(polygon) <= 0) return false;
        for (var i = 0; i < polygon.Length; i++)
            if (Cross(polygon[(i + 1) % polygon.Length] - polygon[i],
                polygon[(i + 2) % polygon.Length] - polygon[(i + 1) % polygon.Length]) < -0.001) return false;
        return true;
    }

    private static bool Simple(Vector2[] polygon)
    {
        if (polygon.Length < 3 || Area(polygon) <= 0) return false;
        for (var i = 0; i < polygon.Length; i++)
        {
            var a = polygon[i];
            var b = polygon[(i + 1) % polygon.Length];
            if (!float.IsFinite(a.X) || !float.IsFinite(a.Y) || a.DistanceSquaredTo(b) < 0.000001f) return false;
            for (var j = i + 2; j < polygon.Length; j++)
            {
                if (i == 0 && j == polygon.Length - 1) continue;
                var c = polygon[j];
                var d = polygon[(j + 1) % polygon.Length];
                if (Cross(b - a, c - a) * Cross(b - a, d - a) < 0 &&
                    Cross(d - c, a - c) * Cross(d - c, b - c) < 0) return false;
            }
        }
        return true;
    }
}
