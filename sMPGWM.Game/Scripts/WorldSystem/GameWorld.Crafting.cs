using sMPGWM.Scripts.CraftingSystem;

namespace sMPGWM.Scripts.WorldSystem;

public partial class GameWorld
{
    private CraftingService? _crafting;
    public CraftingService Crafting => _crafting ??= new(ItemStore);

    internal void StepCrafting(long tick)
    {
        if (AuthoritativeItems) _crafting?.Advance(tick);
    }

    private void ClearCrafting()
    {
        _crafting?.Clear();
        _crafting = null;
    }
}
