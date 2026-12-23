using Godot;
using sMPGWM.Scripts.CollisionSystem;
using sMPGWM.Scripts.CombatSystem;
using sMPGWM.Scripts.EconomySystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.SpaceStationSystem;
using sMPGWM.Scripts.WorldSystem;
using sMPGWM.Tests.Support;

namespace sMPGWM.Tests.WorldSystem;

[Category("Godot")]
public sealed class StationDockingTests
{
    [System.Diagnostics.CodeAnalysis.SuppressMessage("NUnit", "NUnit1032", Justification = "TearDown clears and frees the Godot world.")]
    private GameWorld _world = null!;
    private SpaceStationInstance _station = null!;
    [System.Diagnostics.CodeAnalysis.SuppressMessage("NUnit", "NUnit1032", Justification = "The world owns and frees the ship in TearDown.")]
    private ShipController _ship = null!;

    [SetUp]
    public void SetUp()
    {
        _world = new GameWorld { AuthoritativeItems = true, Loadout = new StartLoadout() };
        TestSessionContext.InstallStations(_world);
        _station = _world.SpaceStations[0];
        _ship = Spawn(1);
        _world.StepSpaceStations(new SimulationStep(0));
    }

    [TearDown]
    public void TearDown() { _world.Clear(); _world.Free(); }

    private ShipController Spawn(int peer)
    {
        _world.Spawn(new ShipSpawnRecord(peer, Guid.NewGuid().ToString("N"), "fighter",
            _station.Position + new Vector2(400, 0), 0, Vector2.Zero));
        var ship = _world.Players[peer].ControlledShip!;
        Assert.That(ship.ShipRuntime.TryToggleWeaponSystems(0), Is.True);
        return ship;
    }

    private Vector2 Hub => _station.GetHubPosition(_ship.Docking.HubIndex);

    [Test]
    public void RestartingWeaponsAfterClearanceBlocksLandingUntilPoweredDownAgain()
    {
        Assert.That(_world.RequestLandingPermission(_ship, _station.Id, 0), Is.EqualTo(StationDockingResult.Granted));
        _ship.Position = Hub;
        var clearance = _ship.Docking;
        var tick = _ship.ShipRuntime.WeaponReactivationTick;
        Assert.That(_ship.ShipRuntime.TryToggleWeaponSystems(tick), Is.True);
        Assert.That(_world.TryLand(_ship, tick), Is.EqualTo(StationDockingResult.WeaponsActive));
        Assert.That(_ship.Docking, Is.EqualTo(clearance));
        Assert.That(_ship.ShipRuntime.TryToggleWeaponSystems(tick + 1), Is.True);
        Assert.That(_world.TryLand(_ship, tick + 1), Is.EqualTo(StationDockingResult.Landed));
    }

    [Test]
    public void OnlyRepeatedDamagingHitsRevokeClearanceAndOnlyForTheOffender()
    {
        _world.EnrollPlayer(1, "offender");
        _world.EnrollPlayer(2, "other");
        var other = Spawn(2);
        var wallet = _world.Players[1].Account!;
        var balance = wallet.Balance;
        var rule = _station.Definition;
        var warnings = new List<(int Peer, long Station)>();
        _world.StationCeaseFire += (peer, station) => warnings.Add((peer, station));
        Assert.That(_world.RequestLandingPermission(_ship, _station.Id, 0), Is.EqualTo(StationDockingResult.Granted));
        var reset = rule.HitResetTime / 1000;
        var damage = DamageRequest.Neutral(1);
        for (var i = 0; i < rule.ToleratedHits; i++)
        {
            _world.DamageSpaceStation(_station.Id, damage, 0, wallet.RuntimeId);
            _world.DamageSpaceStation(_station.Id, damage, 0, _world.Players[2].Account!.RuntimeId);
        }
        _world.DamageSpaceStation(_station.Id, DamageRequest.Neutral(0), 0, wallet.RuntimeId);
        _world.DamageSpaceStation(_station.Id, damage, 0);
        for (var i = 0; i < rule.ToleratedHits; i++)
            _world.DamageSpaceStation(_station.Id, damage, reset, wallet.RuntimeId);
        Assert.That(warnings, Is.Empty);
        Assert.That(_ship.Docking.HasPermission, Is.True);

        _world.DamageSpaceStation(_station.Id, damage, reset, wallet.RuntimeId);
        _world.DamageSpaceStation(_station.Id, damage, 2 * reset, wallet.RuntimeId);
        Assert.That(warnings, Is.EqualTo(new[] { (1, _station.Id) }));
        Assert.That(_ship.Docking.HasPermission, Is.False);
        Assert.That(_world.TryLand(_ship, 1000), Is.EqualTo(StationDockingResult.InvalidState));
        Assert.That(_world.RequestLandingPermission(_ship, _station.Id, 1000), Is.EqualTo(StationDockingResult.FineDue));
        Assert.That(_world.RequestLandingPermission(other, _station.Id, 1000), Is.EqualTo(StationDockingResult.Granted));
        Assert.That(_world.PayLandingFine(other, _station.Id), Is.EqualTo(StationDockingResult.InvalidState));
        Assert.That(_ship.ShipRuntime.TryToggleWeaponSystems(1000), Is.True);
        Assert.That(_world.PayLandingFine(_ship, _station.Id), Is.EqualTo(StationDockingResult.WeaponsActive));
        Assert.That(wallet.Balance, Is.EqualTo(balance));
        Assert.That(_ship.ShipRuntime.TryToggleWeaponSystems(1001), Is.True);
        _ship.Position = _station.Position + Vector2.Right * (StationDockingRules.CommunicationsRadius + 1);
        Assert.That(_world.PayLandingFine(_ship, _station.Id), Is.EqualTo(StationDockingResult.TooFarAway));
        _ship.Position = _station.Position;
        Assert.That(_world.PayLandingFine(_ship, _station.Id), Is.EqualTo(StationDockingResult.FinePaid));
        Assert.That(_world.PayLandingFine(_ship, _station.Id), Is.EqualTo(StationDockingResult.InvalidState));
        Assert.That(wallet.Balance, Is.EqualTo(balance - rule.LandingFine));
        Assert.That(wallet.Revision, Is.EqualTo(1));
        Assert.That(_world.RequestLandingPermission(_ship, _station.Id, 1001), Is.EqualTo(StationDockingResult.Granted));
    }

