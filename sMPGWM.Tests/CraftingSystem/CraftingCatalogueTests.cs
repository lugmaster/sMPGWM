using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.CraftingSystem;
using sMPGWM.Scripts.FileLoadingSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;

namespace sMPGWM.Tests.CraftingSystem;

public sealed class CraftingCatalogueTests
{
    [Test]
    public void RecipeAndOutputMustShareTheExactCategoryEvenWhenTheirKindsMatch()
    {
        var error = Assert.Catch<ArgumentException>(() => GameplayTestData.Load(edit: (file, document) =>
        {
            if (file == "item_category_definitions.yml")
            {
                var categories = (JArray)document["Categories"]!;
                var salvage = (JObject)GameplayTestData.Find(categories, "material").DeepClone();
                salvage["Id"] = "salvage";
                categories.Add(salvage);
            }
            if (file == CraftingCatalogueLoader.Source.FileName)
                GameplayTestData.Find((JArray)document[CraftingCatalogueLoader.Source.RootKey]!, "steel_recipe")["CategoryId"] = "salvage";
        }));
        Assert.That(error!.Message, Does.Contain("steel_recipe").And.Contain("salvage"));
    }

    [TestCase("light_hull", "aluminum_hull", "lithium_hull", "aluminum", "aluminum,lithium")]
    [TestCase("medium_hull", "steel_alloy_hull", "lithium_alloy_hull", "steel,aluminum", "titanium,lithium")]
    [TestCase("heavy_hull", "steel_hull", "titanium_hull", "steel", "steel,titanium")]
    public void ManufacturingOffersFiveHullTiersWithTheirBaseMaterials(string category, string first, string second,
        string firstMaterials, string secondMaterials)
    {
        var data = GameplayTestData.Load();
        Assert.That(data.ItemCategories.GetById(category).EquipmentCategoryId, Is.EqualTo("hull"));
        var tiers = new Dictionary<int, CraftingRecipeDefinition>();
        foreach (var index in data.SpaceStations.GetById("manufacturing_station").CraftingRecipeIndices)
        {
            var recipe = data.CraftingRecipes.All[index];
            if (recipe.CategoryId != category) continue;
            Assert.That(recipe.OutputDefinition, Is.TypeOf<HullItemDefinition>());
            tiers.Add(recipe.OutputDefinition.Tier!.Value, recipe);
        }
        Assert.That(tiers.Keys, Is.EquivalentTo(new[] { 1, 2, 3, 4, 5 }));
        AssertRecipe(tiers[1], first, firstMaterials);
        AssertRecipe(tiers[2], second, secondMaterials);
    }

    [TestCase("silicon_conductor", "copper,silicon")]
    [TestCase("gallium_nitride_conductor", "silicon,gallium,nitrogen")]
    [TestCase("nano_graphite_conductor", "graphene,prismalith,rare_earth_elements")]
    [TestCase("quantum_interference_field_generator", "nano_graphite_conductor,nyxorite,luxorite")]
    [TestCase("quantum_nano_graphite_conductor", "quantum_interference_field_generator")]
    public void ManufacturingCanCraftSemiconductors(string product, string materials)
    {
        var station = GameplayTestData.Load().SpaceStations.GetById("manufacturing_station");
        var dependencies = station.CraftingDependencies;
        var index = dependencies.GetRecipeIndex(product);
        Assert.That(index, Is.GreaterThanOrEqualTo(0));
        AssertRecipe(dependencies.GetRecipe(index), product, materials);
    }

    private static void AssertRecipe(CraftingRecipeDefinition recipe, string id, string materials)
    {
        Assert.That(recipe.Output.ItemId, Is.EqualTo(id));
        var inputs = new List<string>();
        foreach (var component in recipe.RequiredComponents) inputs.Add(component.ItemId);
        Assert.That(inputs, Is.EquivalentTo(materials.Split(',')), id);
    }

