using System;
using System.Collections.Generic;
using sMPGWM.Scripts.CollisionSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Scripts.ToolSystem;

public sealed class ToolSimulation(GameWorld world) : IDisposable
{
    private readonly HitscanQuery _query = new();
    public Action<MiningHit>? MiningHit { get; set; }
    public Action<ToolPulse>? Accepted { get; set; }

    private readonly Queue<(int Peer, long Generation, long Revision, int Slot, long Item)> _toggles = new(32);

    internal bool QueueToggle(int peer, long generation, long revision, int slot, long item)
    {
        if (_toggles.Count >= 32 || item <= 0 || slot < 0 || revision < 0) return false;
        _toggles.Enqueue((peer, generation, revision, slot, item));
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
            var mining = runtime.MiningActive;
            var repair = runtime.RepairActive;
            var required = tool is MiningLaserItemDefinition ? ToolSelection.Mining : ToolSelection.Repair;
            if ((ship.SelectedTools & required) == 0) continue;
            if (required == ToolSelection.Mining) mining = !mining;
            else repair = !repair;
            if (mining || repair) runtime.Decloak(tick);
            UpdateDemand(ship, mining, repair);
        }
        foreach (var ship in world.Ships)
        {
            var runtime = ship.ShipRuntime;
            if (runtime.IsEnemy || !runtime.MiningActive && !runtime.RepairActive) continue;
            if (!CanControl(ship, ready)) runtime.ShutDownTools();
            else
            {
                var mining = runtime.MiningActive && (ship.SelectedTools & ToolSelection.Mining) != 0;
                var repair = runtime.RepairActive && (ship.SelectedTools & ToolSelection.Repair) != 0;
                if (mining != runtime.MiningActive || repair != runtime.RepairActive) UpdateDemand(ship, mining, repair);
            }
        }
    }

    private static void UpdateDemand(ShipController ship, bool mining, bool repair)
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
        ship.ShipRuntime.SetTools(hasMining, hasRepair, demand);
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
            var slots = ship.EquipmentController.EquipmentSnapshot.Slots;
            var prepared = false;
            for (var i = 0; i < slots.Count; i++)
            {
                if (slots[i] is not { ItemDefinition: ToolItemDefinition tool, ToolRuntimeState: { } state } item ||
                    !(tool is MiningLaserItemDefinition ? runtime.MiningActive : runtime.RepairActive) ||
                    !state.TryPulse(tick, tool.PulseInterval)) continue;
                var origin = ship.GlobalTransform * ship.ShipRuntime.ToolFixturePoint;
                var repairsSelf = tool is RepairingLaserItemDefinition && (tool.Targets & TargetCategories.Self) != 0;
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
                Accepted?.Invoke(new(tick, ship.EntityId, item.Id.Value, state.Sequence,
                    tool is MiningLaserItemDefinition ? ToolKind.Mining : ToolKind.Repairing,
                    tool.Presentation.Index, durationTicks, origin, hit.Position));
                if (tool is MiningLaserItemDefinition mining && (tool.Targets & TargetCategories.Neutral) != 0 &&
                    hit.AsteroidInstanceId > 0)
                {
                    world.MineAsteroid(hit.AsteroidInstanceId, mining,
                        durationTicks / (double)GamePlaySystem.SimulationTiming.StepsPerSecond, hit.Position, tick, ship.ShipRuntime);
                    if (world.TryGetAsteroidIdentity(hit.AsteroidInstanceId, out var field, out var generation, out var slot))
                        MiningHit?.Invoke(new(tick, ship.EntityId, item.Id.Value, state.Sequence, field, generation, slot));
                }
                else if (tool is RepairingLaserItemDefinition repair && hit.Target is { } target &&
                    tool.Targets.Allows(runtime, target.ShipRuntime))
                    target.ShipRuntime.Repair(repair.Repaired * ((state.NextPulseTick - tick) / (double)GamePlaySystem.SimulationTiming.StepsPerSecond));
            }
        }
    }

    private static bool CanControl(ShipController ship, Func<int, bool> ready) =>
        !ship.Docking.ControlsLocked && ship.ShipRuntime.PoweredSystemsAvailable &&
        ship.ControllingPlayer is { } player && ready(player.ControllingPeerId);

    public void Dispose() => _query.Dispose();
}