    [Test]
    public void ReconnectAndFailedPaymentDoNotClearAnOutstandingFine()
    {
        _world.EnrollPlayer(1, "offender");
        var wallet = _world.Players[1].Account!;
        for (var i = 0; i <= _station.Definition.ToleratedHits; i++)
            _world.DamageSpaceStation(_station.Id, DamageRequest.Neutral(1), 0, wallet.RuntimeId);
        var transfer = new CurrencyTransferService(_world.ItemStore);
        Assert.That(transfer.Transfer(wallet, _world.CreateTraderAccount(0), wallet.Balance), Is.True);
        _world.Despawn(1);
        _world.EnrollPlayer(3, "offender");
        var reconnected = Spawn(3);
        Assert.That(_world.PayLandingFine(reconnected, _station.Id), Is.EqualTo(StationDockingResult.InsufficientFunds));
        Assert.That(wallet.Balance, Is.Zero);
        Assert.That(_world.RequestLandingPermission(reconnected, _station.Id, 1), Is.EqualTo(StationDockingResult.FineDue));
        var other = _world.SpaceStations[1];
        reconnected.Position = other.Position;
        Assert.That(_world.RequestLandingPermission(reconnected, other.Id, 2), Is.EqualTo(StationDockingResult.Granted));
    }

    private void Dock(long tick = 0)
    {
        Assert.That(_world.RequestLandingPermission(_ship, _station.Id, tick), Is.EqualTo(StationDockingResult.Granted));
        _ship.Position = Hub + new Vector2(20, 0);
        Assert.That(_world.TryLand(_ship, tick), Is.EqualTo(StationDockingResult.Landed));
        _world.StepStationDocking(new SimulationStep(tick + 15));
        Assert.That(_ship.Docking.IsDocked, Is.True);
    }

    [Test]
    public void CloakSurvivesPermissionAndRejectedLandingButEndsOnAcceptedLanding()
    {
        _ship.ShipRuntime.AdvanceResources(0);
        _ship.ShipRuntime.StartCloak("cloak", 1, 40, 360, 1, null);
        Assert.That(_world.RequestLandingPermission(_ship, _station.Id, 1), Is.EqualTo(StationDockingResult.Granted));
        _ship.Position = Hub + Vector2.Right * (StationDockingRules.LandingRadius + 1);
        Assert.That(_world.TryLand(_ship, 2), Is.EqualTo(StationDockingResult.OutsideHub));
        Assert.That(_ship.ShipRuntime.IsCloaked, Is.True);
        _ship.Position = Hub;
        Assert.That(_world.TryLand(_ship, 3), Is.EqualTo(StationDockingResult.Landed));
        Assert.That(_ship.ShipRuntime.IsCloaked, Is.False);
        Assert.That(_ship.ShipRuntime.IsAbilityOnCooldown("cloak", new(Scripts.AbilitySystem.AbilitySourceKind.Equipment, "fixture", 1), 362), Is.True);
        Assert.That(_ship.ShipRuntime.IsAbilityOnCooldown("cloak", new(Scripts.AbilitySystem.AbilitySourceKind.Equipment, "fixture", 1), 363), Is.False);
    }

