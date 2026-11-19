using System;
using System.Threading;

namespace sMPGWM.Scripts.ParallaxSystem;

public partial class ParallaxMotion
{
    internal static byte[] BakeTile(ParallaxMotionConfig config, ulong seed, int layerIndex,
        long tileX, long tileY, int resolution, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if ((uint)layerIndex >= ParallaxMotionConfig.LayerCount || resolution <= 0 ||
            resolution > ParallaxMotionConfig.MaximumResolution ||
            tileX < -config.MaxCoordinateTile || tileX > config.MaxCoordinateTile ||
            tileY < -config.MaxCoordinateTile || tileY > config.MaxCoordinateTile)
            throw new ArgumentOutOfRangeException(nameof(tileX), "Background tile is outside the supported range.");

        var side = config.TextureSide(resolution);
        var pixels = new byte[checked(side * side * ParallaxMotionConfig.ColorChannels)];
        var layer = config.GetLayer(layerIndex);
        var layerSeed = seed ^ layer.Salt;
        var tileWorldSize = config.TileWorldSizeForLayer(layerIndex);
        var pixelSize = (double)tileWorldSize / resolution;
        var originX = (double)tileX * tileWorldSize;
        var originY = (double)tileY * tileWorldSize;
        if (layer.Opacity > 0)
        {
            for (var y = 0; y < side; y++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var worldY = originY + (y - config.GutterPixels + 0.5) * pixelSize;
                for (var x = 0; x < side; x++)
                {
                    var worldX = originX + (x - config.GutterPixels + 0.5) * pixelSize;
                    var offset = (y * side + x) * ParallaxMotionConfig.ColorChannels;
                    BakeCloudPixel(config, layer, layerSeed, worldX, worldY, pixels, offset);
                }
            }
        }

        if (layer.StarCellSize > 0)
            BakeStars(config, layer, layerSeed, originX, originY, tileWorldSize, pixelSize, side, pixels, cancellationToken);
        return pixels;
    }

    private static void BakeCloudPixel(ParallaxMotionConfig config, ParallaxMotionConfig.Layer layer,
        ulong seed, double worldX, double worldY, byte[] pixels, int offset)
    {
        var warpX = (ValueNoise(seed ^ ParallaxMotionConfig.WarpSaltX,
            worldX * layer.WarpScale, worldY * layer.WarpScale) - 0.5) * layer.WarpStrength;
        var warpY = (ValueNoise(seed ^ ParallaxMotionConfig.WarpSaltY,
            worldX * layer.WarpScale, worldY * layer.WarpScale) - 0.5) * layer.WarpStrength;
        var x = (worldX + warpX) * layer.NoiseScale;
        var y = (worldY + warpY) * layer.NoiseScale;
        var detail = FractalNoise(seed, x, y);
        var mask = ValueNoise(seed ^ ParallaxMotionConfig.MaskSalt,
            x * ParallaxMotionConfig.CloudPaletteScale, y * ParallaxMotionConfig.CloudPaletteScale);
        var filament = 1 - Math.Abs(detail * ParallaxMotionConfig.CloudFilamentScale - 1);
        var field = mask * ParallaxMotionConfig.CloudMaskWeight + detail * ParallaxMotionConfig.CloudDetailWeight;
        var density = Math.Clamp((field - layer.DensityThreshold) / layer.DensitySoftness, 0, 1);
        density = density * density * (3 - 2 * density) * (1 + filament * ParallaxMotionConfig.CloudFilamentWeight);
        var alpha = Math.Clamp(density * layer.Opacity, 0, 1);
        var palette = ValueNoise(seed ^ ParallaxMotionConfig.ColorSalt,
            x * ParallaxMotionConfig.CloudPaletteScale, y * ParallaxMotionConfig.CloudPaletteScale);
        var red = Lerp(layer.ColdRed, layer.WarmRed, palette) * alpha;
        var green = Lerp(layer.ColdGreen, layer.WarmGreen, palette) * alpha;
        var blue = Lerp(layer.ColdBlue, layer.WarmBlue, palette) * alpha;
        if (layer.Opaque)
        {
            red += config.BaseRed;
            green += config.BaseGreen;
            blue += config.BaseBlue;
            alpha = 1;
        }
        pixels[offset] = ColorByte(red);
        pixels[offset + 1] = ColorByte(green);
        pixels[offset + 2] = ColorByte(blue);
        pixels[offset + 3] = ColorByte(alpha);
    }

