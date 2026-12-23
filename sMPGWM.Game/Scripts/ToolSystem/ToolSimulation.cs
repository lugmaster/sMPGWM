using System;
using System.Collections.Generic;
using Godot;
using sMPGWM.Scripts.AsteroidSystem;
using sMPGWM.Scripts.CollisionSystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Scripts.ToolSystem;

public sealed class ToolSimulation(GameWorld world) : IDisposable
{
    private readonly HitscanQuery _query = new();
    public Action<MiningHit>? MiningHit { get; set; }
    public Action<ToolPulse>? Accepted { get; set; }

    private readonly Queue<(int Peer, long Generation, long Revision, int Slot, long Item,
        long Asteroid, long AsteroidGeneration)> _toggles = new(32);

    internal bool QueueToggle(int peer, long generation, long revision, int slot, long item,
        long asteroid = 0, long asteroidGeneration = 0)
    {
        if (_toggles.Count >= 32 || item <= 0 || slot < 0 || revision < 0 || asteroid < 0 ||
            asteroidGeneration < 0 || (asteroid == 0) != (asteroidGeneration == 0)) return false;
        _toggles.Enqueue((peer, generation, revision, slot, item, asteroid, asteroidGeneration));
        return true;
    }

    public void PrepareEnergy(long tick, Func<int, bool> ready)
    {
        while (_toggles.TryDequeue(out var request))
        {
            if (!ready(request.Peer) || !world.Players.TryGetValue(request.Peer, out var owner) ||
                owner.ControlGeneration != request.Generation || owner.ControlledShip is not { } ship ||
                ship.Docking.ControlsLocked || !ship.ShipRuntime.PoweredSystemsAvailable) continue;
            var snapshot = ship.EquipmentController.EquipmentSnapshot;
            if (snapshot.Revision != request.Revision || request.Slot >= snapshot.Slots.Count ||
                snapshot.Slots[request.Slot] is not { ItemDefinition: ToolItemDefinition tool } item ||
                item.Id.Value != (ulong)request.Item) continue;
            var runtime = ship.ShipRuntime;
            if (tool is MiningLaserItemDefinition)
            {
                if ((ship.SelectedTools & ToolSelection.Mining) == 0) continue;
                if (request.Asteroid != 0)
                {
                    if (runtime.MiningActive || !ship.IsStationaryForMining || (tool.Targets & TargetCategories.Neutral) == 0 ||
                        !world.IsMiningTargetInRange(request.Asteroid, request.AsteroidGeneration,
                            ship.GlobalTransform * runtime.ToolFixturePoint, (float)tool.Range)) continue;
                    runtime.MiningTarget = (request.Asteroid, request.AsteroidGeneration, ship.GlobalTransform);
                }
                UpdateDemand(ship, request.Asteroid != 0, runtime.RepairActive, tick);
            }
            else if (request.Asteroid == 0 && (ship.SelectedTools & ToolSelection.Repair) != 0)
                UpdateDemand(ship, runtime.MiningActive, !runtime.RepairActive, tick);
        }
        foreach (var ship in world.Ships)
        {
            var runtime = ship.ShipRuntime;
            if (runtime.IsEnemy || !runtime.MiningActive && !runtime.RepairActive) continue;
            if (!CanControl(ship, ready)) runtime.ShutDownTools();
            else
            {
                var mining = runtime.MiningActive && (ship.SelectedTools & ToolSelection.Mining) != 0 &&
                    CanContinueMining(ship);
                var repair = runtime.RepairActive && (ship.SelectedTools & ToolSelection.Repair) != 0;
                if (mining != runtime.MiningActive || repair != runtime.RepairActive) UpdateDemand(ship, mining, repair, tick);
            }
        }
    }

    private bool CanContinueMining(ShipController ship)
    {
        var target = ship.ShipRuntime.MiningTarget;
        return ship.IsStationaryForMining && ship.GlobalTransform == target.ShipTransform &&
            world.TryGetAsteroidMiningState(target.Id, out var state) && state.Snapshot.Active &&
            state.Snapshot.Generation == target.Generation;
    }

    private static void UpdateDemand(ShipController ship, bool mining, bool repair, long tick)
    {
        var slots = ship.EquipmentController.EquipmentSnapshot.Slots;
        var demand = 0d;
        var hasMining = false;
        var hasRepair = false;
        for (var index = 0; index < slots.Count; index++)
        {
            if (slots[index]?.ItemDefinition is not ToolItemDefinition tool) continue;
            if (tool is MiningLaserItemDefinition && mining) hasMining = true;
            else if (tool is RepairingLaserItemDefinition && repair) hasRepair = true;
            else continue;
            demand += tool.EnergyPerSec;
        }
        ship.ShipRuntime.SetTools(hasMining, hasRepair, demand, activationTick: tick);
    }

