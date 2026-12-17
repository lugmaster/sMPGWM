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
        if (!AbilitySet.IsAvailable(definition, source)) return AbilityActivationResult.AbilitySourceChanged;
        if (target == null) return AbilityActivationResult.TargetIsNotALivingAlly;
        if (abilities.GameplayCatalogues.Targeting.GetById(definition.TargetingId).LifeState == TargetLifeState.RevivableWreck &&
            target.ControllingPlayer?.RespawnRequested == true) return AbilityActivationResult.TargetIsNotALivingAlly;
        var context = new AbilityActivationContext(ShipRuntime, target.ShipRuntime, GlobalPosition.DistanceSquaredTo(target.GlobalPosition));
        if (abilities.GameplayCatalogues.Effects.GetById(definition.EffectId) is TeleportEffect jump)
        {
            if (world == null || destination is not { } point || target != this)
                return AbilityActivationResult.DestinationBlocked;
            var rejection = TeleportPlacement.Validate(world, this, point, jump.Range);
            if (rejection != AbilityActivationResult.Accepted) return rejection;
            context = context with { TeleportShip = this, Destination = point };
        }
        else if (destination.HasValue) return AbilityActivationResult.InvalidGameplayValues;
        if (source.Kind == AbilitySourceKind.Consumable)
        {
            var result = AbilityActivationResult.AbilitySourceChanged;
            InventoryController.ItemStore.UseOne(InventoryController.ItemContainer, ItemEntityId.FromNetwork(source.Entity), commit =>
            {
                result = abilities.Activate(ability, context, tick, sourceValidated: true, commitSource: commit);
                return result == AbilityActivationResult.Accepted;
            });
            return result;
        }
        return abilities.Activate(ability, context, tick);
    }

    internal TransferResult RequestItemTransfer(TransferRequest request)
    {
        var inventory = InventoryController;
        var equipment = EquipmentController;
        if (!ReferenceEquals(inventory.ItemStore, equipment.ItemStore) ||
            !ItemCellResolver.TryResolve(request.Source, inventory, equipment, out var from) ||
            !ItemCellResolver.TryResolve(request.Destination, inventory, equipment, out var to)) return TransferResult.InvalidLocation;
        return inventory.ItemStore.TransferItem(request.SourceEntity, from, to,
            request.Source.InventoryAddress.HasValue ? request.InventoryRevision : request.EquipmentRevision,
            request.Destination.InventoryAddress.HasValue ? request.InventoryRevision : request.EquipmentRevision, request.DestinationEntity, quantity: request.Quantity);
    }
}
