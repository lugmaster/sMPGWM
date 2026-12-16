using System;

namespace sMPGWM.Scripts.SpaceStationSystem;

public sealed class PreparedSpaceStationCatalogue : IDisposable
{
    private readonly PreparedSpaceStationAssets[] _byDefinition;
    private readonly PreparedSpaceStationAssets[] _owned;
    private bool _disposed;
    public int Count => _byDefinition.Length;
    public string Checksum { get; }

    internal PreparedSpaceStationCatalogue(PreparedSpaceStationAssets[] byDefinition,
        PreparedSpaceStationAssets[] owned, string checksum)
    {
        _byDefinition = byDefinition;
        _owned = owned;
        Checksum = checksum;
    }

    public PreparedSpaceStationAssets Get(int index) => _byDefinition[index];

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        foreach (var asset in _owned) asset.Dispose();
    }
}
