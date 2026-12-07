namespace sMPGWM.Scripts.NetworkSystem;

public readonly record struct CraftingQueueEntry(int RecipeIndex, int RequestedRecipeIndex, int Remaining);
