using System;
using System.Collections.Generic;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Scripts.WeaponSystem;

public sealed class ReloadCommandProcessor(GameWorld world)
{
    private readonly Queue<PendingReload> _pending = new(32);
    public Action<int, long, ReloadResult>? Completed { get; set; }
    public int Count => _pending.Count;

    public bool TryEnqueue(PendingReload command)
    {
        if (_pending.Count == 32 || !ValidBinding(command)) return false;
        _pending.Enqueue(command with { Items = (ulong[])command.Items.Clone() });
        return true;
    }

    public bool ValidBinding(PendingReload command)
    {
        if (command.Request <= 0 || command.Request == long.MaxValue || command.Items == null ||
            command.Items.Length is < 1 or > WeaponSlotPolicy.MaxSlots ||
            !world.Players.TryGetValue(command.Peer, out var owner) || owner.ControlGeneration != command.Generation ||
            owner.ControlledShip is not { } ship || ship.EntityId != command.Entity || ship.EquipmentController.Revision != command.EquipmentRevision)
            return false;
        var at = 0;
        var slots = ship.EquipmentController.EquipmentSnapshot.Slots;
        for (var i = 0; i < slots.Count && at < command.Items.Length; i++)
        {
            var item = slots[i];
            if (item?.Id.Value != command.Items[at]) continue;
            if (item.WeaponExecutionPlan == null || item.WeaponRuntimeState == null) return false;
            at++;
        }
        return at == command.Items.Length;
    }

    public void Step(long tick, Func<int, bool> ready)
    {
        while (_pending.Count != 0)
        {
            var command = _pending.Dequeue();
            var result = ReloadResult.InvalidBinding;
            if (ready(command.Peer) && ValidBinding(command))
            {
                var ship = world.Players[command.Peer].ControlledShip!;
                result = ship.ShipRuntime.WeaponsAvailable && TryStartBatch(ship, command.Items, tick)
                    ? ReloadResult.Applied : ReloadResult.Unavailable;
            }
            Completed?.Invoke(command.Peer, command.Request, result);
        }
    }

    private static bool TryStartBatch(ShipController ship, ulong[] items, long tick)
    {
        var slots = ship.EquipmentController.EquipmentSnapshot.Slots;
        Span<(int Slot, long Duration)> reloads = stackalloc (int, long)[WeaponSlotPolicy.MaxSlots];
        var count = 0;
        var at = 0;
        for (var i = 0; i < slots.Count && at < items.Length; i++)
        {
            var item = slots[i];
            if (item?.Id.Value != items[at]) continue;
            var state = item.WeaponRuntimeState!;
            at++;
            if (state.Capacity == 0 || state.Rounds == state.Capacity || state.IsReloading) continue;
            var duration = ship.ShipWeaponController.GetEffectiveValues(i).ReloadDurationTicks;
            if (tick < 0 || tick > SnapshotEnvelope.MaxTick - duration || state.Revision >= long.MaxValue - 1) return false;
            reloads[count++] = (i, duration);
        }
        foreach (var (slot, duration) in reloads[..count])
            slots[slot]!.WeaponRuntimeState!.TryStartReload(tick, duration);
        return true;
    }

    public void RemovePeer(int peer)
    {
        var count = _pending.Count;
        for (var i = 0; i < count; i++)
        {
            var command = _pending.Dequeue();
            if (command.Peer == peer) Completed?.Invoke(peer, command.Request, ReloadResult.Cancelled);
            else _pending.Enqueue(command);
        }
    }

    public void Clear() { _pending.Clear(); Completed = null; }
}
