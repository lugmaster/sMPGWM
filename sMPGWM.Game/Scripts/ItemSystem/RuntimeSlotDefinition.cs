namespace sMPGWM.Scripts.ItemSystem;

public sealed record RuntimeSlotDefinition(int Count, string CategoryId)
{
    internal const int Maximum = 3;

    internal bool Accepts(ItemDefinition item) =>
        item is PsionicRuntimeItemDefinition && item.CategoryId == CategoryId && item.Abilities.Length == 1;
}
