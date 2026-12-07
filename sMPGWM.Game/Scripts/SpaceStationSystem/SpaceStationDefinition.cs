using System;
using System.Collections.Generic;
using Godot;
using sMPGWM.Scripts.CraftingSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.UtilitySystem.UiComponents;

namespace sMPGWM.Scripts.SpaceStationSystem;

public sealed record SpaceStationDefinition : GameplayDefinition
{
    public sMPGWM.Scripts.VfxSystem.ExplosionDefinition? Explosion { get; init; }
    public string TexturePath { get; }
    public IReadOnlyList<Vector2> HubPoints { get; }
    public double Mass { get; }
    public double Health { get; }
    public double HealthRegeneration { get; }
    public double ShieldCapacity { get; }
    public double RechargeTime { get; }
    public double DownTime { get; }
    public IReadOnlyList<string> CraftingRecipeIds { get; }
    public IReadOnlyList<int> CraftingRecipeIndices { get; private set; } = Array.Empty<int>();
    public CraftingDependencies CraftingDependencies { get; private set; } = CraftingDependencies.Empty;
    private int[] _sortedRecipeIndices = [];

    public bool AllowsCraftingRecipe(int index) => Array.BinarySearch(_sortedRecipeIndices, index) >= 0;

    internal void PrepareCraftingRecipes(IReadOnlyDictionary<string, int> indices, IReadOnlyList<CraftingRecipeDefinition> recipes)
    {
        var ordered = new int[CraftingRecipeIds.Count];
        for (var index = 0; index < ordered.Length; index++)
            if (!indices.TryGetValue(CraftingRecipeIds[index], out ordered[index]))
                throw new ArgumentException($"Station '{Id}' CraftingRecipeIds references unknown recipe '{CraftingRecipeIds[index]}'.");
        CraftingRecipeIndices = Array.AsReadOnly(ordered);
        _sortedRecipeIndices = (int[])ordered.Clone();
        Array.Sort(_sortedRecipeIndices);
        CraftingDependencies = new CraftingDependencies(recipes, ordered);
    }

    internal SpaceStationDefinition(string id, string name, string description, IconDefinition icon,
        string texturePath, Vector2[] hubs, double mass, double health, double regeneration,
        double shield, double rechargeTime, double downTime, string[] craftingRecipeIds) : base(id, name, description, icon)
    {
        TexturePath = texturePath;
        HubPoints = Array.AsReadOnly((Vector2[])hubs.Clone());
        Mass = mass;
        Health = health;
        HealthRegeneration = regeneration;
        ShieldCapacity = shield;
        RechargeTime = rechargeTime;
        DownTime = downTime;
        CraftingRecipeIds = Array.AsReadOnly((string[])craftingRecipeIds.Clone());
    }
}