    [Test]
    public void StationRecipeIndicesPreserveAuthoredOrderAndResolveDisplayDefinitions()
    {
        var data = GameplayTestData.Load();
        foreach (var station in data.SpaceStations.All)
        {
            Assert.That(station.CraftingRecipeIndices.Count, Is.EqualTo(station.CraftingRecipeIds.Count));
            for (var index = 0; index < station.CraftingRecipeIndices.Count; index++)
            {
                var recipeIndex = station.CraftingRecipeIndices[index];
                var recipe = data.CraftingRecipes.All[recipeIndex];
                Assert.That(data.Items.TryGetById(recipe.Id, out _), Is.False, recipe.Id);
                Assert.That(recipe.Id, Is.EqualTo(station.CraftingRecipeIds[index]));
                Assert.That(station.AllowsCraftingRecipe(recipeIndex), Is.True);
                if (!recipe.IsMultiOutput)
                    Assert.That(station.CraftingDependencies.GetRecipeIndex(recipe.Output.ItemId), Is.EqualTo(recipeIndex));
                Assert.That(recipe.OutputDefinition, Is.SameAs(data.Items.GetById(recipe.Output.ItemId)));
                for (var output = 0; output < recipe.AdditionalOutputs.Count; output++)
                    Assert.That(recipe.AdditionalOutputDefinitions[output], Is.SameAs(data.Items.GetById(recipe.AdditionalOutputs[output].ItemId)));
                Assert.That(recipe.OutputCategory, Is.SameAs(data.ItemCategories.GetById(recipe.CategoryId)));
                for (var component = 0; component < recipe.RequiredComponents.Count; component++)
                    Assert.That(recipe.ComponentDefinitions[component], Is.SameAs(data.Items.GetById(recipe.RequiredComponents[component].ItemId)));
            }
            Assert.That(station.AllowsCraftingRecipe(-1), Is.False);
            Assert.That(station.AllowsCraftingRecipe(data.CraftingRecipes.All.Count), Is.False);
        }

        var steel = data.CraftingRecipes.GetById("steel_recipe");
        Assert.That(steel.Output.ItemId, Is.EqualTo("steel"));
        Assert.That(steel.RequiredComponents, Is.EqualTo(new[]
        {
            new CraftingComponentDefinition("iron_ore", 1),
            new CraftingComponentDefinition("graphite", 1)
        }));
        var vulcan = data.CraftingRecipes.GetById("vulcan_mk1_recipe");
        Assert.That(vulcan.Output.ItemId, Is.EqualTo("vulcan_mk1"));
        Assert.That(vulcan.CategoryId, Is.EqualTo("light_weapon"));
        Assert.That(data.Items.GetById(vulcan.Output.ItemId), Is.TypeOf<WeaponItemDefinition>());
        Assert.That(vulcan.RequiredComponents, Is.EqualTo(new[]
        {
            new CraftingComponentDefinition("steel_chasis", 1),
            new CraftingComponentDefinition("replicator_engine", 1)
        }));
    }

    [Test]
    public void RecipeIdentityDoesNotDetermineTheOutputItem()
    {
        var data = GameplayTestData.Load(edit: (file, document) =>
        {
            if (file == GameplayCatalogueLoader.SpaceStationSource.FileName)
            {
                var ids = (JArray)GameplayTestData.Find((JArray)document["SpaceStations"]!, "refinery_station")["CraftingRecipeIds"]!;
                for (var i = 0; i < ids.Count; i++)
                    if ((string?)ids[i] == "hydrogen_recipe") ids[i] = "gas_separation";
            }
            if (file != CraftingCatalogueLoader.Source.FileName) return;
            var recipe = GameplayTestData.Find((JArray)document["CraftingRecipeDefinitions"]!, "hydrogen_recipe");
            recipe["Id"] = "gas_separation";
            recipe["Output"]!["Quantity"] = 3;
            recipe["RequiredComponents"]![0]!["Quantity"] = 2;
        });
        var recipe = data.CraftingRecipes.GetById("gas_separation");
        Assert.That(recipe.Output, Is.EqualTo(new CraftingComponentDefinition("hydrogen", 3)));
        Assert.That(recipe.RequiredComponents[0], Is.EqualTo(new CraftingComponentDefinition("mixed_gases", 2)));
    }

