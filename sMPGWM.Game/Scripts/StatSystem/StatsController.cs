using sMPGWM.Scripts.ShipSystem;
using System;
using System.Collections.Generic;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.WeaponSystem;

namespace sMPGWM.Scripts.StatSystem;

public sealed class StatsController
{
    public const int MaximumContributions = 64;
    public const int MaximumModifiersPerSource = 32;
    private const int StatCount = (int)ShipStat.MiningEfficiency + 1;
    private readonly SourceEntry[] _sources = new SourceEntry[MaximumContributions];
    private int _count;
    // Replica totals already include effects. Only the breakdown and per-item weapon values need their sources.
    private SourceEntry[]? _confirmedEffects;
    private int _confirmedCount;
    private ReadOnlySpan<SourceEntry> DisplaySources => _confirmedCount == 0
        ? _sources.AsSpan(0, _count)
        : _confirmedEffects.AsSpan(0, _confirmedCount);
    private IReadOnlyList<ItemEntity?>? _weaponEquipment;
    private EquipmentStatContribution[] _equipmentContributions = Array.Empty<EquipmentStatContribution>();

    internal void SetEquipmentContributions(EquipmentStatContribution[] contributions) => _equipmentContributions = contributions;
    private bool _effectsEnabled = true;
    public long WeaponRevision { get; private set; } = 1;
    public InstalledShipConfiguration InstalledShipConfiguration { get; private set; }
    public ResolvedShipStats BaseStats { get; private set; }
    public ResolvedShipStats ResolvedShipStats { get; private set; }
    private readonly record struct SourceEntry(StatContributionSource Source, StatModifier[] Modifiers);

    public ResolvedShipStats Preview(ResolvedShipStats inputs, bool? effectsEnabled = null) =>
        Resolve(inputs, InstalledShipConfiguration, effectsEnabled ?? _effectsEnabled, _sources.AsSpan(0, _count), equipment: _weaponEquipment);

    public ResolvedShipStats Preview(ResolvedShipStats inputs, InstalledShipConfiguration configuration) =>
        Resolve(inputs, configuration, _effectsEnabled, _sources.AsSpan(0, _count), equipment: _weaponEquipment);

    public void SetBaseStats(ResolvedShipStats inputs, InstalledShipConfiguration configuration)
    {
        var effective = Preview(inputs, configuration);
        BaseStats = inputs;
        InstalledShipConfiguration = configuration;
        ResolvedShipStats = effective;
    }

    public void SetEffectsEnabled(bool enabled)
    {
        if (_effectsEnabled == enabled) return;
        var effective = Preview(BaseStats, enabled);
        if (HasWeaponModifiers()) WeaponRevision++;
        _effectsEnabled = enabled;
        ResolvedShipStats = effective;
    }

    public ResolvedShipStats PreviewSource(StatContributionSource source, ReadOnlySpan<StatModifier> modifiers)
    {
        ValidateSource(source);
        Span<StatModifier> normalized = stackalloc StatModifier[MaximumModifiersPerSource];
        Normalize(modifiers, normalized);
        ValidateCapacity(source, modifiers.Length);
        return Resolve(BaseStats, InstalledShipConfiguration, _effectsEnabled, _sources.AsSpan(0, _count), source,
            normalized[..modifiers.Length], _weaponEquipment);
    }

    public bool SetSource(StatContributionSource source, ReadOnlySpan<StatModifier> modifiers)
    {
        ValidateSource(source);
        Span<StatModifier> normalized = stackalloc StatModifier[MaximumModifiersPerSource];
        Normalize(modifiers, normalized);
        normalized = normalized[..modifiers.Length];
        ValidateCapacity(source, modifiers.Length);
        var index = FindSource(source);
        var existing = index < _count && _sources[index].Source == source;
        if (existing && normalized.SequenceEqual(_sources[index].Modifiers)) return false;
        if (!existing && modifiers.IsEmpty) return false;
        var effective = Resolve(BaseStats, InstalledShipConfiguration, _effectsEnabled, _sources.AsSpan(0, _count), source, normalized, _weaponEquipment);
        if (ContainsWeaponModifiers(normalized) || existing && ContainsWeaponModifiers(_sources[index].Modifiers)) WeaponRevision++;
        if (modifiers.IsEmpty)
        {
            Array.Copy(_sources, index + 1, _sources, index, --_count - index);
            _sources[_count] = default;
        }
        else
        {
            var values = existing && normalized.Length == _sources[index].Modifiers.Length
                ? _sources[index].Modifiers : new StatModifier[normalized.Length];
            normalized.CopyTo(values);
            if (!existing)
            {
                Array.Copy(_sources, index, _sources, index + 1, _count - index);
                _count++;
            }
            _sources[index] = new(source, values);
        }
        ResolvedShipStats = effective;
        return true;
    }

