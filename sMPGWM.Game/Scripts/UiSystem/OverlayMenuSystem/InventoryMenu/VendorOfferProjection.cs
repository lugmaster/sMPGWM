using System;
using System.Collections.Generic;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.NetworkSystem;

namespace sMPGWM.Scripts.UiSystem.OverlayMenuSystem.InventoryMenu;

internal static class VendorOfferProjection
{
    internal static IReadOnlyList<VendorOfferBinding> Create(TraderView view, InventoryViewState state)
    {
        var definitions = GameplayDefinitions.Current.Items.All;
        var category = state.SelectedCategoryId;
        var search = state.SearchText.Trim();
        var matches = new List<VendorOfferBinding>(view.Definitions.Count);
        for (var index = 0; index < view.Definitions.Count; index++)
        {
            var definitionIndex = view.Definitions[index];
            if (InventoryFilter.Matches(definitions[definitionIndex], category, state.WeaponFilter, search))
                matches.Add(new VendorOfferBinding(definitionIndex, view.Stock[index], view.Revision));
        }
        var descending = state.SelectedSort == 1;
        matches.Sort((left, right) =>
        {
            var order = StringComparer.OrdinalIgnoreCase.Compare(definitions[left.DefinitionIndex].DisplayName,
                definitions[right.DefinitionIndex].DisplayName);
            if (order != 0) return descending ? -order : order;
            return left.DefinitionIndex.CompareTo(right.DefinitionIndex);
        });
        return matches;
    }
}
