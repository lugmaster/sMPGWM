using System;

namespace sMPGWM.Scripts.SpaceStationSystem;

public sealed class PreparedSpaceStationCatalogue : IDisposable
{
    private readonly PreparedSpaceStationAssets[] _assets;
    public int Count => _assets.Length;
    public string Checksum { get; }

    internal PreparedSpaceStationCatalogue(PreparedSpaceStationAssets[] assets, string checksum)
    {
        _assets = (PreparedSpaceStationAssets[])assets.Clone();
        Checksum = checksum;
    }

    public PreparedSpaceStationAssets Get(int index) => _assets[index];

    public void Dispose()
    {
        foreach (var asset in _assets) asset.Dispose();
    }
}