    public void Step(long tick, Func<int, bool> ready)
    {
        foreach (var ship in world.Ships) ship.ForceUpdateTransform();
        foreach (var ship in world.Ships)
        {
            var runtime = ship.ShipRuntime;
            if (!runtime.MiningActive && !runtime.RepairActive) continue;
            if (!CanControl(ship, ready))
            {
                runtime.ShutDownTools();
                continue;
            }
            // Movement and collisions run after energy admission, including on ticks between pulses.
            if (runtime.MiningActive && !CanContinueMining(ship)) UpdateDemand(ship, false, runtime.RepairActive, tick);
            var slots = ship.EquipmentController.EquipmentSnapshot.Slots;
            var prepared = false;
            for (var i = 0; i < slots.Count; i++)
            {
                if (slots[i] is not { ItemDefinition: ToolItemDefinition tool, ToolRuntimeState: { } state } item ||
                    !(tool is MiningLaserItemDefinition ? runtime.MiningActive : runtime.RepairActive) ||
                    tick < state.NextPulseTick) continue;
                var origin = ship.GlobalTransform * runtime.ToolFixturePoint;
                if (tool is MiningLaserItemDefinition mining)
                {
                    if (!prepared) _query.PrepareTool(world, ship);
                    prepared = true;
                    if (!Mine(ship, mining, item.Id.Value, state, origin, tick))
                        UpdateDemand(ship, false, runtime.RepairActive, tick);
                    continue;
                }
                if (tool is not RepairingLaserItemDefinition repair || !state.TryPulse(tick, tool.PulseInterval)) continue;
                var repairsSelf = (tool.Targets & TargetCategories.Self) != 0;
                var hit = default(HitscanContact);
                if (!repairsSelf || tool.Targets != TargetCategories.Self)
                {
                    if (!prepared)
                    {
                        _query.PrepareTool(world, ship);
                        prepared = true;
                    }
                    var endpoint = origin + ship.GlobalTransform.X.Normalized() * (float)tool.Range;
                    hit = _query.Cast(origin, endpoint);
                }
                if (repairsSelf && !hit.Hit)
                    hit = new(true, ship.GlobalPosition, default, ship);
                var durationTicks = checked((int)(state.NextPulseTick - tick));
                Accepted?.Invoke(new(tick, ship.EntityId, item.Id.Value, state.Sequence, ToolKind.Repairing,
                    tool.Presentation.Index, durationTicks, origin, hit.Position, hit.Position));
                if (hit.Target is { } target && tool.Targets.Allows(runtime, target.ShipRuntime))
                    target.ShipRuntime.Repair(repair.Repaired * (durationTicks / (double)SimulationTiming.StepsPerSecond));
            }
        }
    }

    private bool Mine(ShipController ship, MiningLaserItemDefinition laser, ulong item, ToolRuntimeState state,
        Vector2 origin, long tick)
    {
        var target = ship.ShipRuntime.MiningTarget;
        var seed = AsteroidSeed.Mix(item) ^ (ulong)state.Sequence;
        // Check for intervening bodies without clipping the cut to the target's near edge.
        for (var attempt = 0; attempt < 4; attempt++)
        {
            if (!world.TryGetMiningStroke(target.Id, target.Generation, origin, (float)laser.Range,
                    seed, out var start, out var end)) return false;
            if (Blocked(start) || Blocked(end))
            {
                seed = AsteroidSeed.Mix(seed);
                continue;
            }
            if (!state.TryPulse(tick, laser.PulseInterval)) return false;
            var durationTicks = checked((int)(state.NextPulseTick - tick));
            if (!world.MineAsteroid(target.Id, laser, durationTicks / (double)SimulationTiming.StepsPerSecond,
                    start, tick, ship.ShipRuntime)) return false;
            Accepted?.Invoke(new(tick, ship.EntityId, item, state.Sequence, ToolKind.Mining,
                laser.Presentation.Index, durationTicks, origin, start, end));
            if (MiningHit != null && world.TryGetAsteroidIdentity(target.Id, out var field, out var generation, out var slot))
                MiningHit(new(tick, ship.EntityId, item, state.Sequence, field, generation, slot));
            return world.GetAsteroidMiningState(target.Id).Snapshot.Active;
        }
        return false;

        bool Blocked(Vector2 point)
        {
            var hit = _query.Cast(origin, point);
            return hit.Hit && hit.AsteroidInstanceId != target.Id;
        }
    }

    private static bool CanControl(ShipController ship, Func<int, bool> ready) =>
        !ship.Docking.ControlsLocked && ship.ShipRuntime.PoweredSystemsAvailable &&
        ship.ControllingPlayer is { } player && ready(player.ControllingPeerId);

    public void Dispose() => _query.Dispose();
}
