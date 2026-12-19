using System;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.StatSystem;

namespace sMPGWM.Scripts.ShipSystem;

public partial class ShipController
{
    private EquipmentController? _equipment;
    private bool _authoritativeEquipment;
    private bool _equipmentReleased;
    private bool _publishEquipmentGameplay;
    private long _equipmentTransferTick;
    public EquipmentController EquipmentController => _equipment ?? throw new InvalidOperationException("Ship equipment has not been configured.");

    public void ConfigureEquipment(ItemStore store, bool authoritative)
    {
        ObjectDisposedException.ThrowIf(_released || _equipmentReleased, this);
        if (Definition?.Enemy != null) throw new InvalidOperationException("Enemy ships have no equipment.");
        if (_equipment != null)
        {
            if (!ReferenceEquals(_equipment.ItemStore, store)) throw new InvalidOperationException("Ship equipment already belongs to another store.");
            SetEquipmentAuthority(authoritative);
            return;
        }
        _equipment = new(store, EquipmentSlotDefinition.Defaults);
        EquipmentController.PrepareShipChange = PrepareEquipmentChange;
        EquipmentController.ItemContainer.PublishDomainChange = PublishEquipmentChange;
        try { SetEquipmentAuthority(authoritative); }
        catch
        {
            ReleaseEquipment();
            _equipment = null;
            _authoritativeEquipment = false;
            _equipmentReleased = false;
            throw;
        }
    }

    private void SetEquipmentAuthority(bool authoritative)
    {
        if (_authoritativeEquipment == authoritative) return;
        var previous = _authoritativeEquipment;
        _authoritativeEquipment = authoritative;
        if (!authoritative) return;
        Action install;
        try { install = PrepareEquipmentChange(EquipmentController.ItemContainer.Entities); }
        catch { _authoritativeEquipment = previous; throw; }
        install();
        PublishEquipmentChange();
    }

    private Action PrepareEquipmentChange(ItemEntity?[] slots)
    {
        var install = ShipRuntime.PrepareEquipmentChange(Definition, EquipmentController, slots, _authoritativeEquipment,
            _equipmentTransferTick);
        return () =>
        {
            install();
            _publishEquipmentGameplay = _authoritativeEquipment;
        };
    }

    private void PublishEquipmentChange()
    {
        if (!_publishEquipmentGameplay) return;
        _publishEquipmentGameplay = false;
        ShipRuntime.PublishChanges();
    }

    public void EvictEquipmentReplica()
    {
        if (_authoritativeEquipment) throw new InvalidOperationException("Cannot evict authoritative equipment.");
        EquipmentController.ItemStore.EvictReplica(EquipmentController.ItemContainer);
    }

    public bool ProvidesEquipmentAbility(string slot, long source, string ability)
    {
        if (_equipmentReleased || source <= 0) return false;
        return GameplayDataSystem.GameplayDefinitions.Current.AbilityDefinitions.TryGetById(ability, out var definition) &&
               AbilitySet.IsAvailable(definition, AbilitySystem.AbilitySource.Equipment(slot, source));
    }

    internal void ReleaseEquipment()
    {
        if (_equipmentReleased) return;
        _equipmentReleased = true;
        _runtime?.ReleaseEquipmentGrants();
        _equipment?.Dispose();
        _publishEquipmentGameplay = false;
    }
}
