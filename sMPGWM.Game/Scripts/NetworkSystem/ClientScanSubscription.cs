using System;
using sMPGWM.Scripts.SensorSystem;
using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Scripts.NetworkSystem;

internal sealed class ClientScanSubscription
{
    private readonly ScannerSummaryService _localService = new();
    private ulong _lastSend;
    internal ShipController? Observer { get; private set; }
    internal ShipController? Target { get; private set; }
    internal long Generation { get; private set; }
    internal long Identity { get; private set; }
    internal bool Pending { get; private set; }
    internal ScannerSummary? ScannerSummary { get; private set; }

    internal void Update(ShipController? observer, ShipController? target, long generation)
    {
        if (ReferenceEquals(Target, target) && ReferenceEquals(Observer, observer) && Generation == generation) return;
        Target = target;
        Observer = observer;
        Generation = generation;
        checked { Identity++; }
        ScannerSummary = null;
        _localService.Clear();
        Pending = true;
        _lastSend = 0;
    }

    internal void RefreshLocal()
    {
        ScannerSummary = Target == null ? null : _localService.GetSummary(Target);
        Pending = false;
    }

    internal bool ShouldSend(ulong now) => Pending && Observer != null && (_lastSend == 0 || now - _lastSend >= 100);

    internal void Sent(ulong now)
    {
        _lastSend = now;
        if (Target == null) Pending = false;
    }

    internal bool Matches(long generation, long identity) => generation == Generation && identity == Identity;

    internal void Receive(ScannerSummary? summary)
    {
        if (summary == null)
        {
            ScannerSummary = null;
            checked { Identity++; }
            Pending = true;
            return;
        }
        if (ScannerSummary != null && summary.Revision <= ScannerSummary.Revision) return;
        ScannerSummary = summary;
        Pending = false;
    }

    internal void Clear()
    {
        _localService.Clear();
        Target = Observer = null;
        ScannerSummary = null;
        Pending = false;
        _lastSend = 0;
    }
}
