using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Godot;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.AsteroidSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.ItemSystem.Hotbar;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.SpaceStationSystem;
using sMPGWM.Scripts.UtilitySystem;
using sMPGWM.Scripts.WeaponSystem;

namespace sMPGWM.Scripts.WorldSystem;

public partial class GameWorld
{
    private static ulong MaximumItemIdentity(ItemContainerState container)
    {
        var maximum = container.Id.Value;
        foreach (var item in container.Slots)
        {
            if (item == null) continue;
            maximum = Math.Max(maximum, item.Id.Value);
            foreach (var runtime in item.RuntimeSlots)
                if (runtime != null) maximum = Math.Max(maximum, runtime.Id.Value);
        }
        if (maximum >= long.MaxValue) throw new ArgumentException("Invalid restored item or container identity.");
        return maximum;
    }

    private static void ValidateItemDeadlines(ItemEntity item, long tick)
    {
        for (var index = 0; index < item.CooldownDeadlineTicks.Length; index++)
        {
            var deadline = item.CooldownDeadlineTicks[index];
            if (deadline < 0 || deadline - tick > item.ItemDefinition.Abilities[index].CooldownTicks)
                throw new ArgumentException("Restored item cooldown exceeds the configured duration.");
        }
    }

    private static void ValidateWeaponContinuity(ItemContainerState container, long completedTick, ShipRuntimeState? runtime = null)
    {
        foreach (var item in container.Slots)
        {
            if (item == null) continue;
            ValidateItemDeadlines(item, completedTick);
            foreach (var installed in item.RuntimeSlots)
                if (installed != null) ValidateItemDeadlines(installed, completedTick);
            if ((item.ItemDefinition is ToolItemDefinition) != (item.ToolRuntimeState != null))
                throw new ArgumentException("Restored tool state does not match its item.");
            if (item.ItemDefinition is ToolItemDefinition tool && item.ToolRuntimeState is { } pulse &&
                pulse.NextPulseTick > completedTick && pulse.NextPulseTick - completedTick >
                Math.Max(1, GamePlaySystem.SimulationTiming.MillisecondsToTicks(tool.PulseInterval * 1000)))
                throw new ArgumentException("Restored tool cadence is ahead of the completed world tick.");
            if ((item.ItemDefinition is WeaponItemDefinition) != (item.WeaponRuntimeState != null) ||
                item.WeaponRuntimeState is { } cadence && cadence.LastAcceptedTick > completedTick)
                throw new ArgumentException("Restored weapon state does not match its item or completed tick.");
            if (item.WeaponRuntimeState is not { IsReloading: true } state) continue;
            if (runtime == null || runtime.WeaponReactivationTick != 0 ||
                state.ReloadStartTick > completedTick || state.ReloadDeadlineTick <= completedTick)
                throw new ArgumentException("Restored reload requires an equipped, powered weapon in the current tick domain.");
            foreach (var condition in runtime.Conditions)
                if (condition is "dead" or "energyDepleted") throw new ArgumentException("Unavailable ships cannot retain reloads.");
        }
    }

    private RestoredWorldState? _restoredState;
    public bool IsRestored => _restoredState != null;
    public long InitialCompletedTick { get; private set; }

    public RestoredWorldState CaptureState(long completedTick, long abilitySequence, ItemHotbarSnapshot? localHotbar = null)
    {
        if (!AuthoritativeItems) throw new InvalidOperationException("Only an authoritative world can be captured.");
        var ships = new RestoredShipState[_entities.Count];
        var index = 0;
        foreach (var ship in _entities.Values)
            ships[index++] = ship.CaptureRestorationState() with { Docking = ship.Docking };
        var players = new RestoredPlayerState[_players.Count];
        index = 0;
        foreach (var owner in _players.Values)
            players[index++] = new RestoredPlayerState(new ParticipantBinding(owner.ControllingPeerId,
                owner.ControlGeneration, owner.ControlledShip?.EntityId ?? ""))
            {
                SpawnOrigin = owner.SpawnOrigin, SpawnRotation = owner.SpawnRotation,
                RespawnDeadlineTick = owner.RespawnDeadlineTick
            };
        return new RestoredWorldState(completedTick, abilitySequence, _spawnIndex, ships, players, localHotbar,
            Asteroids == null ? null : new RestoredAsteroidState(_asteroidAssets!.Checksum, CaptureAsteroidPopulation(), CaptureAsteroidMining()), _loot?.Capture(),
            SpaceStations.Count == 0 ? null : RestoredSpaceStationState.Capture(this),
            Projectiles.Active, CollectionsMarshal.AsSpan(Areas), AreaRevision, CollectionsMarshal.AsSpan(Orbs))
        {
            Universe = Universe, EconomyWorldIdentity = EconomyWorldIdentity, Accounts = CaptureAccounts(),
            StationHits = new Dictionary<(long, long), (int, double)>(_stationHits)
        };
    }

