using System;
using sMPGWM.Scripts.WorldSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using System.Collections.Generic;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.WeaponSystem;
using sMPGWM.Scripts.MovementSystem;
using sMPGWM.Scripts.NetworkSystem;

namespace sMPGWM.Scripts.ShipSystem;

public partial class ShipController
{
    internal void CaptureGameplaySyncState(ShipGameplaySyncState destination) => Runtime.CaptureSyncState(destination);

    internal bool ApplyGameplaySyncState(GameplaySnapshotEntry entry) => Runtime.Confirm(entry.Revision,
        entry.Current, entry.Behaviours, entry.FactionId, entry.Conditions, entry.Stats, entry.EnergyCurrent,
        entry.EnergyDepleted, entry.ShieldProtectionAvailable, entry.ShieldDowntimeDeadline,
        entry.AuthoritativeTick, entry.ConfigurationRevision, entry.AfterburnerActive, entry.HealthCurrent, entry.Configuration, entry.Cooldowns);

    internal bool ApplyGameplaySyncState(ShipGameplaySyncState entry) => Runtime.Confirm(entry.Revision,
        entry.Current, entry.Behaviours, entry.FactionId, entry.Conditions, entry.Stats, entry.EnergyCurrent,
        entry.EnergyDepleted, entry.ShieldProtectionAvailable, entry.ShieldDowntimeDeadline,
        entry.AuthoritativeTick, entry.ConfigurationRevision, entry.AfterburnerActive, entry.HealthCurrent, entry.Configuration, entry.Cooldowns);

    private readonly ShipGameplaySyncState _incomingGameplayState = new();

    internal bool ValidateGameplaySyncState(ShipGameplaySyncState entry)
    {
        if (entry.Revision <= Runtime.Revision) return true;
        try { Runtime.ValidateSyncState(entry); return true; }
        catch (ArgumentException) { return false; }
    }

    internal bool ValidateGameplaySyncState(GameplaySnapshotEntry entry)
    {
        if (entry.Revision <= Runtime.Revision) return true;
        var state = _incomingGameplayState;
        state.Revision = entry.Revision; state.Current = entry.Current; state.EnergyCurrent = entry.EnergyCurrent;
        state.HealthCurrent = entry.HealthCurrent; state.Stats = entry.Stats; state.Configuration = entry.Configuration;
        state.FactionId = entry.FactionId; state.ConfigurationRevision = entry.ConfigurationRevision;
        state.AuthoritativeTick = entry.AuthoritativeTick; state.ShieldDowntimeDeadline = entry.ShieldDowntimeDeadline;
        state.EnergyDepleted = entry.EnergyDepleted; state.ShieldProtectionAvailable = entry.ShieldProtectionAvailable;
        state.AfterburnerActive = entry.AfterburnerActive;
        state.Behaviours.Clear(); state.Conditions.Clear(); state.Cooldowns.Clear();
        state.Behaviours.AddRange(entry.Behaviours); state.Conditions.AddRange(entry.Conditions); state.Cooldowns.AddRange(entry.Cooldowns);
        try { Runtime.ValidateSyncState(state); return true; }
        catch (ArgumentException) { return false; }
    }

    internal long GameplaySyncRevision => Runtime.Revision;
    internal long GameplaySyncTick => Runtime.AuthoritativeTick;
    internal long GameplayConfigurationRevision => Runtime.ConfigurationRevision;
    internal bool CanApplyResourceSyncState(ShipResourceUpdate update) =>
        update.Tick >= Runtime.AuthoritativeTick && update.ConfigurationRevision >= Runtime.ConfigurationRevision;
    internal bool ValidateResourceSyncState(ShipResourceUpdate update) => Runtime.ValidResources(update);
    internal ShipSyncApplyResult ApplyResourceSyncState(ShipResourceUpdate update, bool baselineAvailable = true)
    {
        if (update.Revision <= Runtime.Revision) return ShipSyncApplyResult.Stale;
        if (!baselineAvailable) return ShipSyncApplyResult.MissingBaseline;
        if (!CanApplyResourceSyncState(update) || !Runtime.ValidResources(update)) return ShipSyncApplyResult.Invalid;
        return Runtime.ConfirmResources(update) ? ShipSyncApplyResult.Applied : ShipSyncApplyResult.Stale;
    }

    internal MovementSample CaptureMovementSyncState(int peer, long generation, long arrival) =>
        new(peer, EntityId, generation, DiscontinuityRevision, GlobalPosition, GlobalRotation, Velocity,
            InputState, arrival, AppliedMovementFlags, MovementConfigurationRevision, MovementConfiguration);

    internal void ApplyMovementSyncState(MovementSample sample)
    {
        if (!Runtime.IsAlive && sample.ConfigurationRevision < Runtime.ConfigurationRevision) return;
        InstallMovementConfiguration(sample.ConfigurationRevision, sample.Configuration);
        Restore(sample.Position, sample.Rotation, sample.Velocity, sample.Input);
        RestoreMovementMetadata(sample.Revision, Runtime.IsAlive ? sample.AppliedFlags : (byte)0);
    }

