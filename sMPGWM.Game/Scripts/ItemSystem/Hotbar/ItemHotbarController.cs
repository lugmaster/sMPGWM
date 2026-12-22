using System;
using System.Collections.Generic;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Scripts.ItemSystem.Hotbar;

public sealed class ItemHotbarController : IDisposable
{
    private readonly ItemHotbarState _state;
    private IInventoryView? _inventory;
    private IEquipmentView? _equipment;
    private readonly IItemTransfers _transfers;
    private readonly Action<Exception>? _reportError;
    private bool _disposed;
    private bool _restored;
    private readonly Predicate<HotbarBinding> _removeUnequippedWeapon;
    public Func<bool>? EquipmentAbilitiesAvailable { get; set; }
    private bool _cachedEquipmentAvailability;
    public Predicate<string>? SupportsAbility { private get; init; }
    public Func<AbilitySourceEntry, AbilitySource, bool>? AbilityAvailable { private get; set; }
    internal Func<string, AbilitySource, bool>? OrbDeployed { private get; set; }
    internal Func<string, AbilitySource, long>? Deadline { get; set; }
    internal Func<long>? Tick { get; set; }

    internal bool TrySource(HotbarBinding? binding, out AbilitySourceEntry entry, out AbilitySource source)
    {
        source = default;
        entry = default;
        if (_inventory == null || _equipment == null) return false;
        if (binding is EquipmentAbilityHotbarBinding ability)
        {
            var slot = FindEquipmentSlot(ability.SlotKey);
            if (slot < 0 || _equipment.EquipmentSnapshot.Slots[slot] is not { } module ||
                !module.TryGetAbility(ability.AbilityId, out var item, out var index)) return false;
            source = AbilitySource.Equipment(ability.SlotKey, checked((long)item.Id.Value));
            entry = item.ItemDefinition.Abilities[index];
            return true;
        }
        if (binding is ConsumableHotbarBinding consumable)
        {
            var slots = _inventory.InventorySnapshot.Slots;
            for (var i = 0; i < slots.Count; i++)
            {
                if (slots[i] is not { } stack || stack.DefinitionId != consumable.DefinitionId ||
                    !ItemHotbarPolicy.IsConsumable(stack.ItemDefinition)) continue;
                source = AbilitySource.Consumable(stack.DefinitionId, checked((long)stack.Id.Value));
                entry = stack.ItemDefinition.Abilities[0];
                return true;
            }
        }
        return false;
    }

    private int _abilityAvailabilityMask = -1;
    private HightechState _toggles;

    internal bool IsToolActive(string key) => key == "tool_1" ? _toggles.MiningActive : _toggles.RepairActive;
    internal bool IsAbilityActive(AbilityDefinition definition, AbilitySource source) =>
        GameplayDefinitions.Current.Effects.GetById(definition.EffectId) switch
        {
            CloakEffect => _toggles.IsCloaked,
            ShieldBlockEffect => _toggles.IsBlocking,
            DeployOrbEffect => OrbDeployed?.Invoke(definition.Id, source) == true,
            _ => false
        };

    private bool Ready(HotbarBinding binding) =>
        TrySource(binding, out var entry, out var source) &&
        (binding is not ConsumableHotbarBinding consumable || ItemHotbarPolicy.IsEquipped(_equipment!, consumable.DefinitionId)) &&
        SupportsAbility?.Invoke(entry.AbilityId) != false && AbilityAvailable?.Invoke(entry, source) != false;

    internal void RefreshAbilityState(HightechState state)
    {
        var mask = 0;
        for (var i = 0; i < _state.Entries.Count; i++)
        {
            var binding = _state.Entries[i];
            var available = binding is not (EquipmentAbilityHotbarBinding or ConsumableHotbarBinding) || Ready(binding);
            if (available) mask |= 1 << i;
        }
        if (mask == _abilityAvailabilityMask && _toggles.MiningActive == state.MiningActive &&
            _toggles.RepairActive == state.RepairActive && _toggles.IsCloaked == state.IsCloaked &&
            _toggles.IsBlocking == state.IsBlocking) return;
        _abilityAvailabilityMask = mask;
        _toggles = state;
        InvalidateAvailability();
    }

