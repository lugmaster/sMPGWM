using System;
using sMPGWM.Scripts.AsteroidSystem;

namespace sMPGWM.Scripts.WorldSystem;

public sealed class RestoredAsteroidState
{
    public const int Version = 1;
    public string ContentChecksum { get; }
    public AsteroidFieldLayout Layout { get; }

    public RestoredAsteroidState(string contentChecksum, AsteroidFieldLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);
        if (string.IsNullOrWhiteSpace(contentChecksum) || layout.NextInstanceId <= 0 || layout.NextInstanceId == long.MaxValue)
            throw new ArgumentException("Invalid restored asteroid content or next instance identity.");
        foreach (var instance in layout.Instances)
            if (instance == null || instance.InstanceId >= layout.NextInstanceId)
                throw new ArgumentException("Restored asteroid instance identities would be reused.");
        ContentChecksum = contentChecksum;
        Layout = layout;
    }
}
