using System;
using System.Collections.Generic;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.ItemSystem.Hotbar;
using sMPGWM.Scripts.MovementSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.ProjectileSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WeaponSystem;

namespace sMPGWM.Scripts.WorldSystem;

/// <summary>In-memory authoritative state at a completed physics step, independent of a storage format.</summary>
public sealed class RestoredWorldState
{
    public long CompletedTick { get; }
    public long AbilitySequence { get; }
    public int NextSpawnIndex { get; }
    public IReadOnlyList<RestoredShipState> Ships { get; }
    public IReadOnlyList<RestoredPlayerState> Players { get; }
    internal string? EconomyWorldIdentity { get; init; }
    internal IReadOnlyDictionary<string, (long Id, long Balance, long Revision, int Peer)>? Accounts { get; init; }
    internal IReadOnlyDictionary<(long Station, long Account), (int Hits, double LastHit)>? StationHits { get; init; }
    public ItemHotbarSnapshot? LocalHotbar { get; }
    public RestoredAsteroidState? Asteroids { get; }
    public RestoredSpaceStationState? SpaceStations { get; }
    public IReadOnlyList<WorldLootSnapshot> Loot { get; }
    public IReadOnlyList<ProjectileFlight> Projectiles { get; }
    public ReadOnlyMemory<TemporaryArea> Areas { get; }
    public ReadOnlyMemory<DeployedOrb> Orbs { get; }
    public long AreaRevision { get; }
    public UniverseSystem.UniverseManifest? Universe { get; init; }

