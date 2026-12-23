using sMPGWM.Scripts.GameplayDataSystem;

namespace sMPGWM.Scripts.ItemSystem;

public sealed class ItemCategoryDefinitions : DefinitionSet<ItemCategoryDefinition>
{
    public string DefaultDropTexturePath { get; }

    internal ItemCategoryDefinitions(ItemCategoryDefinition[] categories, string defaultDropTexturePath)
        : base(categories, ItemCatalogueLoader.CategorySource)
    {
        DefaultDropTexturePath = defaultDropTexturePath;
    }
}