    internal long EquipmentSyncRevision => Equipment.Revision;
    internal long InventorySyncRevision => Inventory.Revision;
    internal int EquipmentSyncSlotCount => Equipment.Definitions.Count;

    internal TransferResult RequestWeaponGroups(int slot, ItemEntityId identity, long revision, bool primary, bool secondary) =>
        Equipment.SetWeaponGroups(slot, identity, revision, primary, secondary);

    internal ShipItemSyncState CaptureItemSyncState() => new(Inventory.Container.Id.Value, Equipment.Container.Id.Value,
        Inventory.Revision, Equipment.Revision, CopySyncItems(Inventory.Snapshot.Slots),
        CopySyncItems(Equipment.Snapshot.Slots), Equipment.Snapshot.WeaponGroups);

    private static ItemEntity?[] CopySyncItems(IReadOnlyList<ItemEntity?> slots)
    {
        var result = new ItemEntity?[slots.Count];
        for (var i = 0; i < slots.Count; i++)
        {
            if (slots[i] is not { } item) continue;
            var copy = new ItemEntity(item.Id, item.Definition, item.Count);
            if (item.WeaponState is { } weapon && copy.WeaponState is { } target)
                target.Restore(weapon.Revision, weapon.NextEligibleTick, weapon.Sequence, weapon.LastAcceptedTick,
                    weapon.Rounds, weapon.ReloadStartTick, weapon.ReloadDeadlineTick);
            result[i] = copy;
        }
        return result;
    }

    internal bool ApplyItemSyncState(ItemEntity?[] inventory, long inventoryRevision,
        ItemEntity?[] equipment, long equipmentRevision, WeaponGroupConfiguration groups)
    {
        if (inventoryRevision < Inventory.Revision || equipmentRevision < Equipment.Revision) return true;
        if (!PrepareEquipmentSyncState(equipment, equipmentRevision, groups, out var confirmation, out var install)) return false;
        return Equipment.Items.Confirm(new[] {
            new ItemContainerConfirmation(Inventory.Container, inventory, inventoryRevision), confirmation }, install);
    }

    internal bool ApplyEquipmentSyncState(ItemEntity?[] equipment, long revision, WeaponGroupConfiguration groups)
    {
        if (revision < Equipment.Revision) return true;
        return PrepareEquipmentSyncState(equipment, revision, groups, out var confirmation, out var install) &&
            Equipment.Items.Confirm(new[] { confirmation }, install);
    }

    internal bool PrepareEquipmentSyncState(ItemEntity?[] slots, long revision, WeaponGroupConfiguration groups,
        out ItemContainerConfirmation confirmation, out Action? install)
    {
        confirmation = new(Equipment.Container, slots, revision);
        install = null;
        if (slots.Length != Equipment.Definitions.Count || revision < 0 || revision == long.MaxValue) return false;
        for (var i = 0; i < slots.Length; i++)
            if (slots[i] is { } item && (item.Count != 1 || !Equipment.CanPlace(Equipment.Definitions[i].Key, item.DefinitionId))) return false;
        try { install = Equipment.PrepareWeaponGroupConfirmation(slots, revision, groups); }
        catch (ArgumentException) { return false; }
        return true;
    }

    internal int CaptureWeaponSyncState(Span<ShipWeaponSyncState> destination)
    {
        var count = 0;
        var slots = Equipment.Snapshot.Slots;
        for (var i = 0; i < slots.Count; i++)
        {
            if (slots[i] is not { WeaponState: { } state } item) continue;
            if (count == destination.Length) throw new InvalidOperationException("Equipped weapon state exceeds protocol capacity.");
            destination[count++] = new(item.Id.Value, state.Revision, state.NextEligibleTick, state.Sequence,
                state.LastAcceptedTick, state.Rounds, state.ReloadStartTick, state.ReloadDeadlineTick);
        }
        return count;
    }

    private readonly WeaponRuntimeState?[] _confirmedWeapons = new WeaponRuntimeState?[9];
    private readonly WeaponRuntimeState?[] _preparedWeapons = new WeaponRuntimeState?[9];
    private readonly WeaponSupplyDefinition?[] _preparedWeaponSupplies = new WeaponSupplyDefinition?[9];

