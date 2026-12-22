using System;
using System.Collections.Generic;
using Godot;
using sMPGWM.Scripts.EconomySystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.UtilitySystem.UiComponents;

namespace sMPGWM.Scripts.UiSystem.Items;

internal sealed class TradingItemVisuals
{
    private readonly Dictionary<string, int> _indices = new(StringComparer.Ordinal);
    private readonly Dictionary<int, int> _offers = new();
    private readonly Dictionary<int, string> _prices = new();
    private DefinitionSet<ItemDefinition>? _definitions;
    private TradingPolicyDefinition? _policy;
    private IReadOnlyList<int>? _catalogue;

    internal bool Refresh(TraderView? trader)
    {
        var definitions = GameplayDefinitions.Current.Items;
        var policy = GameplayDefinitions.Current.TradingPolicy;
        var catalogue = trader?.Definitions;
        if (ReferenceEquals(definitions, _definitions) && policy == _policy && SameCatalogue(catalogue)) return false;
        if (!ReferenceEquals(definitions, _definitions))
        {
            _indices.Clear();
            for (var index = 0; index < definitions.All.Count; index++) _indices.Add(definitions.All[index].Id, index);
            _definitions = definitions;
        }
        _policy = policy;
        _catalogue = catalogue;
        _offers.Clear();
        _prices.Clear();
        if (catalogue != null)
            for (var index = 0; index < catalogue.Count; index++)
            {
                var definition = catalogue[index];
                _offers.Add(definition, index);
                if (definitions.All[definition] is ResourceItemDefinition resource)
                    _prices.Add(definition, $"\nBuy: {ResourcePricing.PurchaseUnitPrice(resource, policy)} credits each" +
                        $"\nSell: {ResourcePricing.SaleUnitPrice(resource, policy)} credits each");
            }
        return true;
    }

    private bool SameCatalogue(IReadOnlyList<int>? catalogue)
    {
        if (ReferenceEquals(_catalogue, catalogue)) return true;
        if (_catalogue == null || catalogue == null || _catalogue.Count != catalogue.Count) return false;
        for (var index = 0; index < catalogue.Count; index++)
            if (_catalogue[index] != catalogue[index]) return false;
        return true;
    }

    internal int DefinitionIndex(string id) => _indices.GetValueOrDefault(id, -1);
    internal int OfferIndex(int definition) => _offers.GetValueOrDefault(definition, -1);

    internal void Apply(ClickableIcon icon, ItemEntity? item, bool vendor)
    {
        icon.DisplayModulate = Colors.White;
        icon.Modulate = Colors.White;
        if (item == null)
        {
            icon.SetDisplay(null, new IconDisplayData());
            return;
        }
        var display = ItemDisplayFormatter.Create(item);
        var suffix = _prices.TryGetValue(DefinitionIndex(item.DefinitionId), out var prices)
            ? prices + (vendor ? "\nDrop in cargo or Ctrl+left-click to buy this stack." : "\nDrop in trader inventory or Ctrl+left-click to sell this stack.")
            : "\nThis trader does not buy this item.";
        icon.SetDisplay(ItemIconResolver.Item(item.ItemDefinition), display with { Tooltip = display.Tooltip + suffix },
            ItemCellAppearance.For(item));
    }
}
