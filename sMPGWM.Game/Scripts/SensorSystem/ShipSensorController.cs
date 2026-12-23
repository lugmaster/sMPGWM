using System;
using Godot;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.AsteroidSystem;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.SpaceStationSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Scripts.SensorSystem;

public sealed class ShipSensorController : IDisposable
{
    private readonly GameWorld _world;
    private readonly ShipController?[] _contacts = new ShipController?[WorldTopology.MaxEntities];
    private readonly Vector2[] _pings = new Vector2[WorldTopology.MaxEntities];
    private bool _powered;
    private bool _disposed;
    private SensorCapabilities _capabilities = new(-1);
    private ShipController? _notifiedObserver;
    private SensorTarget? _notifiedSelection;
    private double _notifiedRange = -1;
    private bool _notifiedPowered;
    public ShipController? Observer { get; private set; }
    public SensorTarget? SelectedTarget { get; private set; }
    public NavigationWaypoint? Waypoint { get; private set; }
    public ShipController? ScanTarget => SelectedTarget?.Ship;
    public GameWorld World => _world;
    public bool IsAvailable => Observer?.ShipRuntime.PoweredSystemsAvailable == true && Range >= 0;
    public int ContactCount { get; private set; }
    internal ReadOnlySpan<Vector2> CloakPings => _pings.AsSpan(0, _pingCount);
    private int _pingCount;
    public double Range => _capabilities.Range;
    public event Action? Changed;
    public event Action? SelectionChanged;
    public event Action? WaypointChanged;

    public ShipSensorController(GameWorld world) => _world = world;
    public ShipController GetContact(int index) => index >= 0 && index < ContactCount
        ? _contacts[index]! : throw new ArgumentOutOfRangeException(nameof(index));

