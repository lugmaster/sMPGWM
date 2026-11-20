using System;
using Godot;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Scripts.SensorSystem;

public sealed class ShipSensorController : IDisposable
{
    private readonly GameWorld _world;
    private readonly ShipController?[] _contacts = new ShipController?[WorldTopology.MaxEntities];
    private bool _powered;
    private bool _disposed;
    private SensorCapabilities _capabilities = new(-1, -1);
    private ShipController? _notifiedObserver;
    private ShipController? _notifiedSelection;
    private ShipController? _notifiedScan;
    private double _notifiedRadarRadius = -1;
    private double _notifiedScannerRadius = -1;
    private bool _notifiedPowered;
    public ShipController? Observer { get; private set; }
    public ShipController? SelectedTarget { get; private set; }
    public ShipController? ScanTarget { get; private set; }
    public int ContactCount { get; private set; }
    public double RadarRadius { get; private set; } = -1;
    public event Action? Changed;
    public event Action? SelectionChanged;

    public ShipSensorController(GameWorld world) => _world = world;
    public ShipController GetContact(int index) => index >= 0 && index < ContactCount
        ? _contacts[index]! : throw new ArgumentOutOfRangeException(nameof(index));

    public void Bind(ShipController? ship)
    {
        if (_disposed || ReferenceEquals(Observer, ship)) return;
        if (Observer is { } previous)
        {
            previous.EquipmentController.Changed -= EquipmentChanged;
            previous.ShipRuntime.Changed -= RuntimeChanged;
            previous.Releasing -= ObserverReleased;
        }
        Select(null);
        Observer = ship;
        if (ship != null)
        {
            ship.EquipmentController.Changed += EquipmentChanged;
            ship.ShipRuntime.Changed += RuntimeChanged;
            ship.Releasing += ObserverReleased;
        }
        ReadEquipment();
        Refresh();
    }

    private void ObserverReleased(ShipController ship) => Bind(null);
    private void TargetReleased(ShipController ship) { Select(null); Refresh(); }
    private void TargetRuntimeChanged()
    {
        if (SelectedTarget is { ShipRuntime.IsAlive: false }) { Select(null); Refresh(); }
    }
    private void RuntimeChanged()
    {
        var powered = Observer?.ShipRuntime.PoweredSystemsAvailable == true;
        if (powered == _powered) return;
        Refresh();
    }
    private void EquipmentChanged(EquipmentSnapshot snapshot) { ReadEquipment(); Refresh(); }
    private void ReadEquipment()
    {
        _capabilities = Observer?.SensorCapabilities ?? new(-1, -1);
        RadarRadius = _capabilities.RadarRadius;
    }
    public static double Distance(ShipController observer, ShipController target) => Math.Sqrt(DistanceSquared(observer, target));
    private static double DistanceSquared(ShipController observer, ShipController target)
    {
        var origin = observer.GlobalPosition;
        var position = target.GlobalPosition;
        var x = (double)position.X - origin.X;
        var y = (double)position.Y - origin.Y;
        return x * x + y * y;
    }
    public static bool CanScan(ShipController observer, ShipController target)
    {
        if (ReferenceEquals(observer, target) || !observer.ShipRuntime.PoweredSystemsAvailable || !target.ShipRuntime.IsAlive) return false;
        return observer.SensorCapabilities.Scans(DistanceSquared(observer, target));
    }

    public void Refresh()
    {
        if (_disposed) return;
        var oldCount = ContactCount;
        ContactCount = 0;
        _powered = Observer?.ShipRuntime.PoweredSystemsAvailable == true;
        var selectedFound = false;
        var contactsChanged = false;
        if (_powered && RadarRadius >= 0 && Observer is { } observer)
        {
            foreach (var ship in _world.Ships)
            {
                if (ReferenceEquals(ship, observer) || !ship.ShipRuntime.IsAlive || !_capabilities.Detects(DistanceSquared(observer, ship))) continue;
                if (ContactCount == _contacts.Length) break;
                contactsChanged |= !ReferenceEquals(_contacts[ContactCount], ship);
                _contacts[ContactCount++] = ship;
                selectedFound |= ReferenceEquals(ship, SelectedTarget);
            }
        }
        for (var i = ContactCount; i < oldCount; i++) _contacts[i] = null;
        if (!selectedFound) Select(null);
        ScanTarget = SelectedTarget is { } target && Observer is { } owner && _capabilities.Scans(DistanceSquared(owner, target))
            ? target : null;
        var selectionChanged = !ReferenceEquals(_notifiedObserver, Observer) ||
            !ReferenceEquals(_notifiedSelection, SelectedTarget) || !ReferenceEquals(_notifiedScan, ScanTarget);
        var changed = selectionChanged || contactsChanged || oldCount != ContactCount ||
            _notifiedPowered != _powered || _notifiedRadarRadius != RadarRadius ||
            _notifiedScannerRadius != _capabilities.ScannerRadius;
        _notifiedObserver = Observer;
        _notifiedSelection = SelectedTarget;
        _notifiedScan = ScanTarget;
        _notifiedPowered = _powered;
        _notifiedRadarRadius = RadarRadius;
        _notifiedScannerRadius = _capabilities.ScannerRadius;
        if (selectionChanged) SelectionChanged?.Invoke();
        if (changed) Changed?.Invoke();
    }

    public void HandleSelection(bool allied, bool nearest)
    {
        Refresh();
        if (Observer is not { } observer) return;
        ShipController? closest = null, first = null, next = null;
        var closestDistance = double.PositiveInfinity;
        var cycle = !nearest && SelectedTarget != null && observer.ShipRuntime.IsAllyOf(SelectedTarget.ShipRuntime) == allied;
        for (var i = 0; i < ContactCount; i++)
        {
            var ship = _contacts[i]!;
            if (observer.ShipRuntime.IsAllyOf(ship.ShipRuntime) != allied) continue;
            var distance = DistanceSquared(observer, ship);
            if (distance < closestDistance || distance == closestDistance && Compare(ship, closest) < 0)
            { closest = ship; closestDistance = distance; }
            if (Compare(ship, first) < 0) first = ship;
            if (cycle && Compare(ship, SelectedTarget) > 0 && Compare(ship, next) < 0) next = ship;
        }
        var chosen = cycle ? next ?? first : closest;
        if (chosen == null) return;
        Select(chosen);
        Refresh();
    }
    private static int Compare(ShipController left, ShipController? right) => right == null ? -1 :
        StringComparer.Ordinal.Compare(left.EntityId, right.EntityId);
    private void Select(ShipController? target)
    {
        if (ReferenceEquals(SelectedTarget, target)) return;
        if (SelectedTarget is { } previous)
        {
            previous.Releasing -= TargetReleased;
            previous.ShipRuntime.Changed -= TargetRuntimeChanged;
        }
        SelectedTarget = target;
        ScanTarget = null;
        if (target != null)
        {
            target.Releasing += TargetReleased;
            target.ShipRuntime.Changed += TargetRuntimeChanged;
        }
    }
    public void Dispose()
    {
        if (_disposed) return;
        Bind(null);
        _disposed = true;
        Changed = null;
        SelectionChanged = null;
    }
}
