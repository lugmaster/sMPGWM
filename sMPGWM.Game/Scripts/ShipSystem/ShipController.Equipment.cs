using System;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.StatSystem;

namespace sMPGWM.Scripts.ShipSystem;

public partial class ShipController
{
    private EquipmentController? _equipment;
    private ItemEntityId?[] _equipmentSourceItems = Array.Empty<ItemEntityId?>();
    private StatContributionSource?[] _equipmentSources = Array.Empty<StatContributionSource?>();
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
        _equipmentSourceItems = new ItemEntityId?[Equipment.Definitions.Count];
        _equipmentSources = new StatContributionSource?[Equipment.Definitions.Count];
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
        var stats = _authoritativeEquipment ? EquipmentStatCalculator.Calculate(Definition.StatModifiers, Definition.Mass,
            slots, Equipment.Definitions) : default;
        var batterySlot = Equipment.FindSlot("battery");
        var battery = batterySlot >= 0 ? slots[batterySlot]?.Id.Value ?? 0 : 0;
        if (_authoritativeEquipment) Runtime.ValidateEquipment(stats, battery);
        Action?[]? grants = null;
        for (var i = 0; i < slots.Length; i++)
        {
            if (slots[i] is not { } item || item.Definition.AbilityIds.Count == 0 || _equipmentSourceItems[i] == item.Id) continue;
            var source = new StatContributionSource(StatContributionKind.Equipment, checked((long)item.Id.Value));
            grants ??= new Action?[slots.Length];
            grants[i] = Runtime.Grants.PrepareSource(source, item.Definition.AbilityIds);
        }
        return () => ApplyEquipmentChange(slots, stats, battery, grants);
    }

    private void ApplyEquipmentChange(ItemEntity?[] slots, ResolvedShipStats stats, ulong battery, Action?[]? grants)
    {
        for (var i = 0; i < slots.Length; i++)
            if (_equipmentSourceItems[i] != slots[i]?.Id && _equipmentSources[i] is { } previous)
                Runtime.Grants.RemoveSource(previous);
        for (var i = 0; i < slots.Length; i++)
        {
            if (_equipmentSourceItems[i] == slots[i]?.Id) continue;
            _equipmentSourceItems[i] = slots[i]?.Id;
            _equipmentSources[i] = slots[i] is { } item && item.Definition.AbilityIds.Count != 0
                ? new StatContributionSource(StatContributionKind.Equipment, (long)item.Id.Value) : null;
            grants?[i]?.Invoke();
        }
        if (!_authoritativeEquipment) return;
        Runtime.ApplyEquipment(stats, battery, publish: false);
        RefreshMovementConfiguration();
        _publishEquipmentGameplay = true;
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
        var index = Equipment.FindSlot(slot);
        if (index < 0 || Equipment.Snapshot.Slots[index] is not { } item || item.Id.Value != (ulong)source) return false;
        foreach (var id in item.Definition.AbilityIds)
            if (id == ability) return true;
        return false;
    }

    internal void ReleaseEquipment()
    {
        if (_equipmentReleased) return;
        _equipmentReleased = true;
        for (var i = 0; i < _equipmentSources.Length; i++)
            if (_equipmentSources[i] is { } source) Runtime.Grants.RemoveSource(source);
        _equipment?.Dispose();
        _publishEquipmentGameplay = false;
    }
}
