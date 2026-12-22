using Godot;
using sMPGWM.Scripts.WeaponSystem;

namespace sMPGWM.Scripts.SpaceStationSystem;

public sealed class SpaceStationInstance
{
    public long Id { get; }
    public int DefinitionIndex { get; }
    public int PlanetId { get; }
    public Vector2 Position { get; }
    public SpaceStationDefinition Definition => Runtime.Definition;
    public SpaceStationRuntime Runtime { get; }
    internal MountedTurrets? Turrets { get; }
    public bool Active { get; internal set; }
    public long Revision { get; internal set; } = 1;

    public Vector2 GetHubPosition(int index) => Position + Definition.Presentation.HubPoints[index];

    public SpaceStationInstance(long id, int definitionIndex, int planetId, Vector2 position,
        SpaceStationDefinition definition, double simulationTime)
    {
        if (id <= 0 || id == long.MaxValue || definitionIndex < 0 || planetId < 0 || !position.IsFinite())
            throw new System.ArgumentException("Invalid station identity or position.");
        Id = id;
        DefinitionIndex = definitionIndex;
        PlanetId = planetId;
        Position = position;
        Runtime = new SpaceStationRuntime(definition, simulationTime);
        if (definition.Turrets.Count > 0) Turrets = new(TurretLoadout.FromItems(definition.Turrets), definition.Presentation.TurretPoints);
    }
}
