using System;
using Godot;
using sMPGWM.Scripts.WorldSystem;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.ItemSystem;

namespace sMPGWM.Scripts.ShipSystem;

public partial class ShipController
{
    internal AbilityActivationResult RequestAbility(AbilityRuntime abilities, string ability, AbilitySource source,
        ShipController? target, long tick, GameWorld? world = null, Vector2? destination = null)
    {
        if (!abilities.GameplayCatalogues.AbilityDefinitions.TryGetById(ability, out var definition)) return AbilityActivationResult.UnknownAbility;
        if (!AbilitySelection.Contains(ability, source)) return AbilityActivationResult.AbilityNotSelected;
        if (!source.TryResolve(ability, EquipmentController, InventoryController, out var item, out var index)) return AbilityActivationResult.AbilitySourceChanged;
        var targeting = abilities.GameplayCatalogues.Targeting.GetById(definition.TargetingId);
        if (target == null) return AbilityEligibility.InvalidTarget(definition.Targets, source.Kind == AbilitySourceKind.Consumable);
        var context = new AbilityActivationContext(ShipRuntime, target.ShipRuntime, GlobalPosition.DistanceSquaredTo(target.GlobalPosition))
            { Origin = this, Recipient = target };
        if (world != null) abilities.Bind(world);
        var effect = abilities.GameplayCatalogues.Effects.GetById(definition.EffectId);
        if (effect is TeleportEffect jump)
        {
            if (world == null || destination is not { } point || target != this)
                return AbilityActivationResult.DestinationBlocked;
            var rejection = TeleportPlacement.Validate(world, this, point, jump.Range);
            if (rejection != AbilityActivationResult.Accepted) return rejection;
            context = context with { TeleportShip = this, Destination = point };
        }
        else if (effect is DeployOrbEffect && !destination.HasValue)
        {
            if (world == null || target != this) return AbilityActivationResult.InvalidGameplayValues;
            context = context with { Detonate = true };
        }
        else if (targeting.Kind == TargetKind.Point)
        {
            if (world == null || destination is not { } centre || !centre.IsFinite() || target != this)
                return AbilityActivationResult.InvalidGameplayValues;
            context = context with { Destination = centre, DistanceSquared = GlobalPosition.DistanceSquaredTo(centre) };
        }
        else if (destination.HasValue) return AbilityActivationResult.InvalidGameplayValues;
        if (source.Kind == AbilitySourceKind.Consumable)
        {
            var result = AbilityActivationResult.AbilitySourceChanged;
            InventoryController.ItemStore.UseOne(InventoryController.ItemContainer, ItemEntityId.FromNetwork(source.Entity), commit =>
            {
                result = abilities.ActivateEntry(item.ItemDefinition.Abilities[index], context, tick, source.Owner(abilities.GameplayCatalogues), item, index, commit);
                return result == AbilityActivationResult.Accepted;
            });
            return result;
        }
        return abilities.ActivateEntry(item.ItemDefinition.Abilities[index], context, tick, source.Entity, item, index);
    }

    internal TransferResult RequestItemTransfer(TransferRequest request, long tick = 0)
    {
        var inventory = InventoryController;
        var equipment = EquipmentController;
        if (!ReferenceEquals(inventory.ItemStore, equipment.ItemStore) ||
            !ItemCellResolver.TryResolve(request.Source, inventory, equipment, out var from) ||
            !ItemCellResolver.TryResolve(request.Destination, inventory, equipment, out var to)) return TransferResult.InvalidLocation;
        // Transfers commit before the ship advances to this simulation tick.
        _equipmentTransferTick = tick;
        try
        {
            if (request.RuntimeSlot.HasValue)
                return request.TransferRuntime(inventory.ItemStore, from, to, tick, true);
            return inventory.ItemStore.TransferItem(request.SourceEntity, from, to,
                request.Source.InventoryAddress.HasValue ? request.InventoryRevision : request.EquipmentRevision,
                request.Destination.InventoryAddress.HasValue ? request.InventoryRevision : request.EquipmentRevision, request.DestinationEntity, quantity: request.Quantity);
        }
        finally { _equipmentTransferTick = 0; }
    }
}
