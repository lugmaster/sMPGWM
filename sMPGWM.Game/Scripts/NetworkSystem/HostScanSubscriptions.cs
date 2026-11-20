using System.Collections.Generic;
using sMPGWM.Scripts.SensorSystem;
using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Scripts.NetworkSystem;

internal sealed class HostScanSubscriptions
{
    internal sealed class Subscription
    {
        internal long Identity { get; private set; }
        internal long Generation { get; private set; }
        internal int ObserverIndex { get; private set; }
        internal int TargetIndex { get; private set; }
        internal ShipController? Observer { get; private set; }
        internal ShipController? Target { get; private set; }
        internal long SentRevision { get; private set; }
        private readonly ScannerSummaryService _service = new();

        internal void Update(long identity, long generation, int observerIndex, int targetIndex,
            ShipController observer, ShipController? target)
        {
            Identity = identity;
            Generation = generation;
            ObserverIndex = observerIndex;
            TargetIndex = targetIndex;
            Observer = observer;
            Target = target;
            SentRevision = 0;
            _service.Clear();
        }

        internal void Invalidate()
        {
            Target = null;
            _service.Clear();
        }

        internal ScannerSummary? GetSummary() => Target == null ? null : _service.GetSummary(Target);
        internal void Sent(ScannerSummary? summary) => SentRevision = summary?.Revision ?? 0;
    }

    private readonly Dictionary<int, Subscription> _subscriptions = new();
    private readonly Dictionary<int, ulong> _requestTimes = new();
    public Dictionary<int, Subscription>.Enumerator GetEnumerator() => _subscriptions.GetEnumerator();

    internal bool TrySubscribe(int peer, long identity, long generation, int observerIndex, int targetIndex,
        ShipController observer, ShipController? target, ulong now, out Subscription subscription)
    {
        if (!_subscriptions.TryGetValue(peer, out subscription!))
            _subscriptions.Add(peer, subscription = new());
        if (identity < subscription.Identity) return false;
        if (targetIndex != 0)
        {
            if (_requestTimes.TryGetValue(peer, out var last) && now - last < 30) return false;
            _requestTimes[peer] = now;
        }
        subscription.Update(identity, generation, observerIndex, targetIndex, observer, target);
        return true;
    }

    internal void Remove(int peer)
    {
        _subscriptions.Remove(peer);
        _requestTimes.Remove(peer);
    }

    internal void Clear()
    {
        _subscriptions.Clear();
        _requestTimes.Clear();
    }
}