    public bool RemoveSource(StatContributionSource source) => SetSource(source, ReadOnlySpan<StatModifier>.Empty);

    public StatModifierSourceState[] CaptureSources(bool includeEffects = true)
    {
        var count = 0;
        for (var i = 0; i < _count; i++)
            if (includeEffects || _sources[i].Source.Kind != StatContributionKind.Effect) count++;
        var result = new StatModifierSourceState[count];
        var index = 0;
        for (var i = 0; i < _count; i++)
        {
            var entry = _sources[i];
            if (includeEffects || entry.Source.Kind != StatContributionKind.Effect)
                result[index++] = new(entry.Source, entry.Modifiers);
        }
        return result;
    }

    public void RestoreSources(ReadOnlySpan<StatModifierSourceState> sources)
    {
        if (sources.Length > MaximumContributions) throw new ArgumentException("Stat source limit exceeded.", nameof(sources));
        var prepared = new SourceEntry[sources.Length];
        Span<StatModifier> normalized = stackalloc StatModifier[MaximumModifiersPerSource];
        for (var i = 0; i < sources.Length; i++)
        {
            var state = sources[i] ?? throw new ArgumentException("Missing stat source.", nameof(sources));
            ValidateSource(state.Source);
            if (state.Values.IsEmpty) throw new ArgumentException("Restored sources must contain modifiers.", nameof(sources));
            Normalize(state.Values, normalized);
            var index = i;
            while (index > 0 && Compare(prepared[index - 1].Source, state.Source) > 0)
            {
                prepared[index] = prepared[index - 1];
                index--;
            }
            if (index > 0 && prepared[index - 1].Source == state.Source)
                throw new ArgumentException("Duplicate stat source.", nameof(sources));
            prepared[index] = new(state.Source, normalized[..state.Values.Length].ToArray());
        }
        var effective = Resolve(BaseStats, InstalledShipConfiguration, _effectsEnabled, prepared, equipment: _weaponEquipment);
        WeaponRevision++;
        ClearConfirmedEffects();
        Array.Clear(_sources);
        prepared.CopyTo(_sources, 0);
        _count = prepared.Length;
        ResolvedShipStats = effective;
    }

    public StatBreakdown Explain(ShipStat stat)
    {
        ValidateStat(stat);
        var sources = DisplaySources;
        var count = 0;
        foreach (var source in sources)
            foreach (var modifier in source.Modifiers)
                if (modifier.Stat == stat) count++;
        var entries = new StatBreakdownEntry[count];
        var available = IsAvailable(BaseStats, InstalledShipConfiguration, stat);
        var index = 0;
        foreach (var source in sources)
        {
            foreach (var modifier in source.Modifiers)
                if (modifier.Stat == stat)
                    entries[index++] = new(source.Source, modifier.Operation, modifier.Value,
                        available && (_effectsEnabled || source.Source.Kind != StatContributionKind.Effect));
        }
        var equipmentCount = 0;
        for (var i = 0; i < _equipmentContributions.Length; i++)
            if (_equipmentContributions[i].Stat == stat) equipmentCount++;
        var equipment = new EquipmentStatContribution[equipmentCount];
        var equipmentIndex = 0;
        for (var i = 0; i < _equipmentContributions.Length; i++)
            if (_equipmentContributions[i].Stat == stat) equipment[equipmentIndex++] = _equipmentContributions[i];
        return new(stat, GetValue(BaseStats, stat),
            stat == ShipStat.ShieldCapacity ? BaseStats.ShieldFlatModifier : 0,
            available, Array.AsReadOnly(entries), GetValue(ResolvedShipStats, stat)) { EquipmentContributions = Array.AsReadOnly(equipment) };
    }

