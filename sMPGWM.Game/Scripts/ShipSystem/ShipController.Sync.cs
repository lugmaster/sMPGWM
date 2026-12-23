using System;
using Godot;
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
    private ShieldContact _latestShieldContact;

    internal ShieldImpact RecordShieldImpact(int entity, Vector2 localPoint, long previousRevision)
    {
        var revision = ShipRuntime.Revision;
        if (revision <= previousRevision) return new(entity, localPoint);
        _latestShieldContact = new(revision, localPoint);
        return new(entity, localPoint) { Revision = revision };
    }

    internal void CaptureGameplaySyncState(ShipGameplaySyncState destination)
    {
        ShipRuntime.CaptureSyncState(destination);
        destination.LatestShieldContact = _latestShieldContact;
    }

    private void ConfirmShieldContact(ShieldContact contact)
    {
        if (contact.Revision <= _latestShieldContact.Revision) return;
        _latestShieldContact = contact;
        ShipPresentation.QueueShieldContact(contact);
    }

    internal bool ApplyGameplaySyncState(GameplaySnapshotEntry entry, bool presentDestruction = true, GameplayCatalogues? definitions = null)
    {
        _suppressDamageEffects = !presentDestruction;
        try
        {
            var applied = ShipRuntime.Confirm(entry.Revision,
                entry.Current, entry.Behaviours, entry.FactionId, entry.Conditions, entry.Stats, entry.EnergyCurrent,
                entry.EnergyDepleted, entry.ShieldProtectionAvailable, entry.ShieldDowntimeDeadline,
                entry.AuthoritativeTick, entry.ConfigurationRevision, entry.AfterburnerActive, entry.HealthCurrent,
                entry.InstalledShipConfiguration, entry.Cooldowns, entry.ToolEnergyConsumption,
                (definitions ?? GameplayDefinitions.Current).AbilityDefinitions, entry.Hightech, entry.LastHitRevision,
                entry.AttackPermissions, entry.WeaponReactivationTick, entry.ShieldRecoveryRestored);
            if (applied)
            {
                _latestShieldContact = entry.LatestShieldContact;
                if (_suppressDamageEffects) ShipPresentation.IgnoreShieldContactsThrough(entry.Revision);
                else ShipPresentation.QueueShieldContact(entry.LatestShieldContact, baseline: true);
            }
            return applied;
        }
        finally { _suppressDamageEffects = false; }
    }

    internal bool ApplyGameplaySyncState(ShipGameplaySyncState entry, GameplayCatalogues? definitions = null)
    {
        var applied = ShipRuntime.Confirm(entry.Revision,
            entry.Current, entry.Behaviours, entry.FactionId, entry.Conditions, entry.ResolvedShipStats, entry.EnergyCurrent,
            entry.EnergyDepleted, entry.ShieldProtectionAvailable, entry.ShieldDowntimeDeadline,
            entry.AuthoritativeTick, entry.ConfigurationRevision, entry.AfterburnerActive, entry.HealthCurrent,
            entry.InstalledShipConfiguration, entry.Cooldowns, entry.ToolEnergyConsumption,
            (definitions ?? GameplayDefinitions.Current).AbilityDefinitions, entry.Hightech, entry.LastHitRevision,
            entry.AttackPermissions, entry.WeaponReactivationTick, entry.ShieldRecoveryRestored);
        if (applied) ConfirmShieldContact(entry.LatestShieldContact);
        return applied;
    }

    private readonly ShipGameplaySyncState _incomingGameplayState = new();

    internal bool ValidateGameplaySyncState(ShipGameplaySyncState entry, GameplayCatalogues? definitions = null)
    {
        if (entry.Revision <= ShipRuntime.Revision) return true;
        try { ShipRuntime.ValidateSyncState(entry, definitions?.AbilityDefinitions); return true; }
        catch (ArgumentException) { return false; }
    }

    internal bool ValidateGameplaySyncState(GameplaySnapshotEntry entry, GameplayCatalogues? definitions = null)
    {
        if (entry.Revision <= ShipRuntime.Revision) return true;
        var state = _incomingGameplayState;
        state.Revision = entry.Revision; state.Current = entry.Current; state.EnergyCurrent = entry.EnergyCurrent;
        state.HealthCurrent = entry.HealthCurrent; state.ResolvedShipStats = entry.Stats; state.InstalledShipConfiguration = entry.InstalledShipConfiguration;
        state.FactionId = entry.FactionId; state.ConfigurationRevision = entry.ConfigurationRevision;
        state.AuthoritativeTick = entry.AuthoritativeTick; state.ShieldDowntimeDeadline = entry.ShieldDowntimeDeadline;
        state.ShieldRecoveryRestored = entry.ShieldRecoveryRestored;
        state.EnergyDepleted = entry.EnergyDepleted; state.ShieldProtectionAvailable = entry.ShieldProtectionAvailable;
        state.AfterburnerActive = entry.AfterburnerActive;
        state.ToolEnergyConsumption = entry.ToolEnergyConsumption;
        state.Hightech = entry.Hightech;
        state.LastHitRevision = entry.LastHitRevision;
        state.LatestShieldContact = entry.LatestShieldContact;
        state.AttackPermissions = entry.AttackPermissions;
        state.WeaponReactivationTick = entry.WeaponReactivationTick;
        state.Behaviours.Clear(); state.Conditions.Clear(); state.Cooldowns.Clear();
        state.Behaviours.AddRange(entry.Behaviours); state.Conditions.AddRange(entry.Conditions); state.Cooldowns.AddRange(entry.Cooldowns);
        try { ShipRuntime.ValidateSyncState(state, definitions?.AbilityDefinitions); return true; }
        catch (ArgumentException) { return false; }
    }

    internal long GameplaySyncRevision => ShipRuntime.Revision;
    internal long GameplaySyncTick => ShipRuntime.AuthoritativeTick;
    internal long GameplayConfigurationRevision => ShipRuntime.ConfigurationRevision;
    internal bool CanApplyResourceSyncState(ShipResourceUpdate update) =>
        update.Tick >= ShipRuntime.AuthoritativeTick && update.ConfigurationRevision >= ShipRuntime.ConfigurationRevision;
    internal bool ValidateResourceSyncState(ShipResourceUpdate update) => ShipRuntime.ValidResources(update);
    internal ShipSyncApplyResult ApplyResourceSyncState(ShipResourceUpdate update, bool baselineAvailable = true)
    {
        if (update.Revision <= ShipRuntime.Revision) return ShipSyncApplyResult.Stale;
        if (!baselineAvailable) return ShipSyncApplyResult.MissingBaseline;
        if (!CanApplyResourceSyncState(update) || !ShipRuntime.ValidResources(update)) return ShipSyncApplyResult.Invalid;
        if (!ShipRuntime.ConfirmResources(update)) return ShipSyncApplyResult.Stale;
        ConfirmShieldContact(update.LatestShieldContact);
        return ShipSyncApplyResult.Applied;
    }

    internal MovementSample CaptureMovementSyncState(int peer, long generation, long arrival) =>
        new(peer, EntityId, generation, DiscontinuityRevision, GlobalPosition, GlobalRotation, Velocity,
            ShipInputState with { WeaponTarget = 0 }, arrival, FlightState, MovementConfigurationRevision,
            MovementConfiguration, BelowMaxSpeedTicks);

    internal void ApplyMovementSyncState(MovementSample sample, bool discontinuity = false)
    {
        if (!ShipRuntime.IsAlive && sample.ConfigurationRevision < ShipRuntime.ConfigurationRevision) return;
        InstallMovementConfiguration(sample.ConfigurationRevision, sample.Configuration);
        Restore(sample.Position, sample.Rotation, sample.Velocity, sample.Input);
        if (discontinuity || sample.Revision != DiscontinuityRevision) ResetKinematicTransform();
        DiscontinuityRevision = sample.Revision;
        if (ShipRuntime.IsAlive && !Docking.ControlsLocked)
        {
            FlightState = sample.FlightState;
            BelowMaxSpeedTicks = sample.BelowMaxSpeedTicks;
        }
        else ResetFlightState();
    }

    internal long EquipmentSyncRevision => EquipmentController.Revision;
    internal long InventorySyncRevision => InventoryController.Revision;
    internal int EquipmentSyncSlotCount => EquipmentController.Definitions.Count;

    internal TransferResult RequestWeaponGroups(int slot, ItemEntityId identity, long revision, bool primary, bool secondary) =>
        EquipmentController.SetWeaponGroups(slot, identity, revision, primary, secondary);

    internal bool ApplyItemSyncState(ItemEntity?[] inventory, long inventoryRevision,
        ItemEntity?[] equipment, long equipmentRevision, WeaponGroupConfiguration groups, IReadOnlyList<string> equippedConsumables, Action? installAggregate = null)
    {
        if (inventoryRevision < InventoryController.Revision || equipmentRevision < EquipmentController.Revision) return installAggregate == null;
        if (!PrepareEquipmentSyncState(equipment, equipmentRevision, groups, equippedConsumables, out var confirmation, out var install)) return false;
        return EquipmentController.ItemStore.Confirm(new[] {
            new ItemContainerConfirmation(InventoryController.ItemContainer, inventory, inventoryRevision), confirmation }, () =>
            {
                install?.Invoke();
                installAggregate?.Invoke();
            });
    }

    internal bool ApplyEquipmentSyncState(ItemEntity?[] equipment, long revision, WeaponGroupConfiguration groups, IReadOnlyList<string> equippedConsumables)
    {
        if (revision < EquipmentController.Revision) return true;
        return PrepareEquipmentSyncState(equipment, revision, groups, equippedConsumables, out var confirmation, out var install) &&
            EquipmentController.ItemStore.Confirm(new[] { confirmation }, install);
    }

    internal bool PrepareEquipmentSyncState(ItemEntity?[] slots, long revision, WeaponGroupConfiguration groups,
        IReadOnlyList<string> equippedConsumables, out ItemContainerConfirmation confirmation, out Action? install)
    {
        confirmation = new(EquipmentController.ItemContainer, slots, revision);
        install = null;
        if (slots.Length != EquipmentController.Definitions.Count || revision < 0 || revision == long.MaxValue) return false;
        for (var i = 0; i < slots.Length; i++)
            if (slots[i] is { } item && (item.Count != 1 || !EquipmentController.CanPlace(EquipmentController.Definitions[i].Key, item.DefinitionId))) return false;
        try { install = EquipmentController.PrepareWeaponGroupConfirmation(slots, revision, groups, equippedConsumables); }
        catch (ArgumentException) { return false; }
        return true;
    }

    internal int CaptureWeaponSyncState(Span<ShipWeaponSyncState> destination)
    {
        var count = 0;
        var slots = EquipmentController.EquipmentSnapshot.Slots;
        for (var i = 0; i < slots.Count; i++)
        {
            if (slots[i] is not { WeaponRuntimeState: { } state } item) continue;
            if (count == destination.Length) throw new InvalidOperationException("Equipped weapon state exceeds protocol capacity.");
            destination[count++] = new(item.Id.Value, state.Revision, state.NextEligibleTick, state.Sequence,
                state.LastAcceptedTick, state.Rounds, state.ReloadStartTick, state.ReloadDeadlineTick);
        }
        return count;
    }

    private readonly WeaponRuntimeState?[] _confirmedWeapons = new WeaponRuntimeState?[WeaponSlotPolicy.MaxSlots];
    private readonly WeaponRuntimeState?[] _preparedWeapons = new WeaponRuntimeState?[WeaponSlotPolicy.MaxSlots];
    private readonly WeaponSupplyDefinition?[] _preparedWeaponSupplies = new WeaponSupplyDefinition?[WeaponSlotPolicy.MaxSlots];

    internal ShipSyncApplyResult ApplyWeaponSyncState(ReadOnlySpan<ShipWeaponSyncState> updates, long equipmentRevision, long tick)
    {
        if (equipmentRevision < EquipmentController.Revision) return ShipSyncApplyResult.Stale;
        if (equipmentRevision > EquipmentController.Revision) return ShipSyncApplyResult.MissingBaseline;
        if (updates.Length > _confirmedWeapons.Length) return ShipSyncApplyResult.Invalid;
        var changed = false;
        var slots = EquipmentController.EquipmentSnapshot.Slots;
        for (var i = 0; i < updates.Length; i++)
        {
            var update = updates[i];
            for (var j = 0; j < i; j++) if (updates[j].Item == update.Item) return ShipSyncApplyResult.Invalid;
            ItemEntity? match = null;
            for (var slot = 0; slot < slots.Count; slot++)
                if (slots[slot] is { } item && item.Id.Value == update.Item) { match = item; break; }
            if (match?.WeaponRuntimeState is not { } current || match.ItemDefinition is not WeaponItemDefinition weapon ||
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

    internal void ApplyAcceptedShotEvent(AcceptedShot shot, double timeline,
        Action<AcceptedShot, ShipController?, double>? present)
    {
        if (shot.Muzzle < 0 || shot.Muzzle >= ShipRuntime.WeaponFixturePoints.Count ||
            (ControllingPlayer?.ControlGeneration ?? 0) != shot.Generation) return;
        present?.Invoke(shot, this, timeline);
    }

    internal EntitySpawnRecord CaptureSpawnSyncState() => new(EntityId, Definition.Name,
        GlobalPosition, GlobalRotation, Velocity);

    internal void ApplySpawnSyncState(EntitySpawnRecord record)
    {
        Restore(record.Position, record.Rotation, record.Velocity, default);
        ResetKinematicTransform();
        ShipPresentation.Snap();
    }

    internal RestoredShipState CaptureRestorationState()
    {
        var runtime = ShipRuntime.CaptureState();
        var movement = CaptureMovementState();
        if (ShipRuntime.MiningActive && ShipRuntime.EnergyDepleted)
        {
            var enabled = ShipRuntime.CanMove(runtime.IsDepleted(ShipRuntime.ResolvedShipStats));
            movement = movement with { Configuration = movement.Configuration with { OperatingPermission = enabled } };
        }
        return new(CaptureSpawnSyncState(), _entityInventory?.ItemStore.Capture(_entityInventory.ItemContainer),
            _equipment?.ItemStore.Capture(_equipment.ItemContainer), runtime, movement)
        {
            ShipInstanceId = ShipInstanceId,
            CloakPing = CloakPing,
            EquippedConsumables = _equipment?.EquipmentSnapshot.EquippedConsumables ?? Array.Empty<string>(),
            WeaponGroupConfiguration = _equipment?.EquipmentSnapshot.WeaponGroupConfiguration ?? WeaponGroupConfiguration.Empty,
            HostileShipAgentState = Agent?.CaptureState(), AbilitySelection = _abilitySelection?.Entries ?? Array.Empty<AbilitySystem.AbilitySelectionEntry>()
        };
    }

    internal Action PrepareRestorationContainers(RestoredShipState saved, out ItemContainerRestoration equipment,
        out ItemContainerRestoration inventory)
    {
        var equipmentState = saved.Equipment!;
        equipment = new(EquipmentController.ItemContainer, equipmentState);
        inventory = new(InventoryController.ItemContainer, saved.Inventory!);
        var slots = new ItemEntity?[equipmentState.Slots.Count];
        for (var i = 0; i < slots.Length; i++) slots[i] = equipmentState.Slots[i];
        return EquipmentController.PrepareWeaponGroupConfirmation(slots, equipmentState.Revision, saved.WeaponGroupConfiguration, saved.EquippedConsumables);
    }

    internal void ApplyRestorationState(RestoredShipState saved)
    {
        _suppressDamageEffects = true;
        try
        {
            ShipRuntime.RestoreState(saved.Runtime, GameplayDefinitions.Current);
            ShipInstanceId = saved.ShipInstanceId;
            if (saved.CloakPing is { } sample)
            {
                if (!ShipRuntime.IsCloaked || !sample.Position.IsFinite() || sample.Tick != CloakPing?.Tick)
                    throw new ArgumentException("Invalid restored cloak radar sample.");
                CloakPing = sample;
            }
            if (!ShipRuntime.IsEnemy) AbilitySelection.Replace(saved.AbilitySelection);
            RestoreMovementState(saved.Movement);
        }
        finally { _suppressDamageEffects = false; }
    }
}
