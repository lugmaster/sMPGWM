namespace sMPGWM.Scripts.AsteroidSystem;
public sealed record AsteroidGenerationDefinition(
    AsteroidIntegerRange SystemFieldCount, double OpenSpaceFieldsPerSystem,
    double FieldSeparation, double WorldBorderMargin, double CelestialMargin,
    double SpawnClearance, double StationClearance, double DiscoveryDistance,
    double RegenerationSafetyMargin, int DistributionAttempts, int CandidatesPerInstance,
    int PlacementAttempts, double MinimumSpacing, double WarpFrequency, double WarpAmplitude,
    double NoiseFrequency, int NoiseOctaves, bool Ridged, double PowerExponent,
    double CoreRadius, int ArmCount, double ArmWidth, double ArmWinding, double OuterDensity, double NoiseFloor, double FewFrequency = 0.5, double NormalFrequency = 1, double ManyFrequency = 2,
    double LayerShift = 0.04, double LayerRotation = 0.2, int Layers = 2);
