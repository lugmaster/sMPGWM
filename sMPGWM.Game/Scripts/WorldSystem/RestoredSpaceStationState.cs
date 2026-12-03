using System;
using System.Collections.Generic;
using sMPGWM.Scripts.SpaceStationSystem;

namespace sMPGWM.Scripts.WorldSystem;

public sealed class RestoredSpaceStationState
{
    public string ContentChecksum { get; }
    public IReadOnlyList<SpaceStationSnapshot> Stations { get; }

    public RestoredSpaceStationState(string contentChecksum, IReadOnlyList<SpaceStationSnapshot> stations)
    {
        ArgumentNullException.ThrowIfNull(stations);
        if (string.IsNullOrWhiteSpace(contentChecksum) || stations.Count > SpaceStationSnapshot.MaxStations)
            throw new ArgumentException("Invalid restored station content or count.");
        var copy = new SpaceStationSnapshot[stations.Count];
        var ids = new HashSet<long>();
        for (var i = 0; i < copy.Length; i++)
        {
            var row = stations[i];
            if (!row.IsValid || !ids.Add(row.Id)) throw new ArgumentException("Invalid or duplicate restored station identity.");
            copy[i] = row;
        }
        ContentChecksum = contentChecksum;
        Stations = Array.AsReadOnly(copy);
    }
}
