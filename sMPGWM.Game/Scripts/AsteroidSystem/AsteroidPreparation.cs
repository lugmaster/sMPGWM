using GodotAdvancedLogger.addons.godot_advanced_logger.core;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using sMPGWM.Scripts.GameFlowSystem;

namespace sMPGWM.Scripts.AsteroidSystem;

public static class AsteroidPreparation
{
    private static readonly ContextLogger Log = new(nameof(AsteroidPreparation));

    // Bump the extraction revision when image isolation or local coordinates change.
    private const string Profile = "asteroid-assets-v1;coordinates1;local-convex-merge1;" + AsteroidColliderBuilder.ProfileVersion;
    private static bool _preparing;
    private static CancellationTokenSource? _preparationCancellation;
    public static PreparedAsteroidCatalogue? Current { get; private set; }

    // Call on the main thread; yieldToFrame must resume there before any engine work.
    public static async Task<PreparedAsteroidCatalogue> PrepareAsync(Func<Task> yieldToFrame,
        Action<int, int> progress, CancellationToken cancellation = default, Action<string, string>? status = null)
    {
        cancellation.ThrowIfCancellationRequested();
        if (Current is { } current) { status?.Invoke("Asteroid appearances: reusing prepared textures and colliders", $"{current.Appearances.Count} appearances"); progress(current.Appearances.Count, current.Appearances.Count); return current; }
        if (_preparing) throw new InvalidOperationException("An asteroid preparation pipeline is already running.");
        _preparing = true;
        Log.Debug("Preparing asteroid textures and collision catalogue.");
        using var linkedCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        _preparationCancellation = linkedCancellation;
        try
        {
            var result = await BuildAsync(yieldToFrame, progress, linkedCancellation.Token, status: status);
            if (linkedCancellation.IsCancellationRequested) { result.Dispose(); linkedCancellation.Token.ThrowIfCancellationRequested(); }
            Current = result;
            if (Log.IsEnabled(LogLevel.Debug)) Log.Debug($"Asteroid catalogue ready: appearances={result.Appearances.Count}.");
            return result;
        }
        finally { _preparationCancellation = null; _preparing = false; }
    }

