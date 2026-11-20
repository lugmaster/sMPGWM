namespace sMPGWM.Scripts.SensorSystem;

public sealed record ScannerSummary(long Revision, ScannerWeaponSummary[] Weapons, string[] AbilityDefinitionIds);
