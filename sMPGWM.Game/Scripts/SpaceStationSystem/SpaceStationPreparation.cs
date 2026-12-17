using System;
using System.Collections.Generic;
using System.Globalization;
using Godot;
using sMPGWM.Scripts.GameFlowSystem;

namespace sMPGWM.Scripts.SpaceStationSystem;

public static class SpaceStationPreparation
{
    private const string Profile = "space-stations-native-centered-v1;" + SpaceStationColliderBuilder.ProfileVersion;
    public static PreparedSpaceStationCatalogue? Current { get; private set; }
    public static string Checksum => Current?.Checksum ?? string.Empty;

    public static void Prepare(IReadOnlyList<SpaceStationDefinition> definitions)
    {
        ArgumentNullException.ThrowIfNull(definitions);
        if (Current != null) return;
        var assets = new PreparedSpaceStationAssets[definitions.Count];
        var byPresentation = new Dictionary<SpaceStationPresentationDefinition, PreparedSpaceStationAssets>(
            ReferenceEqualityComparer.Instance);
        var inputs = new Dictionary<string, string>(StringComparer.Ordinal) { ["profile"] = Profile };
        inputs.Add("placement", SpaceStationPlacement.Algorithm);
        var engine = Engine.GetVersionInfo();
        inputs.Add("engine", engine["string"].AsString() + ":" + engine["hash"].AsString());
        try
        {
            for (var i = 0; i < definitions.Count; i++)
            {
                var definition = definitions[i];
                var presentation = definition.Presentation;
                if (!byPresentation.TryGetValue(presentation, out var prepared))
                {
                    prepared = PreparePresentation(presentation);
                    byPresentation.Add(presentation, prepared);
                }
                assets[i] = prepared;
                var prefix = i.ToString(CultureInfo.InvariantCulture) + ":" + definition.Id;
                inputs.Add(prefix + ":name", definition.DisplayName);
                inputs.Add(prefix + ":description", definition.Description);
                inputs.Add(prefix + ":texture", presentation.TexturePath);
                inputs.Add(prefix + ":mass", definition.Mass.ToString("R", CultureInfo.InvariantCulture));
                inputs.Add(prefix + ":health", definition.Health.ToString("R", CultureInfo.InvariantCulture));
                inputs.Add(prefix + ":regeneration", definition.HealthRegeneration.ToString("R", CultureInfo.InvariantCulture));
                inputs.Add(prefix + ":shield", definition.ShieldCapacity.ToString("R", CultureInfo.InvariantCulture));
                inputs.Add(prefix + ":recharge", definition.RechargeTime.ToString("R", CultureInfo.InvariantCulture));
                inputs.Add(prefix + ":downtime", definition.DownTime.ToString("R", CultureInfo.InvariantCulture));
                inputs.Add(prefix + ":faction", definition.FactionId.ToString(CultureInfo.InvariantCulture));
                inputs.Add(prefix + ":toleratedHits", definition.ToleratedHits.ToString(CultureInfo.InvariantCulture));
                inputs.Add(prefix + ":hitResetTime", definition.HitResetTime.ToString("R", CultureInfo.InvariantCulture));
                inputs.Add(prefix + ":landingFine", definition.LandingFine.ToString(CultureInfo.InvariantCulture));
                inputs.Add(prefix + ":hubs", presentation.HubPoints.Count.ToString(CultureInfo.InvariantCulture));
                for (var hub = 0; hub < presentation.HubPoints.Count; hub++)
                {
                    var point = presentation.HubPoints[hub];
                    inputs.Add(prefix + ":hub:" + hub.ToString(CultureInfo.InvariantCulture),
                        point.X.ToString("R", CultureInfo.InvariantCulture) + "," + point.Y.ToString("R", CultureInfo.InvariantCulture));
                }
                inputs.Add(prefix + ":pixels", prepared.PixelChecksum);
                inputs.Add(prefix + ":dimensions", string.Create(CultureInfo.InvariantCulture, $"{prepared.Size.X}x{prepared.Size.Y}"));
                inputs.Add(prefix + ":geometry", prepared.GeometryChecksum);
            }
            Current = new PreparedSpaceStationCatalogue(assets, [.. byPresentation.Values], ChecksumGenerator.Compute(inputs));
        }
        catch
        {
            foreach (var asset in byPresentation.Values) asset.Dispose();
            throw;
        }
    }

    private static PreparedSpaceStationAssets PreparePresentation(SpaceStationPresentationDefinition presentation)
    {
        var texture = ResourceLoader.Load<Texture2D>(presentation.TexturePath)
            ?? throw new InvalidOperationException("Station texture unavailable: " + presentation.TexturePath);
        using var image = texture.GetImage();
        if (image == null || image.IsEmpty()) throw new InvalidOperationException("Empty station texture: " + presentation.Id);
        if (image.IsCompressed() && image.Decompress() != Error.Ok)
            throw new InvalidOperationException("Cannot decompress station texture: " + presentation.Id);
        image.Convert(Image.Format.Rgba8);
        return new PreparedSpaceStationAssets(image, SpaceStationColliderBuilder.Build(image, presentation.Id));
    }
}
