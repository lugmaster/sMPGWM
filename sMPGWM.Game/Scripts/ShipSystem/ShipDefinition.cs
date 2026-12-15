using sMPGWM.Scripts.GameplayDataSystem;
using System;
using System.Collections.Generic;
using Godot;

namespace sMPGWM.Scripts.ShipSystem;

public sealed record ShipDefinition : GameplayDefinition
{
    public string Name { get; }
    public EnemyDefinition? Enemy { get; init; }
    public sMPGWM.Scripts.VfxSystem.ExplosionDefinition? Explosion { get; init; }
    public string TexturePath { get; }
    public string ColliderType { get; init; } = "provided";
    public IReadOnlyList<Vector2> ColliderPoints { get; private set; }

    internal void SetGeneratedCollider(Vector2[] points) =>
        ColliderPoints = Array.AsReadOnly((Vector2[])points.Clone());
    public IReadOnlyList<Vector2> WeaponFixturePoints { get; }
    public Vector2 ToolFixturePoint { get; init; } = new(15, 0);
    public ShipStatModifiersDefinition StatModifiers { get; }
    public double Mass { get; }
    public double Health { get; }

    internal ShipDefinition(string name, string description, string texturePath, Vector2[] points,
        Vector2[] weaponFixturePoints, ShipStatModifiersDefinition statModifiers, double mass, double health)
        : base(name, name, description, null)
    {
        Name = name;
        TexturePath = texturePath;
        ColliderPoints = Array.AsReadOnly((Vector2[])points.Clone());
        WeaponFixturePoints = Array.AsReadOnly((Vector2[])weaponFixturePoints.Clone());
        StatModifiers = statModifiers;
        Mass = mass;
        Health = health;
    }
}
