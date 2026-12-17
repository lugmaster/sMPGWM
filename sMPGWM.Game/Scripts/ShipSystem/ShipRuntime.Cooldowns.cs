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

    public bool IsAbilityOnCooldown(string abilityId, long tick)
    {
        for (var i = 0; i < _abilityCooldowns.Count; i++)
            if (_abilityCooldowns[i].AbilityId == abilityId) return tick < _abilityCooldowns[i].Deadline;
        return false;
    }

    internal void ValidateAbilityCooldown(string abilityId, long deadline)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (string.IsNullOrWhiteSpace(abilityId) || abilityId.Length > 64 || deadline <= 0)
            throw new ArgumentException("Invalid ability cooldown.");
        _ = checked(Revision + 1);
        var limit = IsCloaked && abilityId != _cloakAbilityId ? MaxAbilityCooldowns - 1 : MaxAbilityCooldowns;
        if (_abilityCooldowns.Count < limit) return;
        for (var i = 0; i < _abilityCooldowns.Count; i++)
            if (_abilityCooldowns[i].AbilityId == abilityId) return;
        throw new InvalidOperationException("Ability cooldown limit reached.");
    }

    internal void StartAbilityCooldown(string abilityId, long deadline)
    {
        ValidateAbilityCooldown(abilityId, deadline);
        for (var i = 0; i < _abilityCooldowns.Count; i++)
        {
            if (_abilityCooldowns[i].AbilityId != abilityId) continue;
            _abilityCooldowns[i] = new(abilityId, deadline);
            Revision = checked(Revision + 1);
            return;
        }
        _abilityCooldowns.Add(new(abilityId, deadline));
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
                if (cooldowns[j].AbilityId == cooldown.AbilityId) throw new ArgumentException("Duplicate ability cooldown.");
        }
    }
}