    [TestCase("ingredient", "missing_ingredient")]
    [TestCase("output", "missing_output")]
    [TestCase("duplicate_output", "duplicate output")]
    [TestCase("output_as_ingredient", "own output")]
    [TestCase("category", "missing_category")]
    [TestCase("mismatch", "CategoryId")]
    [TestCase("duplicate_component", "mixed_gases")]
    [TestCase("duplicate_recipe", "duplicate")]
    public void InvalidRecipesReportTheirCatalogueAndDefinition(string mutation, string detail)
    {
        var source = CraftingCatalogueLoader.Source;
        var result = GameplayCatalogueLoader.TryLoad(current =>
        {
            var document = Read(current);
            if (current != source) return document;
            var rows = (JArray)document[source.RootKey]!;
            var row = GameplayTestData.Find(rows, "hydrogen_recipe");
            switch (mutation)
            {
                case "ingredient": row["RequiredComponents"]![0]!["ItemId"] = "missing_ingredient"; break;
                case "output": row["Output"]!["ItemId"] = "missing_output"; break;
                case "duplicate_output": row["AdditionalOutputs"] = new JArray(row["Output"]!.DeepClone()); break;
                case "output_as_ingredient": row["AdditionalOutputs"] = row["RequiredComponents"]!.DeepClone(); break;
                case "category": row["CategoryId"] = "missing_category"; break;
                case "mismatch": row["CategoryId"] = "product"; break;
                case "duplicate_component": ((JArray)row["RequiredComponents"]!).Add(row["RequiredComponents"]![0]!.DeepClone()); break;
                case "duplicate_recipe": rows.Add(row.DeepClone()); break;
            }
            return document;
        }, _ => null!, _ => true);

        Assert.That(result.IsSuccess, Is.False);
        Assert.That(result.Error!.SourcePath, Is.EqualTo("user://config/crafting/crafting_recipe_definitions.yml"));
        Assert.That(result.Error.SchemaPath, Is.EqualTo("res://assets/game_data/schemas/crafting/crafting_recipe_definitions.schema.yml"));
        Assert.That(result.Error.Message, Does.Contain("hydrogen_recipe").And.Contain(detail));
    }

    [Test]
    public void ModAddedProductsCanBeRecipeOutputsAndIngredients()
    {
        var data = GameplayTestData.Load(edit: (file, document) =>
        {
            if (file == "products.yml")
            {
                var products = (JArray)document["Items"]!;
                var product = (JObject)products[0]!.DeepClone();
                product["Id"] = "mod_conductor";
                products.Add(product);
            }
            if (file != CraftingCatalogueLoader.Source.FileName) return;
            var recipes = (JArray)document["CraftingRecipeDefinitions"]!;
            var recipe = (JObject)GameplayTestData.Find(recipes, "silicon_conductor_recipe").DeepClone();
            recipe["Id"] = "mod_conductor_recipe";
            recipe["Output"]!["ItemId"] = "mod_conductor";
            recipes.Add(recipe);
            GameplayTestData.Find(recipes, "ion_converter_recipe")["RequiredComponents"]![0]!["ItemId"] = "mod_conductor";
        });
        Assert.That(data.Items.GetById("mod_conductor"), Is.TypeOf<ProductItemDefinition>());
        Assert.That(data.CraftingRecipes.GetById("mod_conductor_recipe").Output.ItemId, Is.EqualTo("mod_conductor"));
        Assert.That(data.CraftingRecipes.GetById("ion_converter_recipe").RequiredComponents[0].ItemId,
            Is.EqualTo("mod_conductor"));
    }

    [Test]
    public void ModAddedResourceCanBeProducedFromEquipment()
    {
        var data = GameplayTestData.Load(edit: (file, document) =>
        {
            if (file == "resources.yml")
            {
                var resources = (JArray)document["Items"]!;
                var resource = (JObject)resources[0]!.DeepClone();
                resource["Id"] = "recycled_resource";
                resources.Add(resource);
            }
            if (file != CraftingCatalogueLoader.Source.FileName) return;
            var recipe = GameplayTestData.Find((JArray)document["CraftingRecipeDefinitions"]!, "hydrogen_recipe");
            recipe["CategoryId"] = "resource";
            recipe["Output"]!["ItemId"] = "recycled_resource";
            recipe["RequiredComponents"]![0]!["ItemId"] = "ion_thruster";
        });
        var recipe = data.CraftingRecipes.GetById("hydrogen_recipe");
        Assert.That(data.Items.GetById(recipe.Output.ItemId), Is.TypeOf<ResourceItemDefinition>());
        Assert.That(recipe.RequiredComponents[0].ItemId, Is.EqualTo("ion_thruster"));
        Assert.That(data.SpaceStations.GetById("refinery_station").CraftingRecipeIds, Does.Contain(recipe.Id));
    }

