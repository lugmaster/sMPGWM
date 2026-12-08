using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.CraftingSystem;
using sMPGWM.Scripts.FileLoadingSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;

namespace sMPGWM.Tests.CraftingSystem;

public sealed class CraftingCatalogueTests
{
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
                Assert.That(recipe.Id, Is.EqualTo(station.CraftingRecipeIds[index]));
                Assert.That(station.AllowsCraftingRecipe(recipeIndex), Is.True);
                Assert.That(station.CraftingDependencies.GetRecipeIndex(recipe.Output.ItemId), Is.EqualTo(recipeIndex));
                Assert.That(recipe.OutputDefinition, Is.SameAs(data.Items.GetById(recipe.Output.ItemId)));
                Assert.That(recipe.OutputCategory, Is.SameAs(data.ItemCategories.GetById(recipe.CategoryId)));
                for (var component = 0; component < recipe.RequiredComponents.Count; component++)
                    Assert.That(recipe.ComponentDefinitions[component], Is.SameAs(data.Items.GetById(recipe.RequiredComponents[component].ItemId)));
            }
            Assert.That(station.AllowsCraftingRecipe(-1), Is.False);
            Assert.That(station.AllowsCraftingRecipe(data.CraftingRecipes.All.Count), Is.False);
        }
    }

    [Test]
    public void AuthoredRecipesAreSeparateFromInventoryAndResolveTheirItems()
    {
        var data = GameplayTestData.Load();
        Assert.That(data.CraftingRecipes.All, Has.Count.EqualTo(31));
        foreach (var recipe in data.CraftingRecipes.All)
        {
            Assert.That(data.Items.TryGetById(recipe.Id, out _), Is.False, recipe.Id);
            var output = data.Items.GetById(recipe.Output.ItemId);
            Assert.That(output.CategoryId, Is.EqualTo(recipe.CategoryId), recipe.Id);
            Assert.That(recipe.Output.Quantity, Is.EqualTo(1), recipe.Id);
            Assert.That(recipe.ProductionTime, Is.GreaterThan(0), recipe.Id);
            Assert.That(recipe.CraftingFee, Is.GreaterThanOrEqualTo(0), recipe.Id);
            Assert.That(recipe.RequiredComponents, Is.Not.Empty, recipe.Id);
            foreach (var component in recipe.RequiredComponents)
            {
                Assert.That(data.Items.TryGetById(component.ItemId, out _), Is.True, recipe.Id);
                Assert.That(component.Quantity, Is.EqualTo(1), recipe.Id);
            }
        }

        var steel = data.CraftingRecipes.GetById("steel_recipe");
        Assert.That(steel.Output.ItemId, Is.EqualTo("steel"));
        Assert.That(steel.RequiredComponents, Is.EqualTo(new[]
        {
            new CraftingComponentDefinition("iron_ore", 1),
            new CraftingComponentDefinition("graphite_raw", 1)
        }));
        var graphene = data.CraftingRecipes.GetById("graphene_recipe");
        Assert.That(graphene.RequiredComponents, Is.EqualTo(new[] { new CraftingComponentDefinition("graphite", 1) }));
        var replicator = data.CraftingRecipes.GetById("replicator_engine_recipe");
        Assert.That(replicator.Output.ItemId, Is.EqualTo("replicator_engine"));
        Assert.That(replicator.RequiredComponents, Is.EqualTo(new[]
        {
            new CraftingComponentDefinition("copper", 1),
            new CraftingComponentDefinition("silicon_conductor", 1)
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
    public void RemovingAMaterialInvalidatesRecipesThatStillReferenceIt()
    {
        var error = Assert.Throws<CatalogueLoadException>(() => GameplayTestData.Load(edit: (file, document) =>
        {
            if (file == "materials.yml")
                GameplayTestData.Find((JArray)document["Items"]!, "copper").Remove();
            if (file == CraftingCatalogueLoader.Source.FileName)
                GameplayTestData.Find((JArray)document["CraftingRecipeDefinitions"]!, "copper_recipe").Remove();
        }));
        Assert.That(error!.CatalogueSource, Is.EqualTo(CraftingCatalogueLoader.Source));
        Assert.That(error.Message, Does.Contain("silicon_conductor_recipe").And.Contain("copper"));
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

    [TestCase(double.MaxValue)]
    [TestCase(153722867280912928d)]
    public void UnrepresentableProductionDurationFailsDuringCatalogueLoading(double seconds)
    {
        var error = Assert.Throws<CatalogueLoadException>(() => GameplayTestData.Load(edit: (file, document) =>
        {
            if (file != CraftingCatalogueLoader.Source.FileName) return;
            GameplayTestData.Find((JArray)document["CraftingRecipeDefinitions"]!, "hydrogen_recipe")["ProductionTime"] = seconds;
        }));
        Assert.That(error!.CatalogueSource, Is.EqualTo(CraftingCatalogueLoader.Source));
        Assert.That(error.Message, Does.Contain("hydrogen_recipe").And.Contain("tick duration"));
    }

    [Test]
    public void LargestRepresentableProductionDurationBelowBoundaryLoads()
    {
        var seconds = Math.BitDecrement((double)long.MaxValue / CraftingService.TicksPerSecond);
        var data = GameplayTestData.Load(edit: (file, document) =>
        {
            if (file != CraftingCatalogueLoader.Source.FileName) return;
            GameplayTestData.Find((JArray)document["CraftingRecipeDefinitions"]!, "hydrogen_recipe")["ProductionTime"] = seconds;
        });
        Assert.That(checked((long)Math.Ceiling(data.CraftingRecipes.GetById("hydrogen_recipe").ProductionTime *
            CraftingService.TicksPerSecond)), Is.GreaterThan(0));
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
    public void CyclicStationDependenciesFailDuringCatalogueLoading()
    {
        var error = Assert.Throws<CatalogueLoadException>(() => GameplayTestData.Load(edit: (file, document) =>
        {
            if (file != CraftingCatalogueLoader.Source.FileName) return;
            var recipe = GameplayTestData.Find((JArray)document["CraftingRecipeDefinitions"]!, "hydrogen_recipe");
            recipe["RequiredComponents"]![0]!["ItemId"] = "hydrogen";
        }));
        Assert.That(error!.CatalogueSource, Is.EqualTo(GameplayCatalogueLoader.SpaceStationSource));
        Assert.That(error.Message, Does.Contain("cycle").And.Contain("hydrogen_recipe"));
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

    [TestCase("missing_output")]
    [TestCase("missing_output_item")]
    [TestCase("missing_quantity")]
    [TestCase("zero_quantity")]
    [TestCase("negative_quantity")]
    [TestCase("fractional_quantity")]
    [TestCase("overflow_quantity")]
    [TestCase("zero_output_quantity")]
    [TestCase("empty_components")]
    [TestCase("unknown_field")]
    [TestCase("invalid_item_id")]
    [TestCase("missing_time")]
    [TestCase("zero_time")]
    [TestCase("negative_time")]
    [TestCase("missing_fee")]
    [TestCase("negative_fee")]
    [TestCase("fractional_fee")]
    [TestCase("overflow_fee")]
    public void SchemaRejectsMalformedRecipes(string mutation)
    {
        var source = CraftingCatalogueLoader.Source;
        var document = Read(source);
        var row = (JObject)document[source.RootKey]![0]!;
        var component = (JObject)row["RequiredComponents"]![0]!;
        switch (mutation)
        {
            case "missing_output": row.Remove("Output"); break;
            case "missing_output_item": ((JObject)row["Output"]!).Remove("ItemId"); break;
            case "missing_quantity": component.Remove("Quantity"); break;
            case "zero_quantity": component["Quantity"] = 0; break;
            case "negative_quantity": component["Quantity"] = -1; break;
            case "fractional_quantity": component["Quantity"] = 1.5; break;
            case "overflow_quantity": component["Quantity"] = 18446744073709551616m; break;
            case "zero_output_quantity": row["Output"]!["Quantity"] = 0; break;
            case "empty_components": row["RequiredComponents"] = new JArray(); break;
            case "unknown_field": row["StackLimit"] = 5; break;
            case "invalid_item_id": component["ItemId"] = "mixed_gases\n"; break;
            case "missing_time": row.Remove("ProductionTime"); break;
            case "zero_time": row["ProductionTime"] = 0; break;
            case "negative_time": row["ProductionTime"] = -1; break;
            case "missing_fee": row.Remove("CraftingFee"); break;
            case "negative_fee": row["CraftingFee"] = -1; break;
            case "fractional_fee": row["CraftingFee"] = 1.5; break;
            case "overflow_fee": row["CraftingFee"] = 18446744073709551616m; break;
        }
        var result = YamlParser.ValidateAndReturn(document.ToString(),
            File.ReadAllText(Path.Combine(GameplayTestData.DirectoryPath, "schemas", source.DefaultDirectory + source.SchemaName)),
            source.FileName, source.SchemaName);
        Assert.That(result.Error?.Exception, Is.Null, result.Error?.ToDisplayString());
        Assert.That(result.IsSuccess, Is.False, mutation);
    }

    private static JObject Read(CatalogueSource source) =>
        GameplayTestData.Read(source.DefaultDirectory + source.FileName, source.DefaultDirectory + source.SchemaName);
}