    internal void Confirm(ResolvedShipStats stats, InstalledShipConfiguration configuration)
    {
        if (!configuration.Allows(stats) || stats.ShieldFlatModifier != 0) throw new ArgumentException("Invalid effective stats.");
        Clear();
        _effectsEnabled = true;
        _equipmentContributions = Array.Empty<EquipmentStatContribution>();
        BaseStats = ResolvedShipStats = stats;
        InstalledShipConfiguration = configuration;
    }

    internal static void SortCompiledModifiers(StatModifier[] modifiers) => Array.Sort(modifiers, Compare);

    internal void ConfirmEffect(long identity, StatModifier[] modifiers)
    {
        if (modifiers.Length == 0) return;
        _confirmedEffects ??= new SourceEntry[MaximumContributions];
        var index = _confirmedCount++;
        while (index > 0 && _confirmedEffects[index - 1].Source.Identity > identity)
        {
            _confirmedEffects[index] = _confirmedEffects[index - 1];
            index--;
        }
        _confirmedEffects[index] = new(new(StatContributionKind.Effect, identity), modifiers);
        if (ContainsWeaponModifiers(modifiers)) WeaponRevision++;
    }

    internal void Clear()
    {
        if (HasWeaponModifiers()) WeaponRevision++;
        Array.Clear(_sources, 0, _count);
        _count = 0;
        ClearConfirmedEffects();
    }

    private void ClearConfirmedEffects()
    {
        if (_confirmedCount == 0) return;
        Array.Clear(_confirmedEffects!, 0, _confirmedCount);
        _confirmedCount = 0;
    }

    internal void Restore(StatsController prepared)
    {
        WeaponRevision++;
        ClearConfirmedEffects();
        Array.Copy(prepared._sources, _sources, _sources.Length);
        _count = prepared._count;
        _weaponEquipment = prepared._weaponEquipment;
        _effectsEnabled = prepared._effectsEnabled;
        BaseStats = prepared.BaseStats;
        InstalledShipConfiguration = prepared.InstalledShipConfiguration;
        ResolvedShipStats = prepared.ResolvedShipStats;
    }

    public double ResolveWeaponValue(ShipStat stat, double baseline)
    {
        if (!IsWeaponStat(stat)) throw new ArgumentOutOfRangeException(nameof(stat));
        return ResolveWeaponValue(stat, baseline, DisplaySources, _effectsEnabled);
    }

    private static bool IsWeaponStat(ShipStat stat) => stat is ShipStat.WeaponDamage or ShipStat.WeaponAttackSpeed
        or ShipStat.WeaponReloadDuration or ShipStat.WeaponArmorPenetration or ShipStat.WeaponShieldDamage or ShipStat.MiningEfficiency;

    private static double ResolveWeaponValue(ShipStat stat, double baseline, ReadOnlySpan<SourceEntry> sources,
        bool effectsEnabled, StatContributionSource? replacement = null, ReadOnlySpan<StatModifier> modifiers = default)
    {
        var flat = 0d;
        var increased = 0d;
        var more = 1d;
        var applied = !replacement.HasValue;
        foreach (var source in sources)
        {
            if (!applied && Compare(replacement!.Value, source.Source) <= 0)
            {
                if (effectsEnabled || replacement.Value.Kind != StatContributionKind.Effect)
                    AccumulateWeapon(stat, modifiers, ref flat, ref increased, ref more);
                applied = true;
            }
            if (source.Source == replacement || !effectsEnabled && source.Source.Kind == StatContributionKind.Effect) continue;
            AccumulateWeapon(stat, source.Modifiers, ref flat, ref increased, ref more);
        }
        if (!applied && (effectsEnabled || replacement!.Value.Kind != StatContributionKind.Effect))
            AccumulateWeapon(stat, modifiers, ref flat, ref increased, ref more);
        var value = stat is ShipStat.WeaponArmorPenetration or ShipStat.WeaponShieldDamage
            ? baseline + flat
            : StatValueCalculator.Calculate(baseline, flat, increased) * more;
        if (!double.IsFinite(value)) throw new InvalidOperationException("Weapon stat calculation overflow.");
        return stat == ShipStat.WeaponArmorPenetration ? Math.Min(100, value) : value;
    }