    [Test]
    public void RangeBoundaryAndReservationsDoNotDoubleBookOrExtendDeadline()
    {
        _ship.Position = _station.Position + new Vector2(1921, 0);
        Assert.That(_world.RequestLandingPermission(_ship, _station.Id, 0), Is.EqualTo(StationDockingResult.TooFarAway));
        _ship.Position = _station.Position + new Vector2(1920, 0);
        Assert.That(_world.RequestLandingPermission(_ship, _station.Id, 0), Is.EqualTo(StationDockingResult.Granted));
        var reservation = _ship.Docking;
        Assert.That(_world.RequestLandingPermission(_ship, _station.Id, 120), Is.EqualTo(StationDockingResult.Granted));
        Assert.That(_ship.Docking, Is.EqualTo(reservation));
        for (var peer = 2; peer <= _station.Definition.Presentation.HubPoints.Count; peer++)
        {
            var other = Spawn(peer);
            Assert.That(_world.RequestLandingPermission(other, _station.Id, 120), Is.EqualTo(StationDockingResult.Granted));
            Assert.That(other.Docking.HubIndex, Is.EqualTo(peer - 1));
        }
        Assert.That(_world.RequestLandingPermission(Spawn(10), _station.Id, 120), Is.EqualTo(StationDockingResult.NoFreeHubs));
    }

    [Test]
    public void UnusedPermissionExpiresAtDeadlineEvenWhenStationIsInactive()
    {
        var notifications = 0;
        _world.StationPermissionExpired += (ship, station, identity) =>
        {
            Assert.That(ship, Is.SameAs(_ship));
            Assert.That(station, Is.EqualTo(_station.Id));
            Assert.That(identity, Is.EqualTo(1));
            notifications++;
        };
        _world.RequestLandingPermission(_ship, _station.Id, 0);
        _ship.Position += new Vector2(100000, 0);
        _world.StepSpaceStations(new SimulationStep(1));
        Assert.That(_station.Active, Is.False);
        _world.StepStationDocking(new SimulationStep(2999));
        Assert.That(_ship.Docking.HasPermission, Is.True);
        _world.StepStationDocking(new SimulationStep(3000));
        Assert.That(_ship.Docking.HasPermission, Is.False);
        _world.StepStationDocking(new SimulationStep(3001));
        Assert.That(notifications, Is.EqualTo(1));
        _ship.Position = _station.Position;
        Assert.That(_world.RequestLandingPermission(_ship, _station.Id, 3002), Is.EqualTo(StationDockingResult.Granted));
        Assert.That(_ship.Docking.ReservationId, Is.EqualTo(2));
    }

    [Test]
    public void LandingLocksInputThroughExpiryAndIgnoresStaleMovementWhileDocked()
    {
        _world.RequestLandingPermission(_ship, _station.Id, 0);
        const float radius = 42;
        _ship.Position = Hub + Vector2.Right * (radius + 1);
        Assert.That(_world.TryLand(_ship, 2999), Is.EqualTo(StationDockingResult.OutsideHub));
        Assert.That(_ship.CollisionMask & CollisionLayers.Structure, Is.Zero);
        Assert.That(CollisionLayers.Hitscan & CollisionLayers.Structure, Is.Not.Zero);
        _ship.Position = Hub + Vector2.Right * radius;
        Assert.That(_world.TryLand(_ship, 2999), Is.EqualTo(StationDockingResult.Landed));
        _ship.SetInput(new ShipInputState(Vector2.One, 1, true, true, true, false));
        _ship.Simulate(1d / 60);
        Assert.That(_ship.ShipInputState.Direction, Is.EqualTo(Vector2.Zero));
        Assert.That(_ship.ShipInputState.FireMask, Is.Zero);
        _world.StepStationDocking(new SimulationStep(3006));
        Assert.That(_ship.Position.X, Is.InRange(Hub.X + 1, Hub.X + radius - 1));
        Assert.That(_ship.Docking.Phase, Is.EqualTo(StationDockingPhase.Landing));
        _world.StepStationDocking(new SimulationStep(3014));
        Assert.That(_ship.Docking.IsDocked, Is.True);
        Assert.That(_ship.Position, Is.EqualTo(Hub));
        _world.StepStationDocking(new SimulationStep(6000));
        Assert.That(_ship.Docking.IsDocked, Is.True);
        var hub = Hub;
        _ship.Restore(hub + new Vector2(100, 100), 2, Vector2.One * 100,
            new ShipInputState(Vector2.One, 1, true, true, true, false));
        _ship.Simulate(1d / 60);
        Assert.That(_ship.Position, Is.EqualTo(hub));
        Assert.That(_ship.Velocity, Is.EqualTo(Vector2.Zero));
        Assert.That(_ship.ShipInputState.Direction, Is.EqualTo(Vector2.Zero));
    }

