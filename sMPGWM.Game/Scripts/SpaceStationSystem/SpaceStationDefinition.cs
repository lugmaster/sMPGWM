using System;
using System.Collections.Generic;
using sMPGWM.Scripts.CraftingSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.UtilitySystem.UiComponents;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Scripts.SpaceStationSystem;

public sealed record SpaceStationDefinition : GameplayDefinition
{
    public SpaceStationPresentationDefinition Presentation { get; }
    public double Mass { get; }
    public double Health { get; }
    public double HealthRegeneration { get; }
    public double ShieldCapacity { get; }
    public double ShieldRegenerationPerSecond { get; internal init; }
    public double ShieldRecoveryPerSecond { get; internal init; }
    public double EnergyPerShieldPoint { get; internal init; }
    public double DownTime { get; }
    public double EnergyRegenerationPerSecond { get; internal init; }
    public double EnergyStorage { get; internal init; }
    public SpawningDefinition? SpawningDefinition { get; internal init; }
    public IReadOnlyList<WeaponItemDefinition> Turrets { get; internal init; } = Array.Empty<WeaponItemDefinition>();
    public bool HasHubs => Presentation.HubPoints.Count != 0;
    public int FactionId { get; internal init; }
    public int ToleratedHits { get; internal init; }
    public double HitResetTime { get; internal init; }
    public int LandingFine { get; internal init; }
    public IReadOnlyList<string> CraftingRecipeIds { get; }
    public IReadOnlyList<string> UpgradeEquipmentCategoryIds { get; internal init; } = Array.Empty<string>();
    private readonly HashSet<string> _upgradeItemCategories = new(StringComparer.Ordinal);
    public IReadOnlyList<int> CraftingRecipeIndices { get; private set; } = Array.Empty<int>();
    public CraftingDependencies CraftingDependencies { get; private set; } = CraftingDependencies.Empty;
    private int[] _sortedRecipeIndices = [];

    public bool AllowsCraftingRecipe(int index) => Array.BinarySearch(_sortedRecipeIndices, index) >= 0;
    public bool AllowsUpgrade(ItemDefinition definition) => _upgradeItemCategories.Contains(definition.CategoryId);

    internal void PrepareUpgrades(GameplayCatalogues data)
    {
        foreach (var id in UpgradeEquipmentCategoryIds)
        {
            if (!data.EquipmentCategories.TryGetById(id, out _))
                throw new ArgumentException($"Station '{Id}' references unknown UpgradeEquipmentCategoryIds entry '{id}'.");
            foreach (var category in data.ItemCategories.All)
                if (category.EquipmentCategoryId == id) _upgradeItemCategories.Add(category.Id);
        }
    }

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
        SpaceStationPresentationDefinition presentation, double mass, double health, double regeneration,
        double shield, double shieldRegenerationPerSecond, double shieldRecoveryPerSecond, double energyPerShieldPoint,
        double downTime, string[] craftingRecipeIds) : base(id, name, description, icon)
    {
        Presentation = presentation;
        Mass = mass;
        Health = health;
        HealthRegeneration = regeneration;
        ShieldCapacity = shield;
        ShieldRegenerationPerSecond = shieldRegenerationPerSecond;
        ShieldRecoveryPerSecond = shieldRecoveryPerSecond;
        EnergyPerShieldPoint = energyPerShieldPoint;
        DownTime = downTime;
        CraftingRecipeIds = Array.AsReadOnly((string[])craftingRecipeIds.Clone());
    }
}
