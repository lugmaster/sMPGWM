using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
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
        var inputs = new Dictionary<string, string>(StringComparer.Ordinal) { ["profile"] = Profile };
        inputs.Add("placement", SpaceStationPlacement.Algorithm);
        var engine = Engine.GetVersionInfo();
        inputs.Add("engine", engine["string"].AsString() + ":" + engine["hash"].AsString());
        try
        {
            for (var i = 0; i < definitions.Count; i++)
            {
                var definition = definitions[i];
                var texture = ResourceLoader.Load<Texture2D>(definition.TexturePath)
                    ?? throw new InvalidOperationException("Station texture unavailable: " + definition.TexturePath);
                using var image = texture.GetImage();
                if (image == null || image.IsEmpty()) throw new InvalidOperationException("Empty station texture: " + definition.Id);
                if (image.IsCompressed() && image.Decompress() != Error.Ok)
                    throw new InvalidOperationException("Cannot decompress station texture: " + definition.Id);
                image.Convert(Image.Format.Rgba8);
                var polygons = SpaceStationColliderBuilder.Build(image, definition.Id);
                assets[i] = new PreparedSpaceStationAssets(definition, image, polygons);
                var prefix = i.ToString(CultureInfo.InvariantCulture) + ":" + definition.Id;
                inputs.Add(prefix + ":name", definition.DisplayName);
                inputs.Add(prefix + ":description", definition.Description);
                inputs.Add(prefix + ":texture", definition.TexturePath);
                inputs.Add(prefix + ":mass", definition.Mass.ToString("R", CultureInfo.InvariantCulture));
                inputs.Add(prefix + ":health", definition.Health.ToString("R", CultureInfo.InvariantCulture));
                inputs.Add(prefix + ":regeneration", definition.HealthRegeneration.ToString("R", CultureInfo.InvariantCulture));
                inputs.Add(prefix + ":shield", definition.ShieldCapacity.ToString("R", CultureInfo.InvariantCulture));
                inputs.Add(prefix + ":recharge", definition.RechargeTime.ToString("R", CultureInfo.InvariantCulture));
                inputs.Add(prefix + ":downtime", definition.DownTime.ToString("R", CultureInfo.InvariantCulture));
                inputs.Add(prefix + ":hubs", definition.HubPoints.Count.ToString(CultureInfo.InvariantCulture));
                for (var hub = 0; hub < definition.HubPoints.Count; hub++)
                {
                    var point = definition.HubPoints[hub];
                    inputs.Add(prefix + ":hub:" + hub.ToString(CultureInfo.InvariantCulture),
                        point.X.ToString("R", CultureInfo.InvariantCulture) + "," + point.Y.ToString("R", CultureInfo.InvariantCulture));
                }
                inputs.Add(prefix + ":pixels", Convert.ToHexString(SHA256.HashData(image.GetData())));
                inputs.Add(prefix + ":dimensions", image.GetWidth().ToString(CultureInfo.InvariantCulture) + "x" + image.GetHeight().ToString(CultureInfo.InvariantCulture));
                inputs.Add(prefix + ":geometry", assets[i].GeometryChecksum);
            }
            Current = new PreparedSpaceStationCatalogue(assets, ChecksumGenerator.Compute(inputs));
        }
        catch
        {
            foreach (var asset in assets) asset?.Dispose();
            throw;
        }
    }
}