    public RestoredWorldState(long completedTick, long abilitySequence, int nextSpawnIndex,
        IReadOnlyList<RestoredShipState> ships, IReadOnlyList<RestoredPlayerState> players,
        ItemHotbarSnapshot? localHotbar = null, RestoredAsteroidState? asteroids = null, IReadOnlyList<WorldLootSnapshot>? loot = null,
        RestoredSpaceStationState? spaceStations = null, ReadOnlySpan<ProjectileFlight> projectiles = default,
        ReadOnlySpan<TemporaryArea> areas = default, long areaRevision = 0, ReadOnlySpan<DeployedOrb> orbs = default)
    {
        if (ships.Count > WorldTopology.MaxEntities || players.Count > MovementWire.MaxPlayers ||
            completedTick < 0 || completedTick >= MovementWire.MaxTick || abilitySequence < 0 ||
            abilitySequence == long.MaxValue || nextSpawnIndex < 0 || nextSpawnIndex == int.MaxValue)
            throw new ArgumentException("Invalid restored world continuity metadata.");
        CompletedTick = completedTick;
        AbilitySequence = abilitySequence;
        NextSpawnIndex = nextSpawnIndex;
        var shipCopy = new RestoredShipState[ships.Count];
        for (var i = 0; i < shipCopy.Length; i++) shipCopy[i] = ships[i];
        var playerCopy = new RestoredPlayerState[players.Count];
        for (var i = 0; i < playerCopy.Length; i++) playerCopy[i] = players[i];
        Ships = Array.AsReadOnly(shipCopy);
        Players = Array.AsReadOnly(playerCopy);
        LocalHotbar = localHotbar;
        Asteroids = asteroids;
        SpaceStations = spaceStations;
        if (spaceStations != null)
            foreach (var station in spaceStations.Stations)
                if (station.LastRefreshTime > completedTick * GamePlaySystem.SimulationTiming.DeltaSeconds)
                    throw new ArgumentException("Restored station refresh time exceeds completed world time.");
        var lootCopy = new WorldLootSnapshot[loot?.Count ?? 0];
        for (var i = 0; i < lootCopy.Length; i++) lootCopy[i] = loot![i];
        WorldLootStore.Validate(lootCopy);
        Loot = Array.AsReadOnly(lootCopy);
        if (projectiles.Length > ProjectilePool.Capacity) throw new ArgumentException("Too many restored projectiles.");
        if (!projectiles.IsEmpty)
        {
            var identities = new HashSet<(ulong, long)>();
            foreach (ref readonly var flight in projectiles)
            {
                if (!Guid.TryParseExact(flight.ShooterId, "N", out _) || flight.FactionId < 0 ||
                    flight.ShooterInstanceId == Guid.Empty || flight.Generation is < 0 or > SnapshotEnvelope.MaxTick ||
                    flight.AttackerAccountId is < 0 or long.MaxValue || !flight.AllowedTargets.IsValid() ||
                    !ProjectileEvent.ValidSource(flight.Item, flight.Sequence) || !identities.Add((flight.Item, flight.Sequence)) ||
                    flight.SourceId > EffectSource.Weapon ||
                    flight.SourceId != EffectSource.Weapon && (flight.Item & ProjectileEvent.AbilityFlag) == 0 ||
                    (flight.Item & ProjectileEvent.AbilityFlag) != 0 && (flight.Muzzle != 0 || flight.Damage.Damage != 0 ||
                        (flight.Item & ~ProjectileEvent.AbilityFlag) > (ulong)abilitySequence) ||
                    flight.Definition is not { } definition || !definition.Flight.IsValid ||
                    flight.Targets == TargetCategories.None || !flight.Targets.IsValid() || !flight.AffectedTargets.IsValid() ||
                    definition.BlastRadius == 0 && flight.AffectedTargets != TargetCategories.None ||
                    definition.Flight.DurationTicks != flight.DurationTicks || !float.IsFinite(definition.BlastRadius) ||
                    definition.BlastRadius < 0 || definition.BlastRadius > MathF.Sqrt(float.MaxValue) ||
                    flight.Muzzle < 0 || flight.Profile is < 0 or > byte.MaxValue ||
                    flight.LaunchTick < 0 || flight.LaunchTick > completedTick ||
                    flight.SegmentTick < flight.LaunchTick || flight.SegmentTick > completedTick ||
                    !flight.SegmentOrigin.IsFinite() ||
                    !double.IsFinite(flight.DurationTicks) || flight.DurationTicks >= SnapshotEnvelope.MaxTick ||
                    completedTick - flight.LaunchTick >= flight.DurationTicks ||
                    !flight.Origin.IsFinite() || !flight.Velocity.IsFinite() || flight.Velocity == Godot.Vector2.Zero ||
                    !Godot.Mathf.IsEqualApprox(flight.Velocity.Length(), (float)definition.Flight.Speed) ||
                    flight.SelectedStationId is < 0 or long.MaxValue ||
                    flight.SelectedStationId != 0 && ((flight.Item & ProjectileEvent.AbilityFlag) != 0 || flight.Target.ShipId != null) ||
                    flight.Target.StationId != 0 && flight.Target.StationId != flight.SelectedStationId ||
                    !flight.Target.IsValid || definition.Flight.Guidance == null && flight.Target != default ||
                    !flight.PositionAt(completedTick).IsFinite() || !flight.Damage.IsValid)
                    throw new ArgumentException("Invalid restored projectile identity, timing or damage.");
            }
        }
        Projectiles = Array.AsReadOnly(projectiles.ToArray());
        if (areas.Length > GameWorld.MaximumAreas || orbs.Length > GameWorld.MaximumOrbs ||
            areaRevision < areas.Length + orbs.Length || areaRevision == long.MaxValue)
            throw new ArgumentException("Invalid restored area count or revision.");
        for (var i = 0; i < areas.Length; i++)
        {
            ref readonly var area = ref areas[i];
            if (area.Id <= 0 || area.Id > abilitySequence || area.Deadline <= completedTick ||
                !area.AffectedTargets.IsValid() || area.AffectedTargets == TargetCategories.None ||
                !Guid.TryParseExact(area.CasterId, "N", out var caster) || caster == Guid.Empty)
                throw new ArgumentException("Invalid restored cloud identity or timing.");
            for (var j = 0; j < i; j++)
                if (areas[j].Id == area.Id) throw new ArgumentException("Duplicate restored cloud identity.");
        }
        Areas = areas.ToArray();
        for (var i = 0; i < orbs.Length; i++)
        {
            ref readonly var orb = ref orbs[i];
            if (orb.Id <= 0 || orb.Id > abilitySequence || !orb.IsUnique(areas, orbs[..i]) ||
                !Guid.TryParseExact(orb.CasterId, "N", out var caster) || caster == Guid.Empty)
                throw new ArgumentException("Invalid restored orb identity.");
        }
        Orbs = orbs.ToArray();
        AreaRevision = areaRevision;
    }
}
