using System;
using System.Collections.Generic;

namespace sMPGWM.Scripts.AsteroidSystem;

public sealed class AsteroidDiscoveryStore
{
    private readonly Dictionary<string, HashSet<int>> _accounts = new(StringComparer.Ordinal);

    public bool Discover(string account, int field)
    {
        if (string.IsNullOrEmpty(account) || field <= 0) throw new ArgumentException("Discovery requires an account and field identity.");
        if (!_accounts.TryGetValue(account, out var fields)) _accounts.Add(account, fields = new());
        return fields.Add(field);
    }

    public bool Contains(string account, int field) => _accounts.TryGetValue(account, out var fields) && fields.Contains(field);
    public int Count(string account) => _accounts.TryGetValue(account, out var fields) ? fields.Count : 0;
    public int[] Capture(string account)
    {
        if (!_accounts.TryGetValue(account, out var fields)) return Array.Empty<int>();
        var result = new int[fields.Count];
        fields.CopyTo(result);
        Array.Sort(result);
        return result;
    }
    public void Clear() => _accounts.Clear();
}
