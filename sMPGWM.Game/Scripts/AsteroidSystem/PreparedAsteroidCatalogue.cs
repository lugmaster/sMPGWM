using System;
using System.Collections.Generic;

namespace sMPGWM.Scripts.AsteroidSystem;

public sealed class PreparedAsteroidCatalogue : IDisposable
{
    public AsteroidCatalogue Definitions { get; }
    public IReadOnlyList<PreparedAsteroidAppearance> Appearances { get; }
    public string Checksum { get; }
    public AsteroidPreparationMetrics Metrics { get; }
    public float AllowedContactPenetration { get; }

    internal PreparedAsteroidCatalogue(AsteroidCatalogue definitions, PreparedAsteroidAppearance[] appearances,
        string checksum, AsteroidPreparationMetrics metrics, float allowedContactPenetration)
    {
        Definitions = definitions;
        Appearances = Array.AsReadOnly(appearances);
        Checksum = checksum;
        Metrics = metrics;
        if (!float.IsFinite(allowedContactPenetration) || allowedContactPenetration < 0)
            throw new ArgumentException("Invalid physics contact penetration tolerance.");
        AllowedContactPenetration = allowedContactPenetration;
    }

    public void Dispose()
    {
        foreach (var appearance in Appearances) appearance.Dispose();
    }
}
