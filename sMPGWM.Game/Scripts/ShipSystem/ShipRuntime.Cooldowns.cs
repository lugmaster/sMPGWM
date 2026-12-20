using System;
using System.Collections.Generic;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.GameplayDataSystem;

namespace sMPGWM.Scripts.ShipSystem;

public sealed partial class ShipRuntime
{
    public const int MaxAbilityCooldowns = 64;
    private readonly List<AbilityCooldownState> _abilityCooldowns = new(MaxAbilityCooldowns);
    public IReadOnlyList<AbilityCooldownState> AbilityCooldowns { get; }

    // A positive owner is an item identity, zero is the enemy and negative values encode consumable indices.
    public long AbilityDeadline(string abilityId, AbilitySource source)
    {
        if (source.Kind != AbilitySourceKind.Equipment) return Deadline(abilityId, source.Owner(GameplayDefinitions.Current));
        var deadline = Deadline(abilityId, source.Entity);
        var item = FindProvider(_abilityEquipment, abilityId, source.Entity, out var index);
        return item == null ? deadline : Math.Max(deadline, item.CooldownDeadlineTicks[index]);
    }

    public bool IsAbilityOnCooldown(string abilityId, AbilitySource source, long tick) => tick < AbilityDeadline(abilityId, source);
    internal bool IsEnemyAbilityOnCooldown(string abilityId, long tick) => tick < Deadline(abilityId, 0);

    internal bool StartDeferredCooldown(string abilityId, long owner, long tick)
    {
        var item = FindProvider(_abilityEquipment, abilityId, owner, out var index);
        if (item == null || !HasCooldownSlot(abilityId, owner)) return false;
        var cooldown = item.GetAbility(index).CooldownTicks;
        if (cooldown == 0) return true;
        var deadline = checked(tick + cooldown);
        StartAbilityCooldown(abilityId, deadline, owner);
        item.CooldownDeadlineTicks[index] = deadline;
        PublishChanges();
        return true;
    }

    internal long Deadline(string abilityId, long owner)
    {
        for (var i = 0; i < _abilityCooldowns.Count; i++)
            if (_abilityCooldowns[i].AbilityId == abilityId && _abilityCooldowns[i].Owner == owner)
                return _abilityCooldowns[i].Deadline;
        return 0;
    }

    internal void ValidateAbilityCooldown(string abilityId, long deadline, long owner)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (string.IsNullOrWhiteSpace(abilityId) || abilityId.Length > 64 || deadline <= 0)
            throw new ArgumentException("Invalid ability cooldown.");
        _ = checked(Revision + 1);
        if (!HasCooldownSlot(abilityId, owner)) throw new InvalidOperationException("Ability cooldown limit reached.");
    }

    private bool HasCooldownSlot(string abilityId, long owner)
    {
        var limit = IsCloaked && abilityId != _cloakAbilityId ? MaxAbilityCooldowns - 1 : MaxAbilityCooldowns;
        return _abilityCooldowns.Count < limit || Deadline(abilityId, owner) > 0;
    }

    internal void StartAbilityCooldown(string abilityId, long deadline, long owner)
    {
        ValidateAbilityCooldown(abilityId, deadline, owner);
        for (var i = 0; i < _abilityCooldowns.Count; i++)
        {
            if (_abilityCooldowns[i].AbilityId != abilityId || _abilityCooldowns[i].Owner != owner) continue;
            _abilityCooldowns[i] = new(abilityId, deadline, owner);
            Revision = checked(Revision + 1);
            return;
        }
        _abilityCooldowns.Add(new(abilityId, deadline, owner));
        Revision = checked(Revision + 1);
    }

    private bool ExpireAbilityCooldowns(long tick)
    {
        var changed = false;
        for (var i = _abilityCooldowns.Count - 1; i >= 0; i--)
        {
            if (_abilityCooldowns[i].Deadline > tick) continue;
            _abilityCooldowns.RemoveAt(i);
            changed = true;
        }
        if (changed) Revision = checked(Revision + 1);
        return changed;
    }

    private AbilityCooldownState[] CaptureCooldowns() => _abilityCooldowns.ToArray();

    private void ConfirmCooldowns(IReadOnlyList<AbilityCooldownState> cooldowns)
    {
        _abilityCooldowns.Clear();
        for (var i = 0; i < cooldowns.Count; i++) _abilityCooldowns.Add(cooldowns[i]);
    }

    internal static void ValidateCooldowns(IReadOnlyList<AbilityCooldownState> cooldowns, GameplayCatalogues? definitions = null)
    {
        ArgumentNullException.ThrowIfNull(cooldowns);
        if (cooldowns.Count > MaxAbilityCooldowns) throw new ArgumentException("Ability cooldown limit exceeded.");
        for (var i = 0; i < cooldowns.Count; i++)
        {
            var cooldown = cooldowns[i];
            if (string.IsNullOrWhiteSpace(cooldown.AbilityId) || cooldown.AbilityId.Length > 64 || cooldown.Deadline <= 0 ||
                definitions != null && !definitions.AbilityDefinitions.TryGetById(cooldown.AbilityId, out _))
                throw new ArgumentException("Invalid ability cooldown.");
            for (var j = 0; j < i; j++)
                if (cooldowns[j].AbilityId == cooldown.AbilityId && cooldowns[j].Owner == cooldown.Owner) throw new ArgumentException("Duplicate ability cooldown.");
        }
    }
}
