using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Godot;
using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.AsteroidSystem;
using sMPGWM.Scripts.FileLoadingSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ParallaxSystem;
using sMPGWM.Scripts.UtilitySystem.UiComponents;
using sMPGWM.Scripts.VfxSystem;

namespace sMPGWM.ArtBoard;

public static class GameAssetSamples
{
    public static void Export(string directory, List<ArtBoardSample> samples)
    {
        Directory.CreateDirectory(directory);
        ExportAsteroids(directory, samples);
        IconDefinitions? ownedIcons = null;
        try
        {
            if (IconDefinitions.Instance == null)
            {
                ownedIcons = new IconDefinitions();
                ((SceneTree)Engine.GetMainLoop()).Root.AddChild(ownedIcons);
            }
            var catalogues = GameplayCatalogueLoader.Load(ReadBundled, IconReferences.Get,
                path => ResourceLoader.Load<Texture2D>(path) is { } texture &&
                        texture.GetWidth() > 0 && texture.GetHeight() > 0);
            foreach (var ship in catalogues.Ships.All)
            {
                var texturePath = ship.Presentation.TexturePath;
                using var image = ResourceLoader.Load<Texture2D>(texturePath).GetImage();
                Save(directory, samples, image, "Ships", ship.DisplayName, ship.Id, texturePath);
            }
            foreach (var item in catalogues.Items.All)
            {
                using var image = item.Icon!.IconTexture.GetImage();
                Save(directory, samples, image, "Items / " + item.CategoryName, item.DisplayName,
                    item.Id, "Gameplay catalogue / " + item.Id);
            }
            ExportWeaponEffects(directory, samples, new VfxAssetProvider(catalogues.Explosions.All,
                catalogues.WeaponPresentations.All, catalogues.ToolPresentations.All));
        }
        finally
        {
            ownedIcons?.Free();
        }
        ExportBackgroundLayers(directory, samples);
    }

    private static JObject ReadBundled(CatalogueSource source)
    {
        var result = YamlParser.ValidateAndReturn(Godot.FileAccess.GetFileAsString(source.DefaultPath),
            Godot.FileAccess.GetFileAsString(source.SchemaPath), source.DefaultPath, source.SchemaPath);
        if (!result.IsSuccess) throw new InvalidOperationException(result.Error!.ToDisplayString());
        return (JObject)result.Value!;
    }

    private static void ExportAsteroids(string directory, List<ArtBoardSample> samples)
    {
        var catalogues = AsteroidCatalogueLoader.Load(ReadBundled, AsteroidSourceReader.ReadImageSize);
        var atlases = new Dictionary<string, Image>(StringComparer.Ordinal);
        try
        {
            foreach (var appearance in catalogues.Appearances)
            {
                if (!atlases.TryGetValue(appearance.ImagePath, out var atlas))
                {
                    atlas = new Image();
                    atlases.Add(appearance.ImagePath, atlas);
                    var error = atlas.LoadPngFromBuffer(AsteroidSourceReader.ReadImage(appearance.ImagePath));
                    if (error != Error.Ok)
                        throw new InvalidOperationException($"Cannot decode {appearance.ImagePath}: {error}");
                }
                using var image = AsteroidImageExtractor.Extract(atlas, appearance.Rect,
                    appearance.FootprintCells, appearance.PackingRotationDegrees);
                var name = catalogues.Types.GetById(appearance.TypeId).DisplayName;
                Save(directory, samples, image, "Asteroids / " + appearance.ArchetypeId,
                    name + " / " + appearance.AppearanceIndex,
                    appearance.Identity, appearance.ImagePath);
            }
        }
        finally
        {
            foreach (var atlas in atlases.Values) atlas.Dispose();
        }
    }

    private static void ExportWeaponEffects(string directory, List<ArtBoardSample> samples, VfxAssetProvider assets)
    {
        for (var index = 0; index < assets.WeaponProfileCount; index++)
        {
            var profile = assets.GetWeaponProfile(index);
            ExportWeaponSprite(directory, samples, profile.Id, "Muzzle", profile.Muzzle);
            if (profile.Impact != null)
                ExportWeaponSprite(directory, samples, profile.Id, "Impact", profile.Impact);
            else if (profile.ImpactExplosion is { } explosion)
            {
                using var sheet = assets.GetExplosion(explosion).Texture.GetImage();
                EnsureUncompressed(sheet);
                var size = new Vector2I(sheet.GetWidth() / explosion.Columns, sheet.GetHeight() / explosion.Rows);
                for (var frame = 0; frame < explosion.FrameCount; frame++)
                {
                    var cell = new Vector2I(frame % explosion.Columns, frame / explosion.Columns);
                    using var image = sheet.GetRegion(new Rect2I(cell * size, size));
                    Save(directory, samples, image, "Weapon effects / " + profile.Id, "Impact / frame " + (frame + 1),
                        $"{explosion.Id} / {explosion.FramesPerSecond} FPS", explosion.TexturePath);
                }
            }
            if (profile.Projectile != null)
                ExportWeaponSprite(directory, samples, profile.Id, "Projectile", profile.Projectile);
            else
                ExportWeaponSprite(directory, samples, profile.Id, "Tracer", profile.Tracer!);
        }
    }