    [Test]
    public void DockedProtectionRequiresStationPowerEvenWhileShieldChargeRemains()
    {
        Dock();
        var runtime = _station.Runtime;
        Assert.That(_ship.ShipRuntime.StationProtectionAvailable, Is.True);
        Assert.That(runtime.TrySpendEnergy(runtime.Energy), Is.True);
        Assert.That(runtime.Shield, Is.Positive);
        Assert.That(_ship.ShipRuntime.StationProtectionAvailable, Is.False);
        runtime.Refresh(runtime.LastRefreshTime + SimulationTiming.DeltaSeconds);
        Assert.That(_ship.ShipRuntime.StationProtectionAvailable, Is.True);
    }

    [Test]
    public void DockedProtectionTracksStationShieldAndDestructionForcesRelease()
    {
        Dock();
        var health = _ship.ShipRuntime.Health.Current;
        var stationShield = _station.Runtime.Shield;
        var damage = _ship.ShipRuntime.ResolveDamage(30);
        Assert.That(damage.HealthDamage, Is.Zero);
        Assert.That(_ship.ShipRuntime.Health.Current, Is.EqualTo(health));
        Assert.That(_station.Runtime.Shield, Is.EqualTo(stationShield));
        _world.DamageSpaceStation(_station.Id, stationShield, .25);
        Assert.That(_ship.Docking.IsDocked, Is.True);
        Assert.That(_ship.ShipRuntime.StationProtectionAvailable, Is.False);
        _ship.ShipRuntime.SetShieldCurrent(0);
        Assert.That(_ship.ShipRuntime.ResolveDamage(30).HealthDamage, Is.GreaterThan(0));
        _world.DamageSpaceStation(_station.Id, 100000, .25);
        Assert.That(_ship.Docking.HasPermission, Is.False);
        Assert.That(_ship.ShipRuntime.Shield.Current, Is.Zero);
    }

    [Test]
    public void DockedResourcesDoNotDrainAndVoluntaryLiftoffRefillsOnlyShield()
    {
        Dock();
        var energy = _ship.ShipRuntime.Energy.Current;
        for (var tick = 16; tick < 76; tick++) _ship.ShipRuntime.AdvanceResources(tick);
        Assert.That(_ship.ShipRuntime.Energy.Current, Is.GreaterThanOrEqualTo(energy));
        _ship.ShipRuntime.SetShieldCurrent(0);
        energy = _ship.ShipRuntime.Energy.Current;
        Assert.That(_world.TryLiftOff(_ship), Is.EqualTo(StationDockingResult.LiftedOff));
        Assert.That(_ship.ShipRuntime.Shield.Current, Is.EqualTo(_ship.ShipRuntime.Shield.Capacity));
        Assert.That(_ship.ShipRuntime.Energy.Current, Is.EqualTo(energy));
        Assert.That(_ship.Docking.ControlsLocked, Is.False);
        Assert.That(_ship.Docking.HasPermission, Is.False);
    }

    [Test]
    public void LandingAtDeadlineIsRejectedAndControlTransferReleasesHub()
    {
        _world.RequestLandingPermission(_ship, _station.Id, 0);
        _ship.Position = Hub;
        Assert.That(_world.TryLand(_ship, 3000), Is.EqualTo(StationDockingResult.InvalidState));
        _world.RequestLandingPermission(_ship, _station.Id, 3001);
        _world.Players[1].AssignShip(null);
        Assert.That(_ship.Docking.HasPermission, Is.False);
    }

    [Test]
    public void DockedEnergyReceivesProductionWithoutEquipmentConsumption()
    {
        using var runtime = ShipRuntimeFixture.WithCombatSystems();
        Assert.That(runtime.TrySpendEnergy(runtime.Energy.Capacity), Is.True);
        runtime.SetStationDocking(true, true, _station.Runtime);
        for (var tick = 0; tick < 60; tick++) runtime.AdvanceResources(tick);
        Assert.That(runtime.Energy.Current, Is.EqualTo(runtime.ResolvedShipStats.EnergyProduction).Within(.00001));
        Assert.That(runtime.TrySpendEnergy(1), Is.False);
        runtime.SetStationDocking(false, false, null);
        for (var tick = 60; tick < 120; tick++) runtime.AdvanceResources(tick);
        Assert.That(runtime.Energy.Current, Is.EqualTo(2 * runtime.ResolvedShipStats.EnergyProduction -
            runtime.ResolvedShipStats.EnergyConsumption).Within(.00001));
    }
}
