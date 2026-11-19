using System;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.ItemSystem;

namespace sMPGWM.Scripts.ShipSystem;

public partial class ShipController
{
    internal AbilityActivationResult RequestAbility(AbilityRuntime abilities, string ability, AbilitySource source,
        ShipController? target, long tick)
    {
        if (!abilities.Definitions.Abilities.TryGetById(ability, out var definition)) return AbilityActivationResult.UnknownAbility;
        if (!AbilitySelection.Contains(ability, source)) return AbilityActivationResult.AbilityNotSelected;
        if (!Abilities.IsAvailable(definition, source)) return AbilityActivationResult.AbilitySourceChanged;
        if (target == null) return AbilityActivationResult.TargetIsNotALivingAlly;
        if (abilities.Definitions.Targeting.GetById(definition.TargetingId).LifeState == TargetLifeState.RevivableWreck &&
            target.ControllingPlayer?.RespawnRequested == true) return AbilityActivationResult.TargetIsNotALivingAlly;
        var context = new AbilityActivationContext(Runtime, target.Runtime, GlobalPosition.DistanceSquaredTo(target.GlobalPosition));
        if (source.Kind == AbilitySourceKind.Consumable)
        {
            var result = AbilityActivationResult.AbilitySourceChanged;
            Inventory.Items.UseOne(Inventory.Container, ItemEntityId.FromNetwork(source.Entity), commit =>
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
        var inventory = Inventory;
        var equipment = Equipment;
        if (!ReferenceEquals(inventory.Items, equipment.Items) ||
            !ItemCellResolver.TryResolve(request.Source, inventory, equipment, out var from) ||
            !ItemCellResolver.TryResolve(request.Destination, inventory, equipment, out var to)) return TransferResult.InvalidLocation;
        return inventory.Items.TransferItem(request.SourceEntity, from, to,
            request.Source.InventoryAddress.HasValue ? request.InventoryRevision : request.EquipmentRevision,
            request.Destination.InventoryAddress.HasValue ? request.InventoryRevision : request.EquipmentRevision, request.DestinationEntity);
    }
}
