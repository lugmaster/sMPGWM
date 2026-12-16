using System;
using sMPGWM.Scripts.CollisionSystem;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Scripts.ToolSystem;

public sealed class ToolSimulation(GameWorld world) : IDisposable
{
    private readonly HitscanQuery _query = new();
    public Action<MiningHit>? MiningHit { get; set; }
    public Action<ToolPulse>? Accepted { get; set; }

    public void PrepareEnergy(Func<int, bool> ready)
    {
        foreach (var ship in world.Ships)
        {
            if (ship.ShipRuntime.IsEnemy) continue;
            var demand = 0d;
            if (CanControl(ship, ready) && WantsTools(ship))
            {
                var snapshot = ship.EquipmentController.EquipmentSnapshot;
                var bindings = snapshot.WeaponGroupConfiguration.Bindings;
                for (var i = 0; i < bindings.Count; i++)
                {
                    var binding = bindings[i];
                    if (snapshot.Slots[binding.Slot] is not { ItemDefinition: ToolItemDefinition tool } item ||
                        item.Id != binding.Item || !Requested(ship, binding)) continue;
                    demand += tool.EnergyPerSec;
                }
            }
            ship.ShipRuntime.SetToolEnergyConsumption(demand);
        }
    }

    public void Step(long tick, Func<int, bool> ready)
    {
        foreach (var ship in world.Ships) ship.ForceUpdateTransform();
        foreach (var ship in world.Ships)
        {
            if (!CanControl(ship, ready) || !WantsTools(ship) || !ship.ShipRuntime.PoweredSystemsAvailable) continue;
            var snapshot = ship.EquipmentController.EquipmentSnapshot;
            var prepared = false;
            var bindings = snapshot.WeaponGroupConfiguration.Bindings;
            for (var i = 0; i < bindings.Count; i++)
            {
                var binding = bindings[i];
                if (snapshot.Slots[binding.Slot] is not { ItemDefinition: ToolItemDefinition tool, ToolRuntimeState: { } state } item ||
                    item.Id != binding.Item || !Requested(ship, binding) || !state.TryPulse(tick, tool.PulseInterval)) continue;
                if (!prepared)
                {
                    _query.PrepareTool(world, ship);
                    prepared = true;
                }
                var origin = ship.GlobalTransform * ship.ShipRuntime.ToolFixturePoint;
                var endpoint = origin + ship.GlobalTransform.X.Normalized() * (float)tool.Range;
                var hit = _query.Cast(ship, origin, endpoint);
                var durationTicks = checked((int)(state.NextPulseTick - tick));
                Accepted?.Invoke(new(tick, ship.EntityId, item.Id.Value, state.Sequence,
                    tool is MiningLaserItemDefinition ? ToolKind.Mining : ToolKind.Repairing,
                    tool.Presentation.Index, durationTicks, origin, hit.Position));
                if (tool is MiningLaserItemDefinition mining && hit.AsteroidInstanceId > 0)
                {
                    world.MineAsteroid(hit.AsteroidInstanceId, mining,
                        durationTicks / (double)GamePlaySystem.SimulationTiming.StepsPerSecond, hit.Position, tick);
                    if (world.TryGetAsteroidIdentity(hit.AsteroidInstanceId, out var field, out var generation, out var slot))
                        MiningHit?.Invoke(new(tick, ship.EntityId, item.Id.Value, state.Sequence, field, generation, slot));
                }
                else if (tool is RepairingLaserItemDefinition repair && hit.Target is { } target)
                    target.ShipRuntime.Repair(repair.Repaired * ((state.NextPulseTick - tick) / (double)GamePlaySystem.SimulationTiming.StepsPerSecond));
            }
        }
    }

    private static bool CanControl(ShipController ship, Func<int, bool> ready) =>
        ship.ControllingPlayer is { } player && ready(player.ControllingPeerId);

    private static bool WantsTools(ShipController ship)
    {
        var input = ship.ShipInputState;
        if (ship.Docking.ControlsLocked || !ship.ShipRuntime.IsAlive || input.ActiveFixture != FixtureKind.Tools || input.FireMask == 0 ||
            input.WeaponRevision != ship.EquipmentController.Revision) return false;
        var slots = ship.EquipmentController.EquipmentSnapshot.Slots;
        for (var i = 0; i < slots.Count; i++)
            if (slots[i]?.ItemDefinition is ToolFixtureItemDefinition) return true;
        return false;
    }

    private static bool Requested(ShipController ship, WeaponGroupBinding binding) =>
        (ship.ShipInputState.FireMask & ((binding.Primary ? 1 : 0) | (binding.Secondary ? 2 : 0))) != 0;

    public void Dispose() => _query.Dispose();
}