    private static void AccumulateWeapon(ShipStat stat, ReadOnlySpan<StatModifier> modifiers,
        ref double flat, ref double increased, ref double more)
    {
        foreach (var modifier in modifiers)
        {
            if (modifier.Stat != stat) continue;
            switch (modifier.Operation)
            {
                case StatModifierOperation.Flat: flat += modifier.Value; break;
                case StatModifierOperation.Increased: increased += modifier.Value; break;
                case StatModifierOperation.More: more *= 1 + modifier.Value; break;
            }
        }
    }

    internal void ValidateWeaponEquipment(IReadOnlyList<ItemEntity?> equipment) =>
        ValidateWeapons(equipment, _sources.AsSpan(0, _count), _effectsEnabled);

    internal void SetWeaponEquipment(IReadOnlyList<ItemEntity?>? equipment)
    {
        ValidateWeapons(equipment, _sources.AsSpan(0, _count), _effectsEnabled);
        _weaponEquipment = equipment;
    }

    private static void ValidateWeapons(IReadOnlyList<ItemEntity?>? equipment, ReadOnlySpan<SourceEntry> sources,
        bool effectsEnabled, StatContributionSource? replacement = null, ReadOnlySpan<StatModifier> modifiers = default)
    {
        if (equipment == null) return;
        for (var i = 0; i < equipment.Count; i++)
        {
            if (equipment[i]?.ItemDefinition is not WeaponItemDefinition weapon) continue;
            var damage = ResolveWeaponValue(ShipStat.WeaponDamage, weapon.Damage, sources, effectsEnabled, replacement, modifiers);
            var rate = ResolveWeaponValue(ShipStat.WeaponAttackSpeed, weapon.AttackSpeed, sources, effectsEnabled, replacement, modifiers);
            var reload = weapon.Supply is AmmunitionSupplyDefinition ammo
                ? ResolveWeaponValue(ShipStat.WeaponReloadDuration, ammo.ReloadDurationMs, sources, effectsEnabled, replacement, modifiers) : 0;
            var shieldBonus = ResolveWeaponValue(ShipStat.WeaponShieldDamage, 0, sources, effectsEnabled, replacement, modifiers);
            var penetration = weapon.AllowArmorPenetrationModifiers
                ? ResolveWeaponValue(ShipStat.WeaponArmorPenetration, weapon.ArmorPenetrationPercent,
                    sources, effectsEnabled, replacement, modifiers)
                : weapon.ArmorPenetrationPercent;
            WeaponValueResolver.Resolve(weapon, damage, rate, reload, shieldBonus, penetration);
        }
    }

    private bool HasWeaponModifiers()
    {
        foreach (var source in DisplaySources)
            if (ContainsWeaponModifiers(source.Modifiers)) return true;
        return false;
    }

    private static bool ContainsWeaponModifiers(ReadOnlySpan<StatModifier> modifiers)
    {
        foreach (var modifier in modifiers)
            if (IsWeaponStat(modifier.Stat)) return true;
        return false;
    }

    private int FindSource(StatContributionSource source)
    {
        var index = 0;
        while (index < _count && Compare(_sources[index].Source, source) < 0) index++;
        return index;
    }

    private void ValidateCapacity(StatContributionSource source, int modifierCount)
    {
        var index = FindSource(source);
        if (modifierCount != 0 && _count == MaximumContributions &&
            (index == _count || _sources[index].Source != source))
            throw new InvalidOperationException("Stat source limit reached.");
    }

    private static void ValidateSource(StatContributionSource source)
    {
        if (source.Identity <= 0 || !Enum.IsDefined(source.Kind)) throw new ArgumentOutOfRangeException(nameof(source));
    }

    private static void ValidateStat(ShipStat stat)
    {
        if ((uint)stat >= StatCount) throw new ArgumentOutOfRangeException(nameof(stat));
    }