    [Test]
    public void RecipeCanHaveMultipleOutputsAndNoFee()
    {
        var data = GameplayTestData.Load(edit: (file, document) =>
        {
            if (file != CraftingCatalogueLoader.Source.FileName) return;
            var recipe = GameplayTestData.Find((JArray)document["CraftingRecipeDefinitions"]!, "hydrogen_recipe");
            recipe["Output"]!["Quantity"] = 2;
            recipe["ProductionTime"] = 0.5;
            recipe["CraftingFee"] = 0;
        });
        var recipe = data.CraftingRecipes.GetById("hydrogen_recipe");
        Assert.That(recipe.Output.Quantity, Is.EqualTo(2));
        Assert.That(recipe.ProductionTime, Is.EqualTo(0.5));
        Assert.That(recipe.CraftingFee, Is.Zero);
    }

    [Test]
    public void StationDependenciesExcludeRecipesOfferedOnlyElsewhere()
    {
        var data = GameplayTestData.Load();
        var dependencies = data.SpaceStations.GetById("manufacturing_station").CraftingDependencies;
        Assert.That(dependencies.GetRecipe(dependencies.GetRecipeIndex("silicon_conductor")).Id,
            Is.EqualTo("silicon_conductor_recipe"));
        Assert.That(dependencies.GetRecipeIndex("copper"), Is.EqualTo(-1));
        Assert.That(data.SpaceStations.GetById("trading_station").CraftingDependencies.GetRecipeIndex("silicon_conductor"), Is.EqualTo(-1));
    }

