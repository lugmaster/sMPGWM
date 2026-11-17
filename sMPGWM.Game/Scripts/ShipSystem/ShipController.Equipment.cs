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
    public EquipmentController Equipment => _equipment ?? throw new InvalidOperationException("Ship equipment has not been configured.");

    public void ConfigureEquipment(ItemStore store, bool authoritative)
    {
        ObjectDisposedException.ThrowIf(_released || _equipmentReleased, this);
        if (_equipment != null)
        {
            if (!ReferenceEquals(_equipment.Items, store)) throw new InvalidOperationException("Ship equipment already belongs to another store.");
            SetEquipmentAuthority(authoritative);
            return;
        }
        _equipment = new(store, EquipmentSlotDefinition.Defaults);
        Equipment.PrepareShipChange = PrepareEquipmentChange;
        Equipment.Container.PublishDomainChange = PublishEquipmentChange;
        try { SetEquipmentAuthority(authoritative); }
        catch
        {
            ReleaseEquipment();
            _equipment = null;
            _authoritativeEquipment = false;
            _equipmentReleased = false;
            throw;
        }
        _weapons = new(this);
    }

    private void SetEquipmentAuthority(bool authoritative)
    {
        if (_authoritativeEquipment == authoritative) return;
        var previous = _authoritativeEquipment;
        _authoritativeEquipment = authoritative;
        if (!authoritative) return;
        Action install;
        try { install = PrepareEquipmentChange(Equipment.Container.Entities); }
        catch { _authoritativeEquipment = previous; throw; }
        install();
        PublishEquipmentChange();
    }

    private Action PrepareEquipmentChange(ItemEntity?[] slots)
    {
        var install = Runtime.PrepareEquipmentChange(Definition, Equipment, slots, _authoritativeEquipment);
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
        Runtime.PublishChanges();
    }

    public void EvictEquipmentReplica()
    {
        if (_authoritativeEquipment) throw new InvalidOperationException("Cannot evict authoritative equipment.");
        Equipment.Items.EvictReplica(Equipment.Container);
    }

    public bool ProvidesEquipmentAbility(string slot, long source, string ability)
    {
        if (_equipmentReleased || source <= 0) return false;
        return GameplayDataSystem.GameplayDefinitions.Current.Abilities.TryGetById(ability, out var definition) &&
               Abilities.IsAvailable(definition, AbilitySystem.AbilitySource.Equipment(slot, source));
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