    private static void Normalize(ReadOnlySpan<StatModifier> modifiers, Span<StatModifier> destination)
    {
        if (modifiers.Length > MaximumModifiersPerSource) throw new ArgumentException("Modifier limit exceeded.", nameof(modifiers));
        for (var i = 0; i < modifiers.Length; i++)
        {
            var modifier = modifiers[i];
            ValidateStat(modifier.Stat);
            if (!Enum.IsDefined(modifier.Operation) || !double.IsFinite(modifier.Value) ||
                modifier.Stat is ShipStat.WeaponArmorPenetration or ShipStat.WeaponShieldDamage && modifier.Operation != StatModifierOperation.Flat ||
                modifier.Operation == StatModifierOperation.More && modifier.Value < -1)
                throw new ArgumentOutOfRangeException(nameof(modifiers));
            var index = i;
            while (index > 0 && Compare(destination[index - 1], modifier) > 0)
            {
                destination[index] = destination[index - 1];
                index--;
            }
            destination[index] = modifier;
        }
    }

    private static int Compare(StatContributionSource left, StatContributionSource right)
    {
        var kind = ((int)left.Kind).CompareTo((int)right.Kind);
        return kind != 0 ? kind : left.Identity.CompareTo(right.Identity);
    }

    private static int Compare(StatModifier left, StatModifier right)
    {
        var stat = ((int)left.Stat).CompareTo((int)right.Stat);
        if (stat != 0) return stat;
        var operation = ((int)left.Operation).CompareTo((int)right.Operation);
        return operation != 0 ? operation : left.Value.CompareTo(right.Value);
    }

    private static ResolvedShipStats Resolve(ResolvedShipStats inputs, InstalledShipConfiguration configuration, bool effectsEnabled,
        ReadOnlySpan<SourceEntry> sources, StatContributionSource? replacement = null,
        ReadOnlySpan<StatModifier> modifiers = default, IReadOnlyList<ItemEntity?>? equipment = null)
    {
        if (!configuration.Allows(inputs)) throw new ArgumentException("Invalid base stats.");
        Span<double> flat = stackalloc double[StatCount];
        Span<double> increased = stackalloc double[StatCount];
        Span<double> more = stackalloc double[StatCount];
        flat.Clear();
        increased.Clear();
        more.Fill(1);
        flat[(int)ShipStat.ShieldCapacity] = inputs.ShieldFlatModifier;
        var applied = !replacement.HasValue;
        foreach (var source in sources)
        {
            if (!applied && Compare(replacement!.Value, source.Source) <= 0)
            {
                Accumulate(replacement.Value, modifiers, effectsEnabled, flat, increased, more);
                applied = true;
            }
            if (replacement == source.Source) continue;
            Accumulate(source.Source, source.Modifiers, effectsEnabled, flat, increased, more);
        }
        if (!applied) Accumulate(replacement!.Value, modifiers, effectsEnabled, flat, increased, more);
        Span<double> values = stackalloc double[StatCount];
        for (var i = 0; i < StatCount; i++)
        {
            var stat = (ShipStat)i;
            // Flat bonuses precede summed increases, followed by independent multipliers.
            var value = (GetValue(inputs, stat) + flat[i]) * (1 + increased[i]) * more[i];
            if (!double.IsFinite(flat[i]) || !double.IsFinite(increased[i]) || !double.IsFinite(more[i]) || !double.IsFinite(value))
                throw new InvalidOperationException("Stat calculation overflow.");
            values[i] = IsAvailable(inputs, configuration, stat) ? Math.Max(0, value) : 0;
        }
        var result = inputs with
        {
            Speed = (float)values[(int)ShipStat.Speed],
            AfterBurnerSpeed = (float)values[(int)ShipStat.AfterBurnerSpeed],
            RotationSpeed = (float)values[(int)ShipStat.RotationSpeed],
            Acceleration = (float)values[(int)ShipStat.Acceleration],
            AfterBurnerAcceleration = (float)values[(int)ShipStat.AfterBurnerAcceleration],
            Mass = values[(int)ShipStat.Mass], Armor = values[(int)ShipStat.Armor],
            ShieldCapacity = values[(int)ShipStat.ShieldCapacity], ShieldFlatModifier = 0,
            ShieldRegenerationPerSecond = values[(int)ShipStat.ShieldRegenerationPerSecond],
            ShieldRecoveryPerSecond = values[(int)ShipStat.ShieldRecoveryPerSecond],
            EnergyPerShieldPoint = values[(int)ShipStat.EnergyPerShieldPoint], DownTime = values[(int)ShipStat.DownTime],
            EnergyProduction = values[(int)ShipStat.EnergyProduction],
            EnergyConsumption = values[(int)ShipStat.EnergyConsumption],
            EnergyStorage = values[(int)ShipStat.EnergyStorage],
            AfterBurnerEnergyConsumption = values[(int)ShipStat.AfterBurnerEnergyConsumption],
            HealthCapacity = values[(int)ShipStat.HealthCapacity]
        };
        if (!configuration.Allows(result) || inputs.HealthCapacity > 0 && result.HealthCapacity == 0)
            throw new InvalidOperationException("Modifiers resolve to invalid stats.");
        ValidateWeapons(equipment, sources, effectsEnabled, replacement, modifiers);
        return result;
    }