    public void RestoreState(RestoredWorldState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (Universe != null && state.Universe != null && Universe.Identity != state.Universe.Identity)
            throw new InvalidOperationException("Restored universe does not match the running world.");
        if (ReferenceEquals(state, _restoredState)) return;
        if (!AuthoritativeItems || _restoredState != null || Asteroids != null || _spaceStations.Count != 0 ||
            _accounts.Count != 0 || _players.Count != 0 || _entities.Count != 0 || !ItemStore.IsEmpty)
            throw new InvalidOperationException("World restoration requires a fresh authoritative world.");
        if (state.SpaceStations is { } stations)
        {
            if (SpaceStationPreparation.Current == null || stations.ContentChecksum != SpaceStationPreparation.Checksum)
                throw new ArgumentException("Restored station content is incompatible with prepared assets.");
            if (state.Universe == null) throw new ArgumentException("Restored stations require a universe.");
            foreach (var station in stations.Stations)
            {
                if (station.DefinitionIndex >= GameplayDefinitions.Current.SpaceStations.All.Count)
                    throw new ArgumentException("Unknown restored station definition.");
                var definition = GameplayDefinitions.Current.SpaceStations.All[station.DefinitionIndex];
                if (station.Health > definition.Health || station.Shield > definition.ShieldCapacity ||
                    station.Energy > definition.EnergyStorage || station.ShieldDowntimeRemaining > definition.DownTime / 1000)
                    throw new ArgumentException("Restored station resources exceed definition capacities.");
                var planetFound = false;
                foreach (var body in state.Universe.Bodies)
                    if (body.Id == station.PlanetId && body.Role == UniverseSystem.UniverseBodyRole.Planet) { planetFound = true; break; }
                if (!planetFound) throw new ArgumentException("Unknown restored station planet.");
            }
        }
        PreparedAsteroidCatalogue? asteroidAssets = null;
        if (state.Asteroids is { } asteroids)
        {
            asteroidAssets = AsteroidPreparation.Current ?? throw new InvalidOperationException("Prepare asteroid assets before restoring asteroid state.");
            if (asteroids.ContentChecksum != asteroidAssets.Checksum)
                throw new ArgumentException("Restored asteroid content is incompatible with the prepared catalogue; restart with matching content.");
            AsteroidPopulationValidator.Validate(asteroidAssets.Definitions, asteroids.Layout.Fields, asteroids.Layout.Instances);
            foreach (var saved in state.Ships)
            {
                if (saved?.Entity == null || !saved.Entity.Position.IsFinite() || !float.IsFinite(saved.Entity.Rotation))
                    throw new ArgumentException("Missing restored ship or invalid restored transform.");
                var definition = GameplayDefinitions.Current.Ships.GetById(saved.Entity.ShipId);
                var polygon = ShipPreparation.Get(definition.Presentation).Collider;
                var transform = new Transform2D(saved.Entity.Rotation, saved.Entity.Position);
                AsteroidShipClearance.Validate(polygon, transform, asteroidAssets, asteroids.Layout, asteroids.MiningById);
            }
        }
        foreach (ref readonly var area in state.Areas.Span)
            if (!area.IsValid(GameplayDefinitions.Current, state.CompletedTick))
                throw new ArgumentException("Invalid restored cloud effect, geometry or lifetime.");
        var entities = new EntitySpawnRecord[state.Ships.Count];
        var shipInstances = new HashSet<Guid>();
        for (var i = 0; i < entities.Length; i++)
        {
            var saved = state.Ships[i] ?? throw new ArgumentException("Missing restored ship.");
            if (saved.ShipInstanceId == Guid.Empty || !shipInstances.Add(saved.ShipInstanceId))
                throw new ArgumentException("Invalid restored ship instance.");
            if (!saved.Docking.IsValid) throw new ArgumentException("Invalid restored docking state.");
            entities[i] = saved.Entity;
            if (saved.Entity == null || saved.Runtime == null || saved.Runtime.Behaviours == null ||
                saved.Runtime.AuthoritativeTick > state.CompletedTick)
                throw new ArgumentException("Restored runtime is ahead of the completed world tick.");
            if (saved.Runtime.BaseStats.HealthCapacity > 0 && saved.Runtime.HealthCurrent == 0 && saved.Entity.Velocity != Vector2.Zero)
                throw new ArgumentException("A restored wreck must have zero velocity.");
            foreach (var behaviour in saved.Runtime.Behaviours)
            {
                if (behaviour.RuntimeId > state.AbilitySequence || !behaviour.IsSourceBound && behaviour.Deadline <= state.CompletedTick)
                    throw new ArgumentException("Restored effects are expired or would reuse an effect identity.");
                if (behaviour.Source.Kind == BehaviourSourceKind.Area && (state.Universe == null || behaviour.Source.Index < 1 ||
                    behaviour.Source.Index > state.Universe.Bodies.Length))
                    throw new ArgumentException("Restored area source is not part of the universe.");
                if (behaviour.Source.Kind == BehaviourSourceKind.Cloud)
                {
                    if (behaviour.FadeDeadline > state.CompletedTick) continue;
                    var covered = false;
                    foreach (ref readonly var area in state.Areas.Span)
                    {
                        var effect = (CreateAreaEffect)GameplayDefinitions.Current.Effects.All[area.Effect];
                        if (!behaviour.CoveredBy(area) || effect.BehaviourId != behaviour.DefinitionId ||
                            !area.AffectedTargets.Allows(area.Faction, saved.Runtime.FactionId, area.CasterId == saved.Entity.EntityId) ||
                            saved.Entity.Position.DistanceSquaredTo(area.Centre) > area.Radius * area.Radius) continue;
                        covered = true;
                        break;
                    }
                    if (!covered || behaviour.FadeDeadline != 0)
                        throw new ArgumentException("Restored cloud status requires an active source or a pending fade.");
                }
            }
        }
        var bindings = new ParticipantBinding[state.Players.Count];
        for (var i = 0; i < bindings.Length; i++)
        {
            bindings[i] = (state.Players[i] ?? throw new ArgumentException("Missing restored participant.")).Binding
                ?? throw new ArgumentException("Missing restored ownership binding.");
            var player = state.Players[i];
            if (player.SpawnOrigin is { } origin && !origin.IsFinite() || !float.IsFinite(player.SpawnRotation) ||
                player.RespawnDeadlineTick < -1 || player.RespawnDeadlineTick > SnapshotEnvelope.MaxTick)
                throw new ArgumentException("Invalid restored respawn metadata.");
        }
        if (!new WorldTopology(bindings, entities).IsValid()) throw new ArgumentException("Invalid restored world topology.");

        // Reserve saved identities before constructing ships.
        ulong maximumItemIdentity = 0;
        foreach (ref readonly var orb in state.Orbs.Span)
        {
            if (!orb.IsValid(GameplayDefinitions.Current, state.CompletedTick))
                throw new ArgumentException("Invalid restored orb effect, geometry or lifetime.");
            maximumItemIdentity = Math.Max(maximumItemIdentity, (ulong)orb.Owner);
        }
        var turretIds = new HashSet<ulong>();
        void ValidateTurrets(MountedTurrets.State[] turrets)
        {
            foreach (var turret in turrets)
            {
                if (turret.Id is 0 or >= long.MaxValue || !turretIds.Add(turret.Id) ||
                    turret.Weapon is not { Capacity: 0 } weapon || weapon.LastAcceptedTick > state.CompletedTick)
                    throw new ArgumentException("Invalid restored turret identity or timing.");
                maximumItemIdentity = Math.Max(maximumItemIdentity, turret.Id);
            }
        }
        if (state.SpaceStations != null)
            foreach (var turrets in state.SpaceStations.Turrets.Values) ValidateTurrets(turrets);
        foreach (var flight in state.Projectiles)
        {
            var profiles = GameplayDefinitions.Current.WeaponPresentations.All;
            if (flight.Profile >= profiles.Count || profiles[flight.Profile].DeliveryType != WeaponDeliveryType.Projectile)
                throw new ArgumentException("Invalid restored projectile presentation.");
            var definition = flight.Definition!;
            if (!GameplayDefinitions.Current.Projectiles.TryGetById(definition.Id, out var configured) ||
                configured.Flight.Collision != definition.Flight.Collision ||
                configured.Flight.ExpireWithoutImpact != definition.Flight.ExpireWithoutImpact ||
                (configured.Flight.Guidance == null) != (definition.Flight.Guidance == null) ||
                !ReferenceEquals(configured.Abilities, definition.Abilities))
                throw new ArgumentException("Invalid restored projectile configuration.");
            if ((flight.Item & ProjectileEvent.AbilityFlag) == 0)
                maximumItemIdentity = Math.Max(maximumItemIdentity, flight.Item);
        }
        var equippedShips = 0;
        foreach (var ship in state.Ships)
        {
            ValidateTurrets(ship.Runtime.Turrets);
            if (GameplayDefinitions.Current.Ships.GetById(ship.Entity.ShipId).Enemy != null)
            {
                if (ship.Inventory != null || ship.Equipment != null || ship.WeaponGroupConfiguration.Bindings.Count != 0 || ship.EquippedConsumables.Count != 0 ||
                    ship.AbilitySelection.Count != 0 ||
                    ship.Docking.HasPermission || ship.Runtime.AfterburnerActive || ship.Runtime.ToolEnergyConsumption != 0)
                    throw new ArgumentException("Invalid player systems on an enemy ship.");
                ShipRuntime.ValidateEnemyWeapon(ship.Runtime.EnemyWeapon, state.CompletedTick);
                maximumItemIdentity = Math.Max(maximumItemIdentity, ship.Runtime.EnemyWeapon!.Value.Item);
                continue;
            }
            if (ship.Inventory == null || ship.Equipment == null || ship.HostileShipAgentState != null || ship.Runtime.EnemyWeapon != null)
                throw new ArgumentException("Invalid restored player ship systems.");
            ValidateWeaponContinuity(ship.Inventory, state.CompletedTick);
            ValidateWeaponContinuity(ship.Equipment, state.CompletedTick, ship.Runtime);
            equippedShips++;
            maximumItemIdentity = Math.Max(maximumItemIdentity, MaximumItemIdentity(ship.Equipment));
            maximumItemIdentity = Math.Max(maximumItemIdentity, MaximumItemIdentity(ship.Inventory));
        }
        foreach (var row in state.Loot)
            maximumItemIdentity = Math.Max(maximumItemIdentity, Math.Max((ulong)row.Id, MaximumItemIdentity(row.Items)));
        RuntimeIds.ReserveThrough(maximumItemIdentity);

        var previousStore = ItemStore;
        var store = new ItemStore();
        var loot = new WorldLootStore(store);
        var ships = new Dictionary<string, ShipController>(entities.Length, StringComparer.Ordinal);
        var players = new Dictionary<int, PlayerSession>(bindings.Length);
        var records = new Dictionary<int, ShipSpawnRecord>(bindings.Length);
        var containers = new ItemContainerRestoration[equippedShips * 2];
        var agents = new List<GamePlaySystem.HostileShipAgent>();
        var installGroups = new Action[equippedShips];
        var equipped = 0;
        try
        {
            for (var i = 0; i < entities.Length; i++)
            {
                var record = entities[i];
                var ship = ShipFactory.Create(GameplayDefinitions.Current.Ships.GetById(record.ShipId), record.EntityId,
                    record.Position, record.Rotation, record.Velocity, store, true, initializeResources: false);
                ships.Add(record.EntityId, ship);
                var saved = state.Ships[i];
                if (ship.Definition.Enemy == null)
                {
                    installGroups[equipped] = ship.PrepareRestorationContainers(saved, out containers[equipped * 2], out containers[equipped * 2 + 1]);
                    equipped++;
                }
                if (saved.HostileShipAgentState != null)
                {
                    var agent = new GamePlaySystem.HostileShipAgent(saved.HostileShipAgentState);
                    agents.Add(agent);
                    agent.AssignShip(ship);
                }

            }
            for (var i = 0; i < bindings.Length; i++)
            {
                var binding = bindings[i];
                var owner = new PlayerSession() { ControllingPeerId = binding.Peer };
                players.Add(binding.Peer, owner);
                owner.AssignShip(binding.Entity == "" ? null : ships[binding.Entity]);
                owner.ApplyGeneration(binding.Generation);
                var savedPlayer = state.Players[i];
                owner.SpawnOrigin = savedPlayer.SpawnOrigin ?? owner.ControlledShip?.Position ?? Vector2.Zero;
                owner.SpawnRotation = savedPlayer.SpawnRotation;
                owner.RespawnDeadlineTick = savedPlayer.RespawnDeadlineTick;
                if (owner.ControlledShip is { } ship)
                    records.Add(binding.Peer, new ShipSpawnRecord(binding.Peer, ship.EntityId, ship.Definition.Name,
                        ship.Position, ship.Rotation, ship.Velocity));
            }
            store.Restore(containers, () => { foreach (var install in installGroups) install(); });
            foreach (var saved in state.Ships)
            {
                var ship = ships[saved.Entity.EntityId];
                ship.ApplyRestorationState(saved);
            }
            loot.Restore(state.Loot);
            RestoreAccounts(state, players);
            // Station baselines create trader inventories in the world's current store.
            ClearCrafting();
            ClearTraders();
            ItemStore = store;
            if (Universe == null && state.Universe != null) InstallUniverse(state.Universe);
            if (state.SpaceStations != null)
            {
                var stationRows = new SpaceStationSnapshot[state.SpaceStations.Stations.Count];
                for (var i = 0; i < stationRows.Length; i++) stationRows[i] = state.SpaceStations.Stations[i];
                if (!ApplySpaceStations(stationRows, true)) throw new ArgumentException("Invalid restored station population.");
                RestoreStationSpawners(state.SpaceStations.Spawners, ships);
                foreach (var station in _spaceStations)
                    if (station.Turrets is { } turrets)
                        turrets.Restore(state.SpaceStations.Turrets.GetValueOrDefault(station.Id) ?? []);
                if (state.StationHits is { } hits)
                    foreach (var (key, value) in hits) _stationHits.Add(key, value);
            }
            foreach (var ship in ships.Values) AddChild(ship);
            if (state.Asteroids != null)
            {
                if (state.Asteroids.Mining.Count > 0)
                {
                    var mining = new AsteroidMiningSnapshot[state.Asteroids.Mining.Count];
                    for (var i = 0; i < mining.Length; i++) mining[i] = state.Asteroids.Mining[i];
                    if (!ApplyAsteroidMiningStates(mining, true)) throw new ArgumentException("Invalid restored mining state.");
                }
                InstallAsteroids(asteroidAssets!, state.Asteroids.Layout);
            }
        }
        catch
        {
            ItemStore = previousStore;
            ClearSpaceStations();
            ClearPlayerAccounts();
            loot.Dispose();
            foreach (var agent in agents) agent.Dispose();
            foreach (var owner in players.Values) owner.Dispose();
            foreach (var ship in ships.Values)
                if (IsInstanceValid(ship)) { ship.ReleaseResources(); ship.Free(); }
            throw;
        }

        _loot = loot;
        _entities = ships;
        TopologyChanged();
        foreach (var ship in ships.Values) WireEntityLifetime(ship);
        foreach (var agent in agents) RegisterAgent(agent);
        _players = players;
        RestoreStationDocking(state);
        _records = records;
        _spawnIndex = state.NextSpawnIndex;
        Projectiles.Restore(state.Projectiles, state.CompletedTick);
        ReplaceAreas(state.Areas.Span, state.Orbs.Span, state.AreaRevision);
        InitialCompletedTick = state.CompletedTick;
        _restoredState = state;
        if (Universe == null && state.Universe != null) InstallUniverse(state.Universe);
        foreach (var owner in players.Values)
        {
            owner.ControlledShipChanged += TrackBinding;
            owner.BindingRevisionChanged += TopologyChanged;
        }
        foreach (var ship in ships.Values) EntitySpawned?.Invoke(ship);
        SetLocalParticipant(players.GetValueOrDefault(_localPeer));
    }

    private void RestoreStationDocking(RestoredWorldState state)
    {
        var occupied = new HashSet<(long Station, int Hub)>();
        foreach (var saved in state.Ships)
        {
            var ship = _entities[saved.Entity.EntityId];
            var docking = saved.Docking;
            var valid = ValidateDockingState(ship, docking);
            if (docking.HasPermission)
            {
                valid &= docking.PermissionExpiresTick - StationDockingRules.PermissionDurationTicks <= state.CompletedTick &&
                    docking.LandingStartTick <= state.CompletedTick &&
                    (docking.ControlsLocked || docking.PermissionExpiresTick > state.CompletedTick);
                if (valid) valid = occupied.Add((docking.StationId, docking.HubIndex));
            }
            if (!valid)
                docking = new StationDockingState
                {
                    Revision = Math.Min(docking.Revision + 1, long.MaxValue - 1),
                    ReservationId = docking.ReservationId
                };
            ApplyDockingState(ship, docking, presentTransition: false);
        }
    }
}
