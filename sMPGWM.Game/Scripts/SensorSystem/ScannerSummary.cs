using System;

namespace sMPGWM.Scripts.SensorSystem;

public sealed class ScannerSummary
{
    private readonly ScannerWeaponSummary[] _weapons;
    private readonly string[] _abilityDefinitionIds;

    public long Revision { get; }
    public ReadOnlySpan<ScannerWeaponSummary> Weapons => _weapons;
    public ReadOnlySpan<string> AbilityDefinitionIds => _abilityDefinitionIds;

    public ScannerSummary(long revision, ReadOnlySpan<ScannerWeaponSummary> weapons, ReadOnlySpan<string> abilityDefinitionIds)
        : this(revision, weapons.ToArray(), abilityDefinitionIds.ToArray()) { }

    private ScannerSummary(long revision, ScannerWeaponSummary[] weapons, string[] abilityDefinitionIds)
    {
        Revision = revision;
        _weapons = weapons;
        _abilityDefinitionIds = abilityDefinitionIds;
    }

    // Callers relinquish the arrays; only freshly built summary data may be transferred.
    internal static ScannerSummary TakeOwnership(long revision, ScannerWeaponSummary[] weapons, string[] abilityDefinitionIds)
        => new(revision, weapons, abilityDefinitionIds);
}
