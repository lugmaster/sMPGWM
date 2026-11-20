using System;
using Godot;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.ItemSystem;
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
    private double _scannerRadius = -1;
    public ShipController? Observer { get; private set; }
    public ShipController? SelectedTarget { get; private set; }
    public ShipController? ScanTarget { get; private set; }
    public int ContactCount { get; private set; }
    public double RadarRadius { get; private set; } = -1;
    public event Action? Changed;

    public ShipSensorController(GameWorld world) => _world = world;
    public ShipController GetContact(int index) => index >= 0 && index < ContactCount
        ? _contacts[index]! : throw new ArgumentOutOfRangeException(nameof(index));

    public void Bind(ShipController? ship)
    {
        if (_disposed || ReferenceEquals(Observer, ship)) return;
        if (Observer is { } previous)
        {
            previous.Equipment.Changed -= EquipmentChanged;
            previous.Runtime.Changed -= RuntimeChanged;
            previous.Releasing -= ObserverReleased;
        }
        Select(null);
        Observer = ship;
        if (ship != null)
        {
            ship.Equipment.Changed += EquipmentChanged;
            ship.Runtime.Changed += RuntimeChanged;
            ship.Releasing += ObserverReleased;
        }
        ReadEquipment();
        Refresh();
    }

    private void ObserverReleased(ShipController ship) => Bind(null);
    private void TargetReleased(ShipController ship) { Select(null); Refresh(); }
    private void TargetRuntimeChanged()
    {
        if (SelectedTarget is { Runtime.IsAlive: false }) { Select(null); Refresh(); }
    }
    private void RuntimeChanged()
    {
        var powered = Observer?.Runtime.PoweredSystemsAvailable == true;
        if (powered == _powered) return;
        Refresh();
    }
    private void EquipmentChanged(EquipmentSnapshot snapshot) { ReadEquipment(); Refresh(); }
    private void ReadEquipment()
    {
        RadarRadius = -1;
        _scannerRadius = -1;
        if (Observer is not { } ship) return;
        ReadRadii(ship, out var radar, out var scanner);
        RadarRadius = radar;
        _scannerRadius = scanner;
    }
    private static void ReadRadii(ShipController ship, out double radar, out double scanner)
    {
        radar = -1; scanner = -1;
        var slots = ship.Equipment.Snapshot.Slots;
        for (var i = 0; i < slots.Count; i++)
        {
            var item = slots[i];
            if (item?.Definition is RadarItemDefinition r && double.IsFinite(r.Radius) && r.Radius >= 0) radar = r.Radius;
            if (item?.Definition is ScannerItemDefinition s && double.IsFinite(s.Radius) && s.Radius >= 0) scanner = s.Radius;
        }
    }
    public static double Distance(ShipController observer, ShipController target)
    {
        var x = (double)target.GlobalPosition.X - observer.GlobalPosition.X;
        var y = (double)target.GlobalPosition.Y - observer.GlobalPosition.Y;
        return Math.Sqrt(x * x + y * y);
    }
    public static bool CanScan(ShipController observer, ShipController target)
    {
        if (ReferenceEquals(observer, target) || !observer.Runtime.PoweredSystemsAvailable || !target.Runtime.IsAlive) return false;
        ReadRadii(observer, out var radar, out var scanner);
        var distance = Distance(observer, target);
        return distance <= radar && distance <= scanner;
    }

    public void Refresh()
    {
        if (_disposed) return;
        var oldCount = ContactCount;
        ContactCount = 0;
        _powered = Observer?.Runtime.PoweredSystemsAvailable == true;
        var selectedFound = false;
        if (_powered && RadarRadius >= 0 && Observer is { } observer)
        {
            foreach (var ship in _world.Ships)
            {
                if (ReferenceEquals(ship, observer) || !ship.Runtime.IsAlive || !(Distance(observer, ship) <= RadarRadius)) continue;
                if (ContactCount == _contacts.Length) break;
                _contacts[ContactCount++] = ship;
                selectedFound |= ReferenceEquals(ship, SelectedTarget);
            }
        }
        for (var i = ContactCount; i < oldCount; i++) _contacts[i] = null;
        if (!selectedFound) Select(null);
        ScanTarget = SelectedTarget is { } target && Observer is { } owner && Distance(owner, target) <= _scannerRadius
            ? target : null;
        Changed?.Invoke();
    }

    public void HandleSelection(bool allied, bool nearest)
    {
        Refresh();
        if (Observer is not { } observer) return;
        ShipController? closest = null, first = null, next = null;
        var closestDistance = double.PositiveInfinity;
        var cycle = !nearest && SelectedTarget != null && observer.Runtime.IsAllyOf(SelectedTarget.Runtime) == allied;
        for (var i = 0; i < ContactCount; i++)
        {
            var ship = _contacts[i]!;
            if (observer.Runtime.IsAllyOf(ship.Runtime) != allied) continue;
            var distance = Distance(observer, ship);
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
            previous.Runtime.Changed -= TargetRuntimeChanged;
        }
        SelectedTarget = target;
        ScanTarget = null;
        if (target != null)
        {
            target.Releasing += TargetReleased;
            target.Runtime.Changed += TargetRuntimeChanged;
        }
    }
    public void Dispose()
    {
        if (_disposed) return;
        Bind(null);
        _disposed = true;
        Changed = null;
    }
}
