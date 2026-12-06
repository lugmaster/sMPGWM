using System;
using System.Collections.Generic;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.SpaceStationSystem;
using sMPGWM.Scripts.UniverseSystem;

namespace sMPGWM.Scripts.EconomySystem;

public static class TraderPopulationService
{
    public static string LoadoutId(UniverseSystemSize size) => size switch
    {
        UniverseSystemSize.Small => "basic",
        UniverseSystemSize.Medium => "advanced",
        UniverseSystemSize.Large => "superior",
        _ => throw new ArgumentOutOfRangeException(nameof(size))
    };

    public static TraderState[] Populate(ItemStore store, UniverseManifest universe, IReadOnlyList<SpaceStationInstance> stations,
        GameplayCatalogues definitions, Func<long, CurrencyAccount> createAccount, long tick)
    {
        ArgumentNullException.ThrowIfNull(universe);
        ArgumentNullException.ThrowIfNull(createAccount);
        if (tick < 0) throw new ArgumentOutOfRangeException(nameof(tick));
        var catalogues = new Dictionary<int, int[]>();
        var result = new List<TraderState>();
        var stationIds = new HashSet<long>();
        for (var index = 0; index < stations.Count; index++)
        {
            var station = stations[index];
            if (!stationIds.Add(station.Id)) throw new ArgumentException("Duplicate station ID.");
            if (station.Definition.Id != "trading_station") continue;
            UniverseBody? planet = null;
            foreach (var body in universe.Bodies)
                if (body.Id == station.PlanetId) { planet = body; break; }
            if (planet == null || planet.Role != UniverseBodyRole.Planet)
                throw new ArgumentException("Trading station requires a planet in its universe.");
            UniverseSystemDefinition? system = null;
            foreach (var candidate in universe.Systems)
                if (candidate.Id == planet.SystemId) { system = candidate; break; }
            if (system == null) throw new ArgumentException("Station planet has an unknown system.");
            if (!catalogues.TryGetValue(system.Id, out var catalogue))
            {
                catalogue = BuildCatalogue(universe, system.Id, definitions.Items);
                catalogues.Add(system.Id, catalogue);
            }
            var loadout = definitions.StationLoadouts.GetById(LoadoutId(system.Size));
            var deadline = checked(tick + loadout.ReplenishmentIntervalTicks);
            result.Add(new TraderState(store, station.Id, loadout.Id, catalogue, loadout.RestockTargetPerItem,
                createAccount(loadout.StartingCurrency), loadout.ReplenishmentIntervalTicks, deadline, definitions.Items));
        }
        return result.ToArray();
    }

    public static int[] BuildCatalogue(UniverseManifest universe, int systemId, DefinitionSet<ItemDefinition> items)
    {
        var indices = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < items.All.Count; i++) indices.Add(items.All[i].Id, i);
        var included = new HashSet<int>();
        foreach (var body in universe.Bodies)
        {
            if (body.SystemId != systemId || body.Role is not (UniverseBodyRole.Planet or UniverseBodyRole.Moon)) continue;
            if (body.CelestialIndex < 0 || body.CelestialIndex >= universe.Celestials.Length)
                throw new ArgumentException("Unknown celestial definition.");
            var gameType = universe.Celestials[body.CelestialIndex].GameType;
            foreach (var resourceId in universe.Resources.GetResources(gameType))
            {
                if (!indices.TryGetValue(resourceId, out var index) || items.All[index] is not ResourceItemDefinition)
                    throw new ArgumentException("Unknown or non-resource catalogue item: " + resourceId);
                included.Add(index);
            }
        }
        var result = new int[included.Count];
        included.CopyTo(result);
        Array.Sort(result);
        return result;
    }
}