    public bool IsBound => _inventory != null && _equipment != null;

    public ItemHotbarController(IItemTransfers transfers, Action<Exception>? reportError = null)
        : this(new ItemHotbarState(), transfers, reportError) { }

    public ItemHotbarController(IInventoryView inventory, IEquipmentView equipment, IItemTransfers transfers,
        Action<Exception>? reportError = null)
        : this(transfers, reportError) => AttachViews(inventory, equipment);

    // TEST-SUPPORT: HOTBAR-SEED-CONTROLLER-*
    // Tests: sMPGWM.Tests.ItemSystem.ItemHotbarTests
    // Tests: sMPGWM.Tests.UiSystem.ItemInteractionControllerTests
    // Tests: sMPGWM.Tests.NetworkSystem.EquipmentConfigurationReplicationTests
    internal ItemHotbarController(ItemHotbarState state, IInventoryView inventory, IEquipmentView equipment,
        IItemTransfers transfers, Action<Exception>? reportError = null)
        : this(state, transfers, reportError) => AttachViews(inventory, equipment);

    private ItemHotbarController(ItemHotbarState state, IItemTransfers transfers, Action<Exception>? reportError)
    {
        ArgumentNullException.ThrowIfNull(transfers);
        _state = state;
        _transfers = transfers;
        _reportError = reportError;
        _removeUnequippedWeapon = IsUnequippedWeaponBinding;
    }

    internal void InvalidateAvailability()
    {
        _cachedHotbarRevision = -1;
        _availability.Clear();
        NotifyChanged();
    }