    private static void BakeStars(ParallaxMotionConfig config, ParallaxMotionConfig.Layer layer, ulong seed,
        double originX, double originY, int tileWorldSize, double pixelSize, int side, byte[] pixels, CancellationToken cancellationToken)
    {
        var extent = config.GutterPixels * pixelSize + layer.StarMaxRadius * ParallaxMotionConfig.StarHaloScale;
        var minCellX = (long)Math.Floor((originX - extent) / layer.StarCellSize);
        var maxCellX = (long)Math.Floor((originX + tileWorldSize + extent) / layer.StarCellSize);
        var minCellY = (long)Math.Floor((originY - extent) / layer.StarCellSize);
        var maxCellY = (long)Math.Floor((originY + tileWorldSize + extent) / layer.StarCellSize);
        for (var cellY = minCellY; cellY <= maxCellY; cellY++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (var cellX = minCellX; cellX <= maxCellX; cellX++)
            {
                var key = CoordinateHash(seed, cellX, cellY);
                var occurrence = Fraction(key);
                if (occurrence >= layer.StarProbability) continue;
                var starX = (cellX + Fraction(Mix(key ^ ParallaxMotionConfig.StarXOffset))) * layer.StarCellSize;
                var starY = (cellY + Fraction(Mix(key ^ ParallaxMotionConfig.StarYOffset))) * layer.StarCellSize;
                var variation = Fraction(Mix(key ^ ParallaxMotionConfig.StarSizeOffset));
                var radius = Lerp(layer.StarMinRadius, layer.StarMaxRadius, variation * variation);
                var brightness = Lerp(layer.StarMinBrightness, layer.StarMaxBrightness, variation);
                var tint = Fraction(Mix(key ^ ParallaxMotionConfig.StarColorOffset));
                var red = tint < ParallaxMotionConfig.StarCoolThreshold ? 1 : ParallaxMotionConfig.StarCoolRed;
                var green = tint < ParallaxMotionConfig.StarCoolThreshold ? ParallaxMotionConfig.StarWarmGreen : ParallaxMotionConfig.StarCoolGreen;
                var blue = tint < ParallaxMotionConfig.StarCoolThreshold ? ParallaxMotionConfig.StarWarmBlue : 1;
                SplatStar(config, pixels, side, originX, originY, pixelSize, starX, starY, radius, brightness, red, green, blue);
            }
        }
    }

