using Godot;
namespace sMPGWM.Scripts.AsteroidSystem;
public sealed record AsteroidResidencyDemandEstimate(int TotalBodies, int MaximumRegionBodies,
    int ConservativeBodies, int GreedyBodies, Vector2I[] GreedyCenters, int CandidateRegions);
