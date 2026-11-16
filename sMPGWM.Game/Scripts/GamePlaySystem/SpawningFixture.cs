using System;
using System.Collections.Generic;

namespace sMPGWM.Scripts.GamePlaySystem;

public class SpawningFixture
{
    public string Id { get; }
    public bool FreshSessionOnly { get; }
    public IReadOnlyList<HostileSpawnRequest> Requests { get; }

    public SpawningFixture(string id, HostileSpawnRequest[] requests, bool freshSessionOnly = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentNullException.ThrowIfNull(requests);
        foreach (var request in requests) ArgumentNullException.ThrowIfNull(request);
        Id = id;
        Requests = Array.AsReadOnly((HostileSpawnRequest[])requests.Clone());
        FreshSessionOnly = freshSessionOnly;
    }
}