    private static void SplatStar(ParallaxMotionConfig config, byte[] pixels, int side,
        double originX, double originY, double pixelSize, double starX, double starY,
        double radius, double brightness, double red, double green, double blue)
    {
        var halo = radius * ParallaxMotionConfig.StarHaloScale;
        var minX = Math.Max(0, (int)Math.Floor((starX - halo - originX) / pixelSize) + config.GutterPixels);
        var maxX = Math.Min(side - 1, (int)Math.Floor((starX + halo - originX) / pixelSize) + config.GutterPixels);
        var minY = Math.Max(0, (int)Math.Floor((starY - halo - originY) / pixelSize) + config.GutterPixels);
        var maxY = Math.Min(side - 1, (int)Math.Floor((starY + halo - originY) / pixelSize) + config.GutterPixels);
        for (var y = minY; y <= maxY; y++)
        {
            var bottom = originY + (y - config.GutterPixels) * pixelSize;
            var coreY = BoxCoverage(bottom, pixelSize, starY, radius);
            var haloY = BoxCoverage(bottom, pixelSize, starY, halo);
            for (var x = minX; x <= maxX; x++)
            {
                var left = originX + (x - config.GutterPixels) * pixelSize;
                var core = BoxCoverage(left, pixelSize, starX, radius) * coreY;
                var glow = BoxCoverage(left, pixelSize, starX, halo) * haloY;
                var alpha = Math.Clamp(brightness * (core * ParallaxMotionConfig.StarCoreFraction +
                    glow * ParallaxMotionConfig.StarHaloFraction), 0, 1);
                var offset = (y * side + x) * ParallaxMotionConfig.ColorChannels;
                var remaining = 1 - alpha;
                pixels[offset] = ColorByte(red * alpha + pixels[offset] / (double)ParallaxMotionConfig.ByteMaximum * remaining);
                pixels[offset + 1] = ColorByte(green * alpha + pixels[offset + 1] / (double)ParallaxMotionConfig.ByteMaximum * remaining);
                pixels[offset + 2] = ColorByte(blue * alpha + pixels[offset + 2] / (double)ParallaxMotionConfig.ByteMaximum * remaining);
                pixels[offset + 3] = ColorByte(alpha + pixels[offset + 3] / (double)ParallaxMotionConfig.ByteMaximum * remaining);
            }
        }
    }

    private static double BoxCoverage(double edge, double pixelSize, double center, double radius) =>
        Math.Max(0, Math.Min(edge + pixelSize, center + radius) - Math.Max(edge, center - radius)) / pixelSize;

    private static double FractalNoise(ulong seed, double x, double y)
    {
        var sum = 0.0;
        for (var octave = 0; octave < ParallaxMotionConfig.NoiseOctaves; octave++)
        {
            sum += ValueNoise(seed, x, y) * ParallaxMotionConfig.OctaveWeight(octave);
            x *= ParallaxMotionConfig.NoiseOctaveFrequency;
            y *= ParallaxMotionConfig.NoiseOctaveFrequency;
            seed = unchecked(seed + ParallaxMotionConfig.HashX);
        }
        return sum * ParallaxMotionConfig.NoiseWeightReciprocal;
    }

    private static double ValueNoise(ulong seed, double x, double y)
    {
        var floorX = Math.Floor(x);
        var floorY = Math.Floor(y);
        var cellX = (long)floorX;
        var cellY = (long)floorY;
        var fractionX = x - floorX;
        var fractionY = y - floorY;
        var blendX = fractionX * fractionX * (3 - 2 * fractionX);
        var blendY = fractionY * fractionY * (3 - 2 * fractionY);
        var low = Lerp(Fraction(CoordinateHash(seed, cellX, cellY)), Fraction(CoordinateHash(seed, cellX + 1, cellY)), blendX);
        var high = Lerp(Fraction(CoordinateHash(seed, cellX, cellY + 1)), Fraction(CoordinateHash(seed, cellX + 1, cellY + 1)), blendX);
        return Lerp(low, high, blendY);
    }

    private static ulong CoordinateHash(ulong seed, long x, long y) =>
        Mix(seed ^ unchecked((ulong)x * ParallaxMotionConfig.HashX) ^ unchecked((ulong)y * ParallaxMotionConfig.HashY));

    private static ulong Mix(ulong value)
    {
        value = unchecked((value ^ (value >> ParallaxMotionConfig.HashShiftA)) * ParallaxMotionConfig.HashMultiplierA);
        value = unchecked((value ^ (value >> ParallaxMotionConfig.HashShiftB)) * ParallaxMotionConfig.HashMultiplierB);
        return value ^ (value >> ParallaxMotionConfig.HashShiftC);
    }

    private static double Fraction(ulong value) => (value >> ParallaxMotionConfig.HashFractionShift) * ParallaxMotionConfig.HashFractionScale;
    private static double Lerp(double left, double right, double weight) => left + (right - left) * weight;
    private static byte ColorByte(double value) => (byte)Math.Clamp(Math.Round(value * ParallaxMotionConfig.ByteMaximum), 0, ParallaxMotionConfig.ByteMaximum);
}
