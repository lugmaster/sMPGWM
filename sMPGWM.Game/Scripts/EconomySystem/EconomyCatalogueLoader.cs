using System;
using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.GameplayDataSystem;

namespace sMPGWM.Scripts.EconomySystem;

internal static class EconomyCatalogueLoader
{
    internal static readonly CatalogueSource StationLoadoutSource = new("station_loadout.yml", "station_loadout.schema.yml",
        "StationLoadouts", UserDirectory: "loadouts/", DefaultDirectory: "loadouts/");
    internal static readonly CatalogueSource TradingPolicySource = new("trading_policy.yml", "trading_policy.schema.yml", "");

    internal static DefinitionSet<StationLoadoutDefinition> LoadStationLoadouts(Func<CatalogueSource, JObject> read)
    {
        var definitions = new DefinitionSet<StationLoadoutDefinition>(CatalogueParser.Load(
            new Catalogue<StationLoadoutDefinition>(StationLoadoutSource, row => new((string)row["Id"]!,
                (long)row["StockCapacityPerItem"]!, (long)row["ReplenishmentIntervalSeconds"]!, (long)row["StartingCurrency"]!)), read),
            StationLoadoutSource);
        return CatalogueParser.WithSource(StationLoadoutSource, () =>
        {
            foreach (var id in new[] { "basic", "advanced", "superior" })
                if (!definitions.TryGetById(id, out _)) throw new ArgumentException($"Missing required station loadout '{id}'.");
            return definitions;
        });
    }

    internal static TradingPolicyDefinition LoadTradingPolicy(Func<CatalogueSource, JObject> read) =>
        CatalogueParser.WithSource(TradingPolicySource, () =>
        {
            var document = read(TradingPolicySource);
            return new TradingPolicyDefinition((int)document["TraderSellBasisPoints"]!, (int)document["TraderBuyBasisPoints"]!);
        });
}