    private static void ExportWeaponSprite(string directory, List<ArtBoardSample> samples,
        string profile, string name, PreparedWeaponSprite sprite)
    {
        using var sheet = sprite.Texture.GetImage();
        EnsureUncompressed(sheet);
        var definition = sprite.Definition;
        var detail = $"{definition.Columns}x{definition.Rows} / offset {definition.Offset}";
        if (definition.FrameCount > 1) detail += $" / {definition.FramesPerSecond} FPS";
        for (var frame = 0; frame < definition.FrameCount; frame++)
        {
            using var image = sheet.GetRegion(sprite.GetFrameRegion(frame));
            var label = definition.FrameCount == 1 ? name : name + " / frame " + (frame + 1);
            Save(directory, samples, image, "Weapon effects / " + profile, label, detail, definition.TexturePath);
        }
    }

    private static void EnsureUncompressed(Image image)
    {
        if (image.IsCompressed() && image.Decompress() != Error.Ok)
            throw new InvalidOperationException("Cannot decompress art board sample.");
    }

    private static void ExportBackgroundLayers(string directory, List<ArtBoardSample> samples)
    {
        var config = new ParallaxMotionConfig();
        config.Validate();
        var resolution = config.DetailResolution;
        var side = config.TextureSide(resolution);
        for (var layerIndex = 0; layerIndex < config.LayerCount; layerIndex++)
        {
            if (!config.IsLayerEnabled(layerIndex)) continue;
            var layer = config.GetLayer(layerIndex);
            var pixels = ParallaxMotion.BakeTile(config, 1, layerIndex, 0, 0,
                resolution, CancellationToken.None);
            var tileX = 0;
            var tileY = 0;
            var coverage = AlphaCoverage(pixels, side, config.GutterPixels, resolution);
            for (var y = -1; y <= 1; y++)
            for (var x = -1; x <= 1; x++)
            {
                if (x == 0 && y == 0) continue;
                var candidate = ParallaxMotion.BakeTile(config, 1, layerIndex, x, y,
                    resolution, CancellationToken.None);
                var candidateCoverage = AlphaCoverage(candidate, side, config.GutterPixels, resolution);
                if (candidateCoverage <= coverage) continue;
                pixels = candidate;
                coverage = candidateCoverage;
                tileX = x;
                tileY = y;
            }
            // Runtime tiles use premultiplied alpha; PNG samples use straight alpha.
            for (var offset = 0; offset < pixels.Length; offset += ParallaxMotionConfig.ColorChannels)
            {
                var alpha = pixels[offset + 3];
                if (alpha == 0) continue;
                for (var channel = 0; channel < 3; channel++)
                    pixels[offset + channel] = (byte)Math.Min(255,
                        (pixels[offset + channel] * 255 + alpha / 2) / alpha);
            }
            using var tile = Image.CreateFromData(side, side, false, Image.Format.Rgba8, pixels);
            using var image = tile.GetRegion(new Rect2I(config.GutterPixels, config.GutterPixels,
                resolution, resolution));
            Save(directory, samples, image, "Background layers", layer.Name,
                $"seed 1 / tile {tileX},{tileY} / {config.TileWorldSizeForLayer(layerIndex)} world units" +
                (coverage == 0 ? " / empty in sampled region" : " / strongest coverage in nearby 3x3 tiles"),
                "ParallaxMotion.BakeTile / " + layer.Name);
        }
    }

    private static long AlphaCoverage(byte[] pixels, int side, int gutter, int resolution)
    {
        var total = 0L;
        for (var y = gutter; y < gutter + resolution; y++)
        for (var x = gutter; x < gutter + resolution; x++)
            total += pixels[(y * side + x) * ParallaxMotionConfig.ColorChannels + 3];
        return total;
    }

    private static void Save(string directory, List<ArtBoardSample> samples, Image image,
        string section, string name, string detail, string source)
    {
        if (image.IsEmpty()) throw new InvalidOperationException("Empty art board sample: " + source);
        EnsureUncompressed(image);
        var file = $"asset-{samples.Count:D5}.png";
        var error = image.SavePng(Path.Combine(directory, file));
        if (error != Error.Ok) throw new IOException($"Cannot save {file}: {error}");
        samples.Add(new ArtBoardSample(section, name, detail, source, file, []));
    }
}
