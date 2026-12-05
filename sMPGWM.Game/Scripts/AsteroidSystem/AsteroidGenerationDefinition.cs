namespace sMPGWM.Scripts.AsteroidSystem;
public sealed record AsteroidGenerationDefinition(
    AsteroidIntegerRange SystemFieldCount, double OpenSpaceFieldsPerSystem,
    double FieldSeparation, double WorldBorderMargin, double CelestialMargin,
    double SpawnClearance, double StationClearance, double DiscoveryDistance,
    double RegenerationSafetyMargin, int DistributionAttempts, int CandidatesPerInstance,
    int PlacementAttempts, double MinimumSpacing, double WarpFrequency, double WarpAmplitude,
    double NoiseFrequency, int NoiseOctaves, bool Ridged, double PowerExponent,
    double CoreRadius, int ArmCount, double ArmWidth, double ArmWinding, double OuterDensity, double NoiseFloor);