    // TEST-SUPPORT: ASTEROID-CACHE-ROOT-001
    // Tests: sMPGWM.Tests.AsteroidPreparationTests
    internal static async Task<PreparedAsteroidCatalogue> BuildAsync(Func<Task> yieldToFrame,
        Action<int, int> progress, CancellationToken cancellation, string? cacheDirectory = null, Action<string, string>? status = null)
    {
        var timer = Stopwatch.StartNew();
        var slice = Stopwatch.StartNew();
        var engine = Engine.GetVersionInfo();
        var allowedContactPenetration = ProjectSettings.GetSetting("physics/2d/solver/contact_max_allowed_penetration").AsSingle();
        if (!float.IsFinite(allowedContactPenetration) || allowedContactPenetration < 0)
            throw new InvalidOperationException("Invalid physics contact penetration tolerance.");
        var inputs = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["profile"] = Profile,
            ["engine"] = engine["string"].AsString() + ":" + engine["hash"].AsString(),
            ["asteroid-protocol"] = "1"
        };
        inputs.Add("field-generation", AsteroidFieldGenerator.Algorithm);
        inputs.Add("ship-clearance-v1", allowedContactPenetration.ToString("R", CultureInfo.InvariantCulture));
        status?.Invoke("Asteroid catalogues: loading types, appearances and field rules", "");
        var definitions = AsteroidCatalogueLoader.Load(source =>
        {
            cancellation.ThrowIfCancellationRequested();
            var document = AsteroidSourceReader.ReadDefinition(source);
            inputs.Add(source.DefaultPath, AsteroidContentNormalization.Checksum(document));
            return document;
        }, AsteroidSourceReader.ReadImageSize);
        AsteroidTypeLoader.ValidateResourceItems(definitions.Types, GameplayDataSystem.GameplayDefinitions.Current.Items);
        var definitionMilliseconds = timer.Elapsed.TotalMilliseconds;
        var groups = new SortedDictionary<string, List<int>>(StringComparer.Ordinal);
        long textureBytes = 0;
        foreach (var appearance in definitions.Appearances)
        {
            textureBytes = checked(textureBytes + (long)appearance.CanonicalSize.X * appearance.CanonicalSize.Y * 4);
            if (textureBytes > AsteroidSourceReader.MaximumBufferBytes)
                throw new ArgumentException("Asteroid prepared texture pixel storage exceeds 256 MiB.");
            if (!groups.TryGetValue(appearance.ImagePath, out var indices)) groups.Add(appearance.ImagePath, indices = new List<int>());
            indices.Add(appearance.CatalogueIndex);
        }
        var prepared = new PreparedAsteroidAppearance[definitions.Appearances.Count];
        var cache = new AsteroidColliderCache(cacheDirectory ?? ProjectSettings.GlobalizePath("user://cache/asteroid-colliders"));
        var completed = 0;
        var hits = 0;
        var pieces = 0;
        var vertices = 0;
        long peakBuffers = 0;
        double longest = 0;
        double longestSlice = 0;
        double longestDecode = 0;
        try
        {
            progress(0, prepared.Length);
            longestSlice = slice.Elapsed.TotalMilliseconds;
            await yieldToFrame();
            slice.Restart();
            foreach (var group in groups)
            {
                cancellation.ThrowIfCancellationRequested();
                var decodeTimer = Stopwatch.StartNew();
                var declaredSize = AsteroidSourceReader.ReadImageSize(group.Key);
                const long scratchBytes = 128L * 128 * 64;
                var availableBytes = AsteroidSourceReader.MaximumBufferBytes - textureBytes - (long)declaredSize.X * declaredSize.Y * 8 - scratchBytes;
                var bytes = AsteroidSourceReader.ReadImage(group.Key, availableBytes);
                var dimensions = AsteroidSourceReader.ReadPngSize(bytes, group.Key);
                var buffers = checked(bytes.LongLength + (long)dimensions.X * dimensions.Y * 8 + textureBytes + scratchBytes);
                if (buffers > AsteroidSourceReader.MaximumBufferBytes)
                    throw new ArgumentException($"{group.Key}: accounted asteroid preparation buffers exceed 256 MiB.");
                peakBuffers = Math.Max(peakBuffers, buffers);
                status?.Invoke("Asteroid appearances: reading textures and calculating input checksums", $"{completed}/{prepared.Length} appearances");
                var imageHash = Convert.ToHexString(SHA256.HashData(bytes));
                using var atlas = new Image();
                var error = atlas.LoadPngFromBuffer(bytes);
                if (error != Error.Ok || atlas.GetSize() != dimensions)
                    throw new ArgumentException($"{group.Key}: PNG decode failed ({error}).");
                longestDecode = Math.Max(longestDecode, decodeTimer.Elapsed.TotalMilliseconds);
                if (slice.Elapsed.TotalMilliseconds >= 4)
                {
                    longestSlice = Math.Max(longestSlice, slice.Elapsed.TotalMilliseconds);
                    await yieldToFrame();
                    cancellation.ThrowIfCancellationRequested();
                    slice.Restart();
                }
                foreach (var index in group.Value)
                {
                    cancellation.ThrowIfCancellationRequested();
                    var single = Stopwatch.StartNew();
                    var entry = definitions.Appearances[index];
                    using var isolated = AsteroidImageExtractor.Extract(atlas, entry.Rect, entry.FootprintCells, entry.PackingRotationDegrees);
                    var key = AsteroidColliderCache.ComputeKey(entry, imageHash, inputs["engine"], Profile);
                    status?.Invoke("Asteroid appearances: loading collider cache", $"{completed + 1}/{prepared.Length} appearances");
                    var polygons = cache.Read(key);
                    if (polygons != null) hits++;
                    else
                    {
                        status?.Invoke("Asteroid appearances: generating and validating colliders", $"{completed + 1}/{prepared.Length} appearances");
                        polygons = AsteroidColliderBuilder.Build(isolated, entry.Identity);
                        cache.Write(key, polygons);
                    }
                    prepared[index] = new PreparedAsteroidAppearance(isolated, polygons);
                    inputs.Add(entry.Identity, key + ":" + prepared[index].GeometryChecksum);
                    pieces += polygons.Length;
                    foreach (var polygon in polygons) vertices += polygon.Length;
                    longest = Math.Max(longest, single.Elapsed.TotalMilliseconds);
                    progress(++completed, prepared.Length);
                    if (slice.Elapsed.TotalMilliseconds >= 4)
                    {
                        longestSlice = Math.Max(longestSlice, slice.Elapsed.TotalMilliseconds);
                        await yieldToFrame();
                        cancellation.ThrowIfCancellationRequested();
                        slice.Restart();
                    }
                }
            }
            cancellation.ThrowIfCancellationRequested();
            longestSlice = Math.Max(longestSlice, slice.Elapsed.TotalMilliseconds);
            status?.Invoke("Asteroid appearances: calculating catalogue compatibility checksum", $"{hits}/{prepared.Length} colliders loaded from cache");
            return new PreparedAsteroidCatalogue(definitions, prepared, ChecksumGenerator.Compute(inputs),
                new AsteroidPreparationMetrics(timer.Elapsed.TotalMilliseconds, longest, textureBytes, peakBuffers, hits, pieces, vertices,
                    longestSlice, definitionMilliseconds, longestDecode), allowedContactPenetration);
        }
        catch
        {
            foreach (var appearance in prepared) appearance?.Dispose();
            throw;
        }
    }

    public static void Shutdown()
    {
        Log.Debug("Releasing prepared asteroid assets.");
        _preparationCancellation?.Cancel();
        Current?.Dispose();
        Current = null;
    }
}
