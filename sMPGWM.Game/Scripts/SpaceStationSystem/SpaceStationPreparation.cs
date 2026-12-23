using System;
using System.Collections.Generic;
using System.Globalization;
using Godot;
using sMPGWM.Scripts.GameFlowSystem;
using sMPGWM.Scripts.ItemSystem;

namespace sMPGWM.Scripts.SpaceStationSystem;

public static class SpaceStationPreparation
{
    private const string Profile = "space-stations-native-centered-v2;" + SpaceStationColliderBuilder.ProfileVersion;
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
                inputs.Add(prefix + ":shieldRegeneration", definition.ShieldRegenerationPerSecond.ToString("R", CultureInfo.InvariantCulture));
                inputs.Add(prefix + ":shieldRecovery", definition.ShieldRecoveryPerSecond.ToString("R", CultureInfo.InvariantCulture));
                inputs.Add(prefix + ":energyPerShieldPoint", definition.EnergyPerShieldPoint.ToString("R", CultureInfo.InvariantCulture));
                inputs.Add(prefix + ":downtime", definition.DownTime.ToString("R", CultureInfo.InvariantCulture));
                inputs.Add(prefix + ":energyRegeneration", definition.EnergyRegenerationPerSecond.ToString("R", CultureInfo.InvariantCulture));
                inputs.Add(prefix + ":energyStorage", definition.EnergyStorage.ToString("R", CultureInfo.InvariantCulture));
                inputs.Add(prefix + ":faction", definition.FactionId.ToString(CultureInfo.InvariantCulture));
                inputs.Add(prefix + ":toleratedHits", definition.ToleratedHits.ToString(CultureInfo.InvariantCulture));
                inputs.Add(prefix + ":hitResetTime", definition.HitResetTime.ToString("R", CultureInfo.InvariantCulture));
                inputs.Add(prefix + ":landingFine", definition.LandingFine.ToString(CultureInfo.InvariantCulture));
                AddPoints(inputs, prefix + ":hub:", presentation.HubPoints);
                AddPoints(inputs, prefix + ":turretPoint:", presentation.TurretPoints);
                for (var index = 0; index < definition.Turrets.Count; index++)
                {
                    var weapon = definition.Turrets[index];
                    var key = prefix + ":turret:" + index.ToString(CultureInfo.InvariantCulture);
                    var mount = weapon.TurretPresentation!;
                    var shotCost = weapon.Supply is EnergySupplyDefinition supply ? supply.EnergyPerShot : 0;
                    inputs.Add(key, string.Create(CultureInfo.InvariantCulture,
                        $"{weapon.Id},{weapon.DamageSource},{weapon.Damage:R},{weapon.AttackSpeed:R},{weapon.Range:R},{weapon.SpreadDegrees:R},{shotCost:R}"));
                    inputs.Add(key + ":presentation", string.Create(CultureInfo.InvariantCulture,
                        $"{mount.Id},{mount.TexturePath},{mount.Pivot.X:R},{mount.Pivot.Y:R}"));
                    AddPoints(inputs, key + ":muzzle:", mount.MuzzlePoints);
                }
                if (definition.SpawningDefinition is { } spawning)
                {
                    inputs.Add(prefix + ":spawning", string.Create(CultureInfo.InvariantCulture,
                        $"{spawning.Id},{spawning.MaxSpawned}"));
                    for (var index = 0; index < spawning.Spawnings.Count; index++)
                    {
                        var entry = spawning.Spawnings[index];
                        inputs.Add(prefix + ":spawner:" + index.ToString(CultureInfo.InvariantCulture),
                            string.Create(CultureInfo.InvariantCulture,
                                $"{entry.SpawningId},{entry.ShipId},{entry.SquadId},{entry.Count},{entry.MaxSpawned},{entry.IntervalMs:R},{entry.Radius:R}"));
                    }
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

    private static void AddPoints(Dictionary<string, string> inputs, string prefix, IReadOnlyList<Vector2> points)
    {
        for (var i = 0; i < points.Count; i++)
            inputs.Add(prefix + i.ToString(CultureInfo.InvariantCulture),
                string.Create(CultureInfo.InvariantCulture, $"{points[i].X:R},{points[i].Y:R}"));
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