    [Test]
    public void ProductionDurationMustFitTheSimulationTickCounter()
    {
        static GameplayCatalogues Load(double seconds) => GameplayTestData.Load(edit: (file, document) =>
        {
            if (file != CraftingCatalogueLoader.Source.FileName) return;
            GameplayTestData.Find((JArray)document["CraftingRecipeDefinitions"]!, "hydrogen_recipe")["ProductionTime"] = seconds;
        });

        var limit = (double)long.MaxValue / CraftingService.TicksPerSecond;
        var recipe = Load(Math.BitDecrement(limit)).CraftingRecipes.GetById("hydrogen_recipe");
        Assert.That(checked((long)Math.Ceiling(recipe.ProductionTime * CraftingService.TicksPerSecond)), Is.GreaterThan(0));
        var error = Assert.Throws<CatalogueLoadException>(() => Load(limit));
        Assert.That(error!.CatalogueSource, Is.EqualTo(CraftingCatalogueLoader.Source));
        Assert.That(error.Message, Does.Contain("hydrogen_recipe").And.Contain("tick duration"));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void AmbiguousStationProducersFailRegardlessOfAuthoredOrder(bool reverse)
    {
        var error = Assert.Throws<CatalogueLoadException>(() => GameplayTestData.Load(edit: (file, document) =>
        {
            if (file == CraftingCatalogueLoader.Source.FileName)
            {
                var recipes = (JArray)document["CraftingRecipeDefinitions"]!;
                var alternate = (JObject)GameplayTestData.Find(recipes, "hydrogen_recipe").DeepClone();
                alternate["Id"] = "alternate_hydrogen_recipe";
                recipes.Add(alternate);
            }
            if (file != GameplayCatalogueLoader.SpaceStationSource.FileName) return;
            var station = GameplayTestData.Find((JArray)document["SpaceStations"]!, "refinery_station");
            station["CraftingRecipeIds"] = reverse
                ? new JArray("alternate_hydrogen_recipe", "hydrogen_recipe")
                : new JArray("hydrogen_recipe", "alternate_hydrogen_recipe");
        }));
        Assert.That(error!.CatalogueSource, Is.EqualTo(GameplayCatalogueLoader.SpaceStationSource));
        Assert.That(error.Message, Does.Contain("hydrogen_recipe").And.Contain("alternate_hydrogen_recipe").And.Contain("both produce"));
    }

    [Test]
    public void AlternateProducersAtDifferentStationsRemainValid()
    {
        var data = GameplayTestData.Load(edit: (file, document) =>
        {
            if (file == CraftingCatalogueLoader.Source.FileName)
            {
                var recipes = (JArray)document["CraftingRecipeDefinitions"]!;
                var alternate = (JObject)GameplayTestData.Find(recipes, "hydrogen_recipe").DeepClone();
                alternate["Id"] = "alternate_hydrogen_recipe";
                recipes.Add(alternate);
            }
            if (file != GameplayCatalogueLoader.SpaceStationSource.FileName) return;
            GameplayTestData.Find((JArray)document["SpaceStations"]!, "trading_station")["CraftingRecipeIds"] =
                new JArray("alternate_hydrogen_recipe");
        });
        var dependencies = data.SpaceStations.GetById("trading_station").CraftingDependencies;
        Assert.That(dependencies.GetRecipe(dependencies.GetRecipeIndex("hydrogen")).Id, Is.EqualTo("alternate_hydrogen_recipe"));
    }

    [Test]
    public void IndirectThreeRecipeCycleFailsDuringCatalogueLoading()
    {
        var error = Assert.Throws<CatalogueLoadException>(() => GameplayTestData.Load(edit: (file, document) =>
        {
            if (file != CraftingCatalogueLoader.Source.FileName) return;
            var recipes = (JArray)document["CraftingRecipeDefinitions"]!;
            GameplayTestData.Find(recipes, "silicon_conductor_recipe")["RequiredComponents"] =
                new JArray(new JObject { ["ItemId"] = "replicator_engine", ["Quantity"] = 1 });
            GameplayTestData.Find(recipes, "replicator_engine_recipe")["RequiredComponents"] =
                new JArray(new JObject { ["ItemId"] = "magnetic_emitter", ["Quantity"] = 1 });
            GameplayTestData.Find(recipes, "magnetic_emitter_recipe")["RequiredComponents"] =
                new JArray(new JObject { ["ItemId"] = "silicon_conductor", ["Quantity"] = 1 });
        }));
        Assert.That(error!.CatalogueSource, Is.EqualTo(GameplayCatalogueLoader.SpaceStationSource));
        Assert.That(error.Message, Does.Contain("cycle"));
    }

    [TestCase("Output.Quantity")]
    [TestCase("RequiredComponents[0].Quantity")]
    public void AdjacentQuantityOverflowFailsCatalogueLoading(string path)
    {
        var source = CraftingCatalogueLoader.Source;
        var result = GameplayCatalogueLoader.TryLoad(current =>
        {
            var document = Read(current);
            if (current != source) return document;
            var row = GameplayTestData.Find((JArray)document[source.RootKey]!, "hydrogen_recipe");
            row.SelectToken(path)!.Replace(new JValue(9223372036854775808m));
            var parsed = YamlParser.ParseToken(document.ToString(), source.UserPath, "YAML data");
            Assert.That(parsed.IsSuccess, Is.True, parsed.Error?.ToDisplayString());
            return (JObject)parsed.Value!;
        }, _ => null!, _ => true);

        Assert.That(result.IsSuccess, Is.False);
        Assert.That(result.Error!.SourcePath, Is.EqualTo(source.UserPath));
        Assert.That(result.Error.SchemaPath, Is.EqualTo(source.SchemaPath));
        Assert.That(result.Error.Message, Does.Contain("hydrogen_recipe"));
    }

    [Test]
    public void RecipeNeedsIngredientsPositiveOutputAndDurationAndANonnegativeFee()
    {
        var source = CraftingCatalogueLoader.Source;
        var document = Read(source);
        var recipe = document[source.RootKey]![0]!;
        Reject("RequiredComponents[0].Quantity", 1.5);
        Reject("RequiredComponents", new JArray());
        Reject("Output.Quantity", 0);
        Reject("ProductionTime", 0);
        Reject("CraftingFee", -1);

        void Reject(string path, JToken replacement)
        {
            var original = recipe.SelectToken(path)!;
            original.Replace(replacement);
            FileLoader.SchemaAssertions.AssertSchema(document, source.DefaultDirectory + source.SchemaName, false);
            replacement.Replace(original);
        }
    }

    private static JObject Read(CatalogueSource source) =>
        GameplayTestData.Read(source.DefaultDirectory + source.FileName, source.DefaultDirectory + source.SchemaName);
}
