using sMPGWM.Scripts.GameplayDataSystem;

namespace sMPGWM.Scripts.ShipSystem;

public sealed record ShipDefinition : GameplayDefinition
{
    public bool Mechanical { get; init; }
    public string Name { get; }
    public EnemyDefinition? Enemy { get; init; }
    public ShipPresentationDefinition Presentation { get; }
    public ShipStatModifiersDefinition StatModifiers { get; }
    public double Mass { get; }
    public double Health { get; }

    internal ShipDefinition(string name, string description, ShipPresentationDefinition presentation,
        ShipStatModifiersDefinition statModifiers, double mass, double health)
        : base(name, name, description, null)
    {
        Name = name;
        Presentation = presentation;
        StatModifiers = statModifiers;
        Mass = mass;
        Health = health;
    }
}