    internal ShipSyncApplyResult ApplyWeaponSyncState(ReadOnlySpan<ShipWeaponSyncState> updates, long equipmentRevision, long tick)
    {
        if (equipmentRevision < Equipment.Revision) return ShipSyncApplyResult.Stale;
        if (equipmentRevision > Equipment.Revision) return ShipSyncApplyResult.MissingBaseline;
        if (updates.Length > _confirmedWeapons.Length) return ShipSyncApplyResult.Invalid;
        var changed = false;
        var slots = Equipment.Snapshot.Slots;
        for (var i = 0; i < updates.Length; i++)
        {
            var update = updates[i];
            for (var j = 0; j < i; j++) if (updates[j].Item == update.Item) return ShipSyncApplyResult.Invalid;
            ItemEntity? match = null;
            for (var slot = 0; slot < slots.Count; slot++)
                if (slots[slot] is { } item && item.Id.Value == update.Item) { match = item; break; }
            if (match?.WeaponState is not { } current || match.Definition is not WeaponItemDefinition weapon ||
                update.LastAcceptedTick > tick || update.ReloadStartTick > tick || update.ReloadDeadlineTick >= 0 && update.ReloadDeadlineTick <= tick) return ShipSyncApplyResult.Invalid;
            if (!ReferenceEquals(_preparedWeaponSupplies[i], weapon.Supply))
            {
                _preparedWeaponSupplies[i] = weapon.Supply;
                _preparedWeapons[i] = new(weapon.Supply);
            }
            var decoded = _preparedWeapons[i]!;
            try { decoded.Restore(update.Revision, update.NextEligibleTick, update.Sequence, update.LastAcceptedTick,
                update.Rounds, update.ReloadStartTick, update.ReloadDeadlineTick); }
            catch (ArgumentException) { return ShipSyncApplyResult.Invalid; }
            if (decoded.Revision == current.Revision && !decoded.SameAs(current)) return ShipSyncApplyResult.Invalid;
            if (decoded.Revision > current.Revision && (decoded.Sequence < current.Sequence ||
                decoded.LastAcceptedTick < current.LastAcceptedTick || decoded.NextEligibleTick < current.NextEligibleTick)) return ShipSyncApplyResult.Invalid;
            _confirmedWeapons[i] = current;
        }
        for (var i = 0; i < updates.Length; i++)
        {
            var current = _confirmedWeapons[i]!;
            var decoded = _preparedWeapons[i]!;
            if (decoded.Revision <= current.Revision) continue;
            changed = true;
            current.Restore(decoded.Revision, decoded.NextEligibleTick, decoded.Sequence, decoded.LastAcceptedTick,
                decoded.Rounds, decoded.ReloadStartTick, decoded.ReloadDeadlineTick);
        }
        return changed ? ShipSyncApplyResult.Applied : ShipSyncApplyResult.Stale;
    }

    internal int CaptureReloadTargets(Span<ulong> targets)
    {
        var count = 0;
        foreach (var item in Equipment.Snapshot.Slots)
            if (item?.Definition is WeaponItemDefinition { Supply: AmmunitionSupplyDefinition } &&
                item.WeaponPlan != null && item.WeaponState != null)
            {
                if (count == targets.Length) throw new InvalidOperationException("Reload target capacity exceeded.");
                targets[count++] = item.Id.Value;
            }
        return count;
    }

    internal void ApplyAcceptedShotEvent(AcceptedShot shot, double timeline,
        Action<AcceptedShot, ShipController?, double>? present)
    {
        if (shot.Muzzle < 0 || shot.Muzzle >= Runtime.WeaponFixturePoints.Count ||
            (ControllingPlayer?.ControlGeneration ?? 0) != shot.Generation) return;
        present?.Invoke(shot, this, timeline);
    }

    internal EntitySpawnRecord CaptureSpawnSyncState() => new(EntityId, Definition.Name,
        GlobalPosition, GlobalRotation, Velocity);

    internal void ApplySpawnSyncState(EntitySpawnRecord record)
    {
        Restore(record.Position, record.Rotation, record.Velocity, default);
        Presentation.Snap();
    }

    internal RestoredShipState CaptureRestorationState() => new(CaptureSpawnSyncState(), Equipment.Items.Capture(Inventory.Container),
        Equipment.Items.Capture(Equipment.Container), Runtime.CaptureState(), CaptureMovementState())
        { WeaponGroups = Equipment.Snapshot.WeaponGroups, Agent = Agent?.CaptureState(), AbilitySelection = AbilitySelection.Entries };

    internal Action PrepareRestorationContainers(RestoredShipState saved, out ItemContainerRestoration equipment,
        out ItemContainerRestoration inventory)
    {
        var equipmentState = EquipmentRestoration.MigrateLegacyDefaultLayout(saved.Equipment, Equipment.Definitions);
        equipment = new(Equipment.Container, equipmentState);
        inventory = new(Inventory.Container, saved.Inventory);
        var slots = new ItemEntity?[equipmentState.Slots.Count];
        for (var i = 0; i < slots.Length; i++) slots[i] = equipmentState.Slots[i];
        return Equipment.PrepareWeaponGroupConfirmation(slots, equipmentState.Revision, saved.WeaponGroups);
    }

    internal void ApplyRestorationState(RestoredShipState saved)
    {
        Runtime.RestoreState(saved.Runtime, GameplayDefinitions.Current);
        AbilitySelection.Replace(saved.AbilitySelection);
        RestoreMovementState(saved.Movement);
    }
}