    private static void Accumulate(StatContributionSource source, ReadOnlySpan<StatModifier> modifiers, bool effectsEnabled,
        Span<double> flat, Span<double> increased, Span<double> more)
    {
        if (!effectsEnabled && source.Kind == StatContributionKind.Effect) return;
        foreach (var modifier in modifiers)
        {
            var index = (int)modifier.Stat;
            switch (modifier.Operation)
            {
                case StatModifierOperation.Flat: flat[index] += modifier.Value; break;
                case StatModifierOperation.Increased: increased[index] += modifier.Value; break;
                case StatModifierOperation.More: more[index] *= 1 + modifier.Value; break;
            }
        }
    }

    internal static bool IsAvailable(ResolvedShipStats stats, InstalledShipConfiguration configuration, ShipStat stat) => stat switch
    {
        ShipStat.Speed or ShipStat.AfterBurnerSpeed or ShipStat.RotationSpeed or ShipStat.Acceleration or
            ShipStat.AfterBurnerAcceleration or ShipStat.AfterBurnerEnergyConsumption => configuration.HasEngine,
        ShipStat.Armor => configuration.HasHull,
        ShipStat.ShieldCapacity or ShipStat.ShieldRegenerationPerSecond or ShipStat.ShieldRecoveryPerSecond or
            ShipStat.EnergyPerShieldPoint or ShipStat.DownTime => configuration.HasShieldGenerator,
        ShipStat.EnergyProduction => configuration.HasReactor,
        ShipStat.EnergyStorage => configuration.HasBattery,
        ShipStat.HealthCapacity => stats.HealthCapacity > 0,
        _ => true
    };

    internal static double GetValue(ResolvedShipStats stats, ShipStat stat) => stat switch
    {
        ShipStat.Speed => stats.Speed, ShipStat.AfterBurnerSpeed => stats.AfterBurnerSpeed,
        ShipStat.RotationSpeed => stats.RotationSpeed, ShipStat.Acceleration => stats.Acceleration,
        ShipStat.AfterBurnerAcceleration => stats.AfterBurnerAcceleration, ShipStat.Mass => stats.Mass,
        ShipStat.Armor => stats.Armor, ShipStat.ShieldCapacity => stats.ShieldCapacity,
        ShipStat.ShieldRegenerationPerSecond => stats.ShieldRegenerationPerSecond,
        ShipStat.ShieldRecoveryPerSecond => stats.ShieldRecoveryPerSecond,
        ShipStat.EnergyPerShieldPoint => stats.EnergyPerShieldPoint, ShipStat.DownTime => stats.DownTime,
        ShipStat.EnergyProduction => stats.EnergyProduction, ShipStat.EnergyConsumption => stats.EnergyConsumption,
        ShipStat.EnergyStorage => stats.EnergyStorage, ShipStat.AfterBurnerEnergyConsumption => stats.AfterBurnerEnergyConsumption,
        ShipStat.HealthCapacity => stats.HealthCapacity,
        _ when IsWeaponStat(stat) => 0,
        _ => throw new ArgumentOutOfRangeException(nameof(stat))
    };
}
