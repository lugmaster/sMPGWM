using System;
using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.GameplayDataSystem;

namespace sMPGWM.Scripts.LoadoutSystem;

internal static class LoadoutCatalogueLoader
{
    internal static readonly CatalogueSource LoadoutSource = new("loadouts.yml", "loadouts.schema.yml", "Loadouts",
        UserDirectory: "loadouts/", DefaultDirectory: "loadouts/");
    internal static readonly CatalogueSource InventorySource = new("starting_inventories.yml", "starting_inventories.schema.yml", "StartingInventories",
        UserDirectory: "loadouts/", DefaultDirectory: "loadouts/");

    internal static DefinitionSet<LoadoutDefinition> LoadLoadouts(Func<CatalogueSource, JObject> read) =>
        new(CatalogueParser.Load(new Catalogue<LoadoutDefinition>(LoadoutSource, ParseLoadout), read), LoadoutSource);

    internal static DefinitionSet<StartingInventoryDefinition> LoadInventories(Func<CatalogueSource, JObject> read) =>
        new(CatalogueParser.Load(new Catalogue<StartingInventoryDefinition>(InventorySource, ParseInventory), read), InventorySource);

    private static LoadoutDefinition ParseLoadout(JToken row)
    {
        var rows = (JArray)row["Equipment"]!;
        var equipment = new LoadoutEquipmentEntry[rows.Count];
        for (var i = 0; i < rows.Count; i++) equipment[i] = new((string)rows[i]["Slot"]!, (string)rows[i]["ItemId"]!);
        rows = (JArray)row["SelectedAbilities"]!;
        var abilities = new AbilitySelectionEntry[rows.Count];
        for (var i = 0; i < rows.Count; i++) abilities[i] = new((string)rows[i]["AbilityId"]!,
            Enum.Parse<AbilitySourceKind>((string)rows[i]["Kind"]!), (string)rows[i]["Key"]!);
        return new((string)row["Id"]!, (string)row["DisplayName"]!, equipment,
            Strings((JArray)row["PrimaryWeapons"]!), Strings((JArray)row["SecondaryWeapons"]!), abilities)
            {
                StartingCurrency = (long)row["StartingCurrency"]!,
                Description = (string)row["Description"]!, StartingInventoryId = (string)row["StartingInventoryId"]!,
                PrimaryTools = row["PrimaryTools"] is JArray primaryTools ? Array.AsReadOnly(Strings(primaryTools)) : Array.Empty<string>(),
                SecondaryTools = row["SecondaryTools"] is JArray secondaryTools ? Array.AsReadOnly(Strings(secondaryTools)) : Array.Empty<string>()
            };
    }

    private static StartingInventoryDefinition ParseInventory(JToken row)
    {
        var rows = (JArray)row["Items"]!;
        var items = new StartingInventoryEntry[rows.Count];
        for (var i = 0; i < rows.Count; i++)
            items[i] = new((string)rows[i]["ItemId"]!, (long)rows[i]["Quantity"]!, (string?)rows[i]["QualityId"]);
        return new((string)row["Id"]!, (string)row["DisplayName"]!, items) { Description = (string)row["Description"]! };
    }

    private static string[] Strings(JArray rows)
    {
        var result = new string[rows.Count];
        for (var i = 0; i < result.Length; i++) result[i] = (string)rows[i]!;
        return result;
    }
}