    public void Rebind(IInventoryView inventory, IEquipmentView equipment)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(inventory);
        ArgumentNullException.ThrowIfNull(equipment);
        _state.SetEditSession(0);
        DetachViews();
        AttachViews(inventory, equipment);
        _cachedInventoryRevision = -1;
        _cachedEquipmentRevision = -1;
        InvalidateAvailability();
    }

    public void Unbind()
    {
        if (_disposed) return;
        _state.SetEditSession(0);
        if (!IsBound) return;
        DetachViews();
        _cachedInventoryRevision = -1;
        _cachedEquipmentRevision = -1;
        InvalidateAvailability();
    }

    private void AttachViews(IInventoryView inventory, IEquipmentView equipment)
    {
        ArgumentNullException.ThrowIfNull(inventory);
        ArgumentNullException.ThrowIfNull(equipment);
        _inventory = inventory;
        _equipment = equipment;
        _inventory.Changed += OnInventoryChanged;
        _equipment.Changed += OnEquipmentChanged;
    }

    private void DetachViews()
    {
        if (_inventory != null) _inventory.Changed -= OnInventoryChanged;
        if (_equipment != null) _equipment.Changed -= OnEquipmentChanged;
        _inventory = null;
        _equipment = null;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _state.Changed -= NotifyChanged;
        DetachViews();
        _availability.Clear();
        _changed = null;
        _observers = Array.Empty<Delegate>();
        _state.Dispose();
    }

    private readonly Dictionary<string, string> _actionTitles = new();
    public void SetActionTitle(string key, string title)
    {
        _actionTitles[key] = title;
        _availability.Clear();
        _cachedHotbarRevision = -1;
        NotifyChanged();
    }
    // TEST-SUPPORT: HOTBAR-BIND-ACTION-*
    // Tests: sMPGWM.Tests.UiSystem.HotbarIconTests
    public void BindAction(int position, string key)
    {
        _state.SetEditSession(ulong.MaxValue);
        _state.Assign(ulong.MaxValue, _state.Revision, position, new ActionHotbarBinding(key));
        _state.SetEditSession(0);
    }

    public void InitializeEquipmentAbilities()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_equipment == null) throw new InvalidOperationException("Bind equipment before initializing hotbar assignments.");
        if (_restored) return;
        if (_state.Revision != 0) return;
        foreach (var binding in _state.Entries)
            if (binding != null) return;
        var position = 0;
        _state.SetEditSession(ulong.MaxValue);
        try
        {
            for (var slot = 0; slot < _equipment.Definitions.Count; slot++)
            {
                if (_equipment.EquipmentSnapshot.Slots[slot] is not { } item) continue;
                if (item.ItemDefinition is ToolItemDefinition)
                {
                    if (position == ItemHotbarState.PositionCount) return;
                    _state.Assign(ulong.MaxValue, _state.Revision, position++, new ToolHotbarBinding(_equipment.Definitions[slot].Key));
                }
                for (var index = 0; index < item.AbilityCount; index++)
                {
                    var ability = item.GetAbility(index).AbilityId;
                    if (SupportsAbility?.Invoke(ability) == false) continue;
                    if (position == ItemHotbarState.PositionCount) return;
                    var result = _state.Assign(ulong.MaxValue, _state.Revision, position++,
                        new EquipmentAbilityHotbarBinding(_equipment.Definitions[slot].Key, ability));
                    if (result != HotbarResult.Success)
                        throw new InvalidOperationException("Could not initialize equipment hotbar: " + result);
                }
            }
        }
        finally { _state.SetEditSession(0); }
    }

    public IReadOnlyList<HotbarBinding?> Entries => _state.Entries;
    public ItemHotbarSnapshot CaptureState() => new(_state.Revision, _state.Entries);

    internal ToolSystem.ToolSelection CaptureToolSelection()
    {
        var tools = ToolSystem.ToolSelection.None;
        for (var index = 0; index < _state.Entries.Count; index++)
            if (_state.Entries[index] is ToolHotbarBinding tool)
                tools |= tool.SlotKey == "tool_1" ? ToolSystem.ToolSelection.Mining : ToolSystem.ToolSelection.Repair;
        return tools;
    }

    public AbilitySelectionEntry[] CaptureAbilitySelection()
    {
        var count = 0;
        foreach (var binding in _state.Entries)
            if (binding is EquipmentAbilityHotbarBinding || binding is ConsumableHotbarBinding consumable &&
                GameplayDefinitions.Current.Items.GetById(consumable.DefinitionId).Abilities.Length == 1) count++;
        if (count == 0) return Array.Empty<AbilitySelectionEntry>();
        var entries = new AbilitySelectionEntry[count];
        var index = 0;
        foreach (var binding in _state.Entries)
            if (binding is EquipmentAbilityHotbarBinding ability)
                entries[index++] = new(ability.AbilityId, AbilitySourceKind.Equipment, ability.SlotKey);
            else if (binding is ConsumableHotbarBinding consumable &&
                     GameplayDefinitions.Current.Items.GetById(consumable.DefinitionId).Abilities is { Length: 1 } ids)
                entries[index++] = new(ids[0].AbilityId, AbilitySourceKind.Consumable, consumable.DefinitionId);
        return entries;
    }

    public void RestoreState(ItemHotbarSnapshot snapshot)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_equipment == null) throw new InvalidOperationException("Bind equipment before restoring hotbar assignments.");
        if (_restored) throw new InvalidOperationException("Hotbar state is already restored.");
        foreach (var binding in snapshot.Entries)
        {
            if (binding is ConsumableHotbarBinding consumable &&
                (!GameplayDefinitions.Current.Items.TryGetById(consumable.DefinitionId, out var item) || !ItemHotbarPolicy.IsConsumable(item)))
                throw new ArgumentException("Unknown restored hotbar item: " + consumable.DefinitionId);
            var slotKey = binding switch
            {
                EquipmentAbilityHotbarBinding ability => ability.SlotKey,
                ToolHotbarBinding tool => tool.SlotKey,
                WeaponHotbarBinding weapon => weapon.SlotKey,
                _ => null
            };
            if (slotKey != null)
            {
                var found = false;
                foreach (var slot in _equipment.Definitions)
                    if (slot.Key == slotKey) found = true;
                if (!found) throw new ArgumentException("Unknown restored hotbar equipment slot: " + slotKey);
            }
            if (binding is EquipmentAbilityHotbarBinding equipmentAbility &&
                !GameplayDefinitions.Current.AbilityDefinitions.TryGetById(equipmentAbility.AbilityId, out _))
                throw new ArgumentException("Unknown restored hotbar ability: " + equipmentAbility.AbilityId);
        }
        _state.RestoreState(snapshot);
        _restored = true;
        _state.RemoveBindings(_removeUnequippedWeapon);
        InvalidateAvailability();
    }
    public long Revision => _state.Revision;
    private Action? _changed;
    private Delegate[] _observers = Array.Empty<Delegate>();
    private readonly Dictionary<HotbarBinding, HotbarAvailability> _availability = new();
    private long _cachedHotbarRevision = -1;
    private long _cachedInventoryRevision = -1;
    private long _cachedEquipmentRevision = -1;
    private static readonly HotbarAvailability InvalidPosition = new(null, null, "", false);
    private static readonly HotbarAvailability UnboundPosition = new(null, null, "Hotbar is not bound to a ship", false);
    private static readonly HotbarAvailability EmptyPosition = new(null, null, "Empty hotbar position", false);
    public event Action Changed
    {
        add
        {
            if (value == null || _disposed) return;
            if (_changed == null)
            {
                _state.Changed += NotifyChanged;
            }
            _changed += value;
            _observers = _changed.GetInvocationList();
        }
        remove
        {
            _changed -= value;
            _observers = _changed?.GetInvocationList() ?? Array.Empty<Delegate>();
            if (_changed == null)
            {
                _state.Changed -= NotifyChanged;
            }
        }
    }

    private void OnInventoryChanged(InventorySnapshot _) => RefreshEquipmentBindings();
    private void OnEquipmentChanged(EquipmentSnapshot _) => RefreshEquipmentBindings();

    private void RefreshEquipmentBindings()
    {
        if (!IsBound) return;
        if (!_state.RemoveBindings(_removeUnequippedWeapon)) NotifyChanged();
    }

    private bool IsUnequippedWeaponBinding(HotbarBinding binding)
    {
        if (_equipment == null) return false;
        var key = binding switch
        {
            WeaponHotbarBinding weapon => weapon.SlotKey,
            _ => null
        };
        if (key == null) return false;
        var index = FindEquipmentSlot(key);
        if (index < 0) return binding is WeaponHotbarBinding;
        return _equipment.Definitions[index].IsWeaponSlot && _equipment.EquipmentSnapshot.Slots[index] == null;
    }
    private void NotifyChanged()
    {
        // Keep this publication's snapshot even if a handler changes subscriptions.
        foreach (Action handler in _observers)
        {
            try { handler(); }
            catch (Exception exception)
            {
                try { _reportError?.Invoke(exception); }
                catch (Exception) { }
            }
        }
    }

    private HotbarResult EditAvailability => _disposed ? HotbarResult.Disposed :
        IsBound ? HotbarResult.Success : HotbarResult.InvalidSession;
    public void SetEditSession(ulong session) => _state.SetEditSession(IsBound ? session : 0);
    public HotbarResult ValidateEdit(ulong session, long revision, int position)
    {
        var available = EditAvailability;
        return available != HotbarResult.Success ? available : _state.ValidateEdit(session, revision, position);
    }
    public HotbarResult ValidateMove(ulong session, long revision, int source, int destination)
    {
        var available = EditAvailability;
        return available != HotbarResult.Success ? available : _state.ValidateMove(session, revision, source, destination);
    }
    public HotbarResult Move(ulong session, long revision, int source, int destination)
    {
        var available = EditAvailability;
        return available != HotbarResult.Success ? available : _state.Move(session, revision, source, destination);
    }
    public HotbarResult Clear(ulong session, long revision, int position)
    {
        var available = EditAvailability;
        return available != HotbarResult.Success ? available : _state.Clear(session, revision, position);
    }

    public HotbarResult ValidateAssignment(HotbarAssignmentRequest request) => EvaluateAssignment(request, false);
    public HotbarResult Assign(HotbarAssignmentRequest request) => EvaluateAssignment(request, true);

    internal HotbarResult AssignConsumable(ulong session, long revision, int position, string definitionId, bool commit)
    {
        if (_equipment == null || !ItemHotbarPolicy.IsEquipped(_equipment, definitionId)) return HotbarResult.IneligibleSource;
        var binding = new ConsumableHotbarBinding(definitionId);
        return commit ? _state.Assign(session, revision, position, binding) :
            _state.ValidateAssignment(session, revision, position, binding);
    }

    private HotbarResult EvaluateAssignment(HotbarAssignmentRequest request, bool commit)
    {
        var available = EditAvailability;
        if (available != HotbarResult.Success) return available;
        var (session, hotbarRevision, position, source, entity, inventoryRevision, equipmentRevision) = request;
        var result = _state.ValidateEdit(session, hotbarRevision, position);
        if (result != HotbarResult.Success) return result;
        var validation = _transfers.Validate(new TransferRequest(session, source, entity, source, entity,
            inventoryRevision, equipmentRevision));
        if (validation != TransferResult.NoChange) return validation switch
        {
            TransferResult.InvalidSession => HotbarResult.InvalidSession,
            TransferResult.StaleRevision or TransferResult.StaleEntity => HotbarResult.StaleRevision,
            TransferResult.InvalidLocation => HotbarResult.InvalidLocation,
            TransferResult.Disposed => HotbarResult.Disposed,
            TransferResult.PublicationInProgress => HotbarResult.PublicationInProgress,
            // A validated transfer to the source itself can only be NoChange or a validation error.
            _ => throw new InvalidOperationException($"Unexpected source validation result: {validation}")
        };
        var sourceEntity = source.InventoryAddress.HasValue ? _inventory!.InventorySnapshot.Slots[source.InventoryAddress.Value] :
            _equipment!.EquipmentSnapshot.Slots[FindEquipmentSlot(source.EquipmentSlotKey!)];
        var definition = sourceEntity!.ItemDefinition;
        var current = _state.Entries[position];
        if (ItemHotbarPolicy.IsConsumable(definition))
            return AssignConsumable(session, hotbarRevision, position, definition.Id, commit);
        if (source.EquipmentSlotKey is { } toolSlot && definition is ToolItemDefinition &&
            (request.ToolAction || sourceEntity.AbilityCount == 0) && request.AbilityId == null)
        {
            var tool = new ToolHotbarBinding(toolSlot);
            if (current == tool) return HotbarResult.NoChange;
            return commit ? _state.Assign(session, hotbarRevision, position, tool) : HotbarResult.Success;
        }
        if (source.EquipmentSlotKey is { } slotKey && definition is WeaponItemDefinition && sourceEntity.AbilityCount == 0 && request.AbilityId == null)
        {
            if (current is WeaponHotbarBinding weapon && weapon.SlotKey == slotKey)
                return HotbarResult.NoChange;
            return commit ? _state.Assign(session, hotbarRevision, position, new WeaponHotbarBinding(slotKey)) :
                HotbarResult.Success;
        }
        if (source.EquipmentSlotKey is { } abilitySlot && sourceEntity.AbilityCount != 0)
        {
            if (request.AbilityId == null && sourceEntity.AbilityCount > 1)
                return commit ? HotbarResult.IneligibleSource : HotbarResult.Success;
            var id = request.AbilityId ?? sourceEntity.GetAbility(0).AbilityId;
            if (!sourceEntity.TryGetAbility(id, out _, out _) || SupportsAbility?.Invoke(id) == false)
                return HotbarResult.IneligibleSource;
            var binding = new EquipmentAbilityHotbarBinding(abilitySlot, id);
            if (current == binding) return HotbarResult.NoChange;
            return commit ? _state.Assign(session, hotbarRevision, position, binding) : HotbarResult.Success;
        }
        return HotbarResult.IneligibleSource;
    }

    private int FindEquipmentSlot(string key)
    {
        if (_equipment == null) return -1;
        for (var index = 0; index < _equipment.Definitions.Count; index++)
            if (_equipment.Definitions[index].Key == key) return index;
        return -1;
    }

    public HotbarAvailability Resolve(int position)
    {
        if (position is < 0 or >= ItemHotbarState.PositionCount) return InvalidPosition;
        if (_inventory == null || _equipment == null) return UnboundPosition;
        var inventorySnapshot = _inventory.InventorySnapshot;
        var equipmentSnapshot = _equipment.EquipmentSnapshot;
        var equipmentAvailable = EquipmentAbilitiesAvailable?.Invoke() ?? true;
        // Resolve can be called without subscribers, so events alone cannot invalidate this cache.
        if (_cachedEquipmentAvailability != equipmentAvailable || _cachedHotbarRevision != _state.Revision || _cachedInventoryRevision != inventorySnapshot.Revision ||
            _cachedEquipmentRevision != equipmentSnapshot.Revision)
        {
            _availability.Clear();
            _cachedEquipmentAvailability = equipmentAvailable;
            _cachedHotbarRevision = _state.Revision;
            _cachedInventoryRevision = inventorySnapshot.Revision;
            _cachedEquipmentRevision = equipmentSnapshot.Revision;
        }
        var binding = _state.Entries[position];
        if (binding == null) return EmptyPosition;
        if (_availability.TryGetValue(binding, out var cached))
        {
            if (AbilityAvailable == null || binding is not (EquipmentAbilityHotbarBinding or ConsumableHotbarBinding))
                return cached;
            var ready = (binding is not EquipmentAbilityHotbarBinding || equipmentAvailable) && Ready(binding);
            if (cached.Available == ready) return cached;
            return _availability[binding] = cached with { Available = ready };
        }
        var availability = ResolveBinding(binding, inventorySnapshot, equipmentSnapshot);
        _availability.Add(binding, availability);
        return availability;
    }

    private HotbarAvailability ResolveBinding(HotbarBinding binding, InventorySnapshot inventorySnapshot,
        EquipmentSnapshot equipmentSnapshot)
    {
        switch (binding)
        {
            case EquipmentAbilityHotbarBinding ability:
                var slot = FindEquipmentSlot(ability.SlotKey);
                var source = slot < 0 ? null : equipmentSnapshot.Slots[slot];
                var definition = GameplayDefinitions.Current.AbilityDefinitions.GetById(ability.AbilityId);
                return new(source?.DefinitionId, null, definition.DisplayName, _cachedEquipmentAvailability && Ready(binding));
            case ConsumableHotbarBinding consumable:
                long quantity = 0;
                for (var i = 0; i < inventorySnapshot.Slots.Count; i++)
                    if (inventorySnapshot.Slots[i] is { } entity && entity.DefinitionId == consumable.DefinitionId)
                        quantity = checked(quantity + entity.Count);
                var consumableDefinition = GameplayDefinitions.Current.Items.GetById(consumable.DefinitionId);
                return new(consumable.DefinitionId, quantity, consumableDefinition.DisplayName, quantity > 0 && Ready(binding));
            case ToolHotbarBinding tool:
                var toolSlot = FindEquipmentSlot(tool.SlotKey);
                if (toolSlot < 0) return new(null, null, tool.SlotKey, false);
                var laser = equipmentSnapshot.Slots[toolSlot];
                return new(laser?.DefinitionId, null, _equipment!.Definitions[toolSlot].DisplayName,
                    laser?.ItemDefinition is ToolItemDefinition && _cachedEquipmentAvailability);
            case WeaponHotbarBinding weapon:
                var index = FindEquipmentSlot(weapon.SlotKey);
                if (index < 0) return new(null, null, weapon.SlotKey, false);
                var equipped = equipmentSnapshot.Slots[index];
                return new(equipped?.DefinitionId, null, _equipment!.Definitions[index].DisplayName, equipped != null);
            case ActionHotbarBinding action:
                return new(null, null, _actionTitles.TryGetValue(action.ActionKey, out var title) ? title : action.ActionKey, true);
            default:
                return EmptyPosition;
        }
    }

    public HotbarResult Activate(int position, Action<string> activateAction, Action<ItemHotbarActivationRequest> activateItem)
    {
        if (_disposed) return HotbarResult.Disposed;
        var availability = Resolve(position);
        if (!availability.Available) return HotbarResult.Unavailable;
        var binding = _state.Entries[position]!;
        if (binding is ActionHotbarBinding action) activateAction(action.ActionKey);
        else activateItem(new ItemHotbarActivationRequest(position, binding, availability.DefinitionId!, availability.Quantity));
        return HotbarResult.Success;
    }
}