    public void Bind(ShipController? ship)
    {
        if (_disposed || ReferenceEquals(Observer, ship)) return;
        if (Observer is { } previous)
        {
            if (!previous.ShipRuntime.IsEnemy) previous.EquipmentController.Changed -= EquipmentChanged;
            previous.ShipRuntime.Changed -= RuntimeChanged;
            previous.Releasing -= ObserverReleased;
        }
        Select(null);
        Observer = ship;
        if (ship != null)
        {
            if (!ship.ShipRuntime.IsEnemy) ship.EquipmentController.Changed += EquipmentChanged;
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
        if (SelectedTarget?.Ship is { } ship &&
            (!ship.ShipRuntime.IsAlive || !ship.ShipRuntime.IsVisibleTo(Observer?.ShipRuntime)))
            Refresh();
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
        _capabilities = Observer?.SensorCapabilities ?? new(-1);
    }
    private static double DistanceSquared(ShipController observer, ShipController target)
        => DistanceSquared(observer.GlobalPosition, target.GlobalPosition);
    private static double DistanceSquared(Vector2 origin, Vector2 position)
    {
        var x = (double)position.X - origin.X;
        var y = (double)position.Y - origin.Y;
        return x * x + y * y;
    }
    public static bool CanScan(ShipController observer, ShipController target) =>
        !ReferenceEquals(observer, target) && target.ShipRuntime.IsAlive && target.ShipRuntime.IsVisibleTo(observer.ShipRuntime) &&
        CanScan(observer, target.GlobalPosition);

    internal static bool CanScan(ShipController observer, Vector2 position) =>
        observer.ShipRuntime.PoweredSystemsAvailable &&
        observer.SensorCapabilities.InRange(DistanceSquared(observer.GlobalPosition, position));

    internal static SpaceStationInstance? ResolveStationSelection(GameWorld world, ShipController observer, long selection) =>
        selection is < 0 and > -long.MaxValue && world.TryGetSpaceStation(-selection, out var station) &&
        world.IsSelectableSpaceStation(station) && CanScan(observer, station.Position) ? station : null;

    public void Refresh()
    {
        if (_disposed) return;
        var oldCount = ContactCount;
        ContactCount = 0;
        _pingCount = 0;
        _powered = Observer?.ShipRuntime.PoweredSystemsAvailable == true;
        var selectedFound = false;
        var contactsChanged = false;
        if (Observer is { } observer)
        {
            foreach (var ship in _world.Ships)
            {
                if (ship.ShipRuntime.IsCloaked) ship.ShipPresentation.ShowDefenses(observer);
                if (!_powered || Range < 0 || ReferenceEquals(ship, observer) || !ship.ShipRuntime.IsAlive) continue;
                if (!ship.ShipRuntime.IsVisibleTo(observer.ShipRuntime))
                {
                    if (ship.CloakPing is { } ping && _pingCount < _pings.Length &&
                        _capabilities.InRange(DistanceSquared(observer.GlobalPosition, ping.Position)))
                        _pings[_pingCount++] = ping.Position;
                    continue;
                }
                if (!_capabilities.InRange(DistanceSquared(observer, ship))) continue;
                if (ContactCount == _contacts.Length) break;
                contactsChanged |= !ReferenceEquals(_contacts[ContactCount], ship);
                _contacts[ContactCount++] = ship;
                selectedFound |= ReferenceEquals(ship, SelectedTarget?.Ship);
            }
            if (IsAvailable && SelectedTarget?.Station is { } station)
                selectedFound = _world.IsSelectableSpaceStation(station) &&
                    _capabilities.InRange(DistanceSquared(observer.GlobalPosition, station.Position));
            if (IsAvailable && SelectedTarget?.Asteroid is { } asteroid)
                selectedFound = _world.IsSelectableAsteroid(asteroid, SelectedTarget.AsteroidGeneration, SelectedTarget.MiningState) &&
                    _capabilities.InRange(DistanceSquared(observer.GlobalPosition, asteroid.Position));
        }
        for (var i = ContactCount; i < oldCount; i++) _contacts[i] = null;
        if (!selectedFound && SelectedTarget is { } lost)
        {
            var destroyed = lost.Ship?.ShipRuntime.IsAlive == false || lost.Station?.Runtime.Destroyed == true;
            var replacement = destroyed && Observer is { } active && lost.IsHostileTo(active.ShipRuntime)
                ? FindContact(active, ShipRelation.Hostile, null) : null;
            Select(replacement == null ? null : new SensorTarget(replacement));
        }
        var selectionChanged = !ReferenceEquals(_notifiedObserver, Observer) ||
            !ReferenceEquals(_notifiedSelection, SelectedTarget);
        var changed = selectionChanged || contactsChanged || oldCount != ContactCount ||
            _notifiedPowered != _powered || _notifiedRange != Range;
        _notifiedObserver = Observer;
        _notifiedSelection = SelectedTarget;
        _notifiedPowered = _powered;
        _notifiedRange = Range;
        if (selectionChanged) SelectionChanged?.Invoke();
        if (changed) Changed?.Invoke();
    }

    public bool SetWaypoint(Vector2 position)
    {
        if (_disposed || !IsAvailable || !position.IsFinite()) return false;
        SetWaypoint(new NavigationWaypoint(position));
        return true;
    }

    public bool SetCelestialWaypoint(int celestialIndex)
    {
        if (_disposed || !IsAvailable || _world.Universe is not { } universe ||
            (uint)celestialIndex >= (uint)universe.Bodies.Length) return false;
        SetWaypoint(new NavigationWaypoint(universe.Bodies[celestialIndex].Position, celestialIndex));
        return true;
    }

    public void ClearWaypoint() => SetWaypoint((NavigationWaypoint?)null);

    private void SetWaypoint(NavigationWaypoint? waypoint)
    {
        if (_disposed || Waypoint == waypoint) return;
        Waypoint = waypoint;
        WaypointChanged?.Invoke();
    }

    internal void SelectFirstHit(ShipController shooter, ShipController target)
    {
        if (SelectedTarget != null || !ReferenceEquals(Observer, shooter) || !CanScan(shooter, target)) return;
        Select(new SensorTarget(target));
        Refresh();
    }

    internal void SelectAsteroid(AsteroidInstanceRecord asteroid)
    {
        if (Observer is not { } observer || !CanScan(observer, asteroid.Position) ||
            !_world.TryGetAsteroidMiningState(asteroid.InstanceId, out var state) ||
            !_world.IsSelectableAsteroid(asteroid, state.Snapshot.Generation, state)) return;
        if (!ReferenceEquals(SelectedTarget?.Asteroid, asteroid) || SelectedTarget.AsteroidGeneration != state.Snapshot.Generation)
            Select(new SensorTarget(asteroid, state));
        Refresh();
    }

    public void HandleSelection(bool allied, bool nearest)
    {
        Refresh();
        if (Observer is not { } observer) return;
        var selectedShip = SelectedTarget?.Ship;
        var relation = allied ? ShipRelation.Allied : ShipRelation.Hostile;
        var cycle = !nearest && selectedShip != null && observer.ShipRuntime.RelationTo(selectedShip.ShipRuntime) == relation;
        var chosen = FindContact(observer, relation, cycle ? selectedShip : null);
        if (chosen == null || ReferenceEquals(chosen, selectedShip)) return;
        Select(new SensorTarget(chosen));
        Refresh();
    }

    private ShipController? FindContact(ShipController observer, ShipRelation relation, ShipController? after)
    {
        ShipController? chosen = null, first = null;
        var closestDistance = double.PositiveInfinity;
        for (var i = 0; i < ContactCount; i++)
        {
            var ship = _contacts[i]!;
            if (observer.ShipRuntime.RelationTo(ship.ShipRuntime) != relation) continue;
            if (after != null)
            {
                if (Compare(ship, first) < 0) first = ship;
                if (Compare(ship, after) > 0 && Compare(ship, chosen) < 0) chosen = ship;
                continue;
            }
            var distance = DistanceSquared(observer, ship);
            if (distance < closestDistance || distance == closestDistance && Compare(ship, chosen) < 0)
            { chosen = ship; closestDistance = distance; }
        }
        return chosen ?? first;
    }

    internal bool IsProtectedAt(Vector2 position)
    {
        if (Observer is not { } observer) return false;
        var runtime = observer.ShipRuntime;
        var allowed = runtime.AllowedWeaponTargets();
        if (allowed == TargetCategories.All) return false;
        var ship = ShipTargetPicker.Pick(_world, position);
        if (ship != null && ship.ShipRuntime.IsAlive)
            return !allowed.Allows(runtime, ship.ShipRuntime);
        return SelectedTarget?.Station is { } station &&
            !allowed.Allows(runtime.FactionId, station.Definition.FactionId, false) &&
            ReferenceEquals(_world.PickSpaceStation(position), station);
    }

    public void SelectAt(Vector2 position)
    {
        if (_disposed || !position.IsFinite()) return;
        Refresh();
        if (!IsAvailable || Observer is not { } observer) return;
        ShipController? chosen = null;
        var distance = float.PositiveInfinity;
        for (var i = 0; i < ContactCount; i++)
        {
            var ship = _contacts[i]!;
            if (!ShipTargetPicker.Contains(ship, position)) continue;
            var candidateDistance = position.DistanceSquaredTo(ship.DisplayedPosition);
            if (candidateDistance < distance || candidateDistance == distance && Compare(ship, chosen) < 0)
            {
                chosen = ship;
                distance = candidateDistance;
            }
        }
        var station = _world.PickSpaceStation(position);
        var asteroid = _world.PickAsteroid(position);
        var asteroidDistance = asteroid != null && _capabilities.InRange(DistanceSquared(observer.GlobalPosition, asteroid.Position))
            ? position.DistanceSquaredTo(asteroid.Position) : float.PositiveInfinity;
        if (station != null && _capabilities.InRange(DistanceSquared(observer.GlobalPosition, station.Position)) &&
            position.DistanceSquaredTo(station.Position) < distance && position.DistanceSquaredTo(station.Position) < asteroidDistance)
        {
            if (!ReferenceEquals(SelectedTarget?.Station, station)) Select(new SensorTarget(station));
            Refresh();
            return;
        }
        if (asteroid != null && asteroidDistance < distance)
        {
            SelectAsteroid(asteroid);
            return;
        }
        if (chosen != null)
        {
            if (!ReferenceEquals(SelectedTarget?.Ship, chosen)) Select(new SensorTarget(chosen));
        }
        else Select(null);
        Refresh();
    }
    private static int Compare(ShipController left, ShipController? right) => right == null ? -1 :
        StringComparer.Ordinal.Compare(left.EntityId, right.EntityId);
    private void Select(SensorTarget? target)
    {
        if (ReferenceEquals(SelectedTarget, target)) return;
        if (SelectedTarget?.Ship is { } previous)
        {
            previous.Releasing -= TargetReleased;
            previous.ShipRuntime.Changed -= TargetRuntimeChanged;
        }
        SelectedTarget = target;
        if (target?.Ship is { } ship)
        {
            ship.Releasing += TargetReleased;
            ship.ShipRuntime.Changed += TargetRuntimeChanged;
        }
    }
    public void Dispose()
    {
        if (_disposed) return;
        Bind(null);
        ClearWaypoint();
        _disposed = true;
        Changed = null;
        SelectionChanged = null;
        WaypointChanged = null;
    }
}
