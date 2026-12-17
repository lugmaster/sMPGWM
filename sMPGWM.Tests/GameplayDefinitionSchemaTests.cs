using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.FileLoadingSystem;
using sMPGWM.Scripts.GameplayDataSystem;

namespace sMPGWM.Tests;

public sealed class GameplayDefinitionSchemaTests
{
    [Test]
    public void IdentifiersRejectTrailingNewlines()
    {
        foreach (var source in GameplayCatalogueLoader.Sources)
        {
            var document = GameplayTestData.Read(source.DefaultDirectory + source.FileName, source.DefaultDirectory + source.SchemaName);
            if (document[source.RootKey] is not JArray rows) continue;
            var shapes = new HashSet<string>();
            foreach (JObject row in rows)
            {
                if (row["Id"] == null) continue;
                if (!shapes.Add((string?)row["Kind"] ?? "")) continue;
                var original = (string)row["Id"]!;
                row["Id"] = original + "\n";
                AssertSchema(document, source.DefaultDirectory + source.SchemaName, false);
                row["Id"] = original;
            }
        }
    }

    [TestCase("1.0.0\n")]
    [TestCase(" \t")]
    [TestCase("invalid")]
    public void GameplayVersionsRequireCompleteVersionStrings(string version)
    {
        foreach (var source in GameplayCatalogueLoader.Sources)
        {
            var document = GameplayTestData.Read(source.DefaultDirectory + source.FileName, source.DefaultDirectory + source.SchemaName);
            document["Version"] = version;
            AssertSchema(document, source.DefaultDirectory + source.SchemaName, false);
        }
    }

    [TestCase("IconsOne.Software.WarningSignCircleQuestionMarkHelp", true)]
    [TestCase("IconsTwo.Andymeneely.PoliceBadge", true)]
    [TestCase("Software.WarningSignCircleQuestionMarkHelp", false)]
    [TestCase("icons3.Software.WarningSignCircleQuestionMarkHelp", false)]
    [TestCase("Icons1.Software.WarningSignCircleQuestionMarkHelp", false)]
    [TestCase("icons1.Software.WarningSignCircleQuestionMarkHelp", false)]
    [TestCase("icons2.Andymeneely.PoliceBadge", false)]
    [TestCase("iconsone.Software.WarningSignCircleQuestionMarkHelp", false)]
    [TestCase("IconsOne.Software", false)]
    [TestCase("IconsOne.Software.WarningSignCircleQuestionMarkHelp.Extra", false)]
    [TestCase("IconsTwo.Andymeneely.PoliceBadge\n", false)]
    public void IconKeysRequireAKnownAtlasPrefix(string key, bool valid)
    {
        foreach (var name in new[] { "Ability", "Behaviour" })
        {
            var root = $"{name}Definitions";
            var schema = $"{name.ToLowerInvariant()}_schema.yml";
            var document = GameplayTestData.Read($"{name.ToLowerInvariant()}_definitions.yml", schema);
            document[root]![0]!["Icon"] = key;
            AssertSchema(document, schema, valid);
        }
    }

    [TestCase("DisplayName")]
    [TestCase("Description")]
    public void EveryGameplaySchemaBranchRequiresNonblankText(string field)
    {
        foreach (var source in GameplayCatalogueLoader.Sources)
        {
            var document = GameplayTestData.Read(source.DefaultDirectory + source.FileName, source.DefaultDirectory + source.SchemaName);
            if (document[source.RootKey] is not JArray rows) continue;
            var shapes = new HashSet<string>();
            foreach (JObject row in rows)
            {
                if (!shapes.Add((string?)row["Kind"] ?? "")) continue;
                if (row[field] is not { } text) continue;
                var original = text.DeepClone();
                row[field] = " \t\r\n";
                AssertSchema(document, source.DefaultDirectory + source.SchemaName, false);
                row[field] = original;
            }
            AssertSchema(document, source.DefaultDirectory + source.SchemaName, true);
        }
    }

    [TestCase("ability_definitions.yml", "ability_schema.yml", "AbilityDefinitions")]
    [TestCase("behaviour_definitions.yml", "behaviour_schema.yml", "BehaviourDefinitions")]
    [TestCase("conditions.yml", "condition_schema.yml", "Conditions")]
    public void ReplicatedDefinitionIdsHaveProtocolLengthBounds(string file, string schema, string root)
    {
        var document = GameplayTestData.Read(file, schema);
        document[root]![0]!["Id"] = new string('a', 64);
        AssertSchema(document, schema, true);
        document[root]![0]!["Id"] = new string('a', 65);
        AssertSchema(document, schema, false);
    }

    [TestCase("ability_definitions.yml", "ability_schema.yml", "AbilityDefinitions", "salvageDrones", "BlockedByConditions[0]")]
    [TestCase("behaviour_definitions.yml", "behaviour_schema.yml", "BehaviourDefinitions", "disrupted", "GrantedConditions[0]")]
    [TestCase("behaviour_definitions.yml", "behaviour_schema.yml", "BehaviourDefinitions", "disrupted", "BlockedByConditions[0]")]
    [TestCase("behaviour_definitions.yml", "behaviour_schema.yml", "BehaviourDefinitions", "infection", "PeriodicAccumulator.BlockedByConditions[0]")]
    [TestCase("effect_definitions.yml", "effect_definition_schema.yml", "EffectDefinitions", "shieldRecharge", "BlockedByConditions[0]")]
    [TestCase("effect_definitions.yml", "effect_definition_schema.yml", "EffectDefinitions", "applyDisrupted", "BehaviourId")]
    public void ReferencesUseTheSameIdBounds(string file, string schema, string root, string id, string path)
    {
        var document = GameplayTestData.Read(file, schema);
        var row = GameplayTestData.Find((JArray)document[root]!, id);
        var token = row.SelectToken(path)!;
        Assert.That(token, Is.Not.Null, path);
        token.Replace(new JValue(new string('a', 64)));
        AssertSchema(document, schema, true);
        row.SelectToken(path)!.Replace(new JValue(new string('a', 65)));
        AssertSchema(document, schema, false);
        row.SelectToken(path)!.Replace(new JValue("validId\n"));
        AssertSchema(document, schema, false);
    }

    [TestCase("behaviour_definitions.yml", "behaviour_schema.yml", "BehaviourDefinitions", "infection", "Stacking.MaxStacks")]
    [TestCase("effect_definitions.yml", "effect_definition_schema.yml", "EffectDefinitions", "removeInfection", "MaxCount")]
    public void CountsCannotOverflowRuntimeIntegers(string file, string schema, string root, string id, string field)
    {
        var document = GameplayTestData.Read(file, schema);
        var row = GameplayTestData.Find((JArray)document[root]!, id);
        row.SelectToken(field)!.Replace(new JValue(int.MaxValue));
        AssertSchema(document, schema, true);
        row.SelectToken(field)!.Replace(new JValue((long)int.MaxValue + 1));
        AssertSchema(document, schema, false);
    }

    [Test]
    public void ExpirationHookRequiresATimedLifetime()
    {
        var document = GameplayTestData.Read("behaviour_definitions.yml", "behaviour_schema.yml");
        var row = GameplayTestData.Find((JArray)document["BehaviourDefinitions"]!, "delayedExplosion");
        AssertSchema(document, "behaviour_schema.yml", true);
        row["Lifetime"] = new JObject { ["Kind"] = "UntilRemoved" };
        AssertSchema(document, "behaviour_schema.yml", false);
        row.Remove("OnExpireEffectId");
        AssertSchema(document, "behaviour_schema.yml", true);
    }

    [TestCase("Costs")]
    [TestCase("CooldownMs")]
    [TestCase("Availability")]
    public void ActivationTermsCannotBePlacedOnAbilities(string field)
    {
        var document = GameplayTestData.Read("ability_definitions.yml", "ability_schema.yml");
        document["AbilityDefinitions"]![0]![field] = field switch
        {
            "Costs" => new JArray(),
            "CooldownMs" => new JValue(1000),
            _ => new JValue("AllShips")
        };
        AssertSchema(document, "ability_schema.yml", false);
    }

    [Test]
    public void PeriodicCapacityLimitsArePositiveAndMandatory()
    {
        var document = GameplayTestData.Read("behaviour_definitions.yml", "behaviour_schema.yml");
        var row = GameplayTestData.Find((JArray)document["BehaviourDefinitions"]!, "infection");
        var periodic = (JObject)row["PeriodicAccumulator"]!;
        periodic["MaxPerTarget"] = 0;
        AssertSchema(document, "behaviour_schema.yml", false);
        periodic.Remove("MaxPerTarget");
        AssertSchema(document, "behaviour_schema.yml", false);
    }

    [Test]
    public void TargetRangeCanBeSquaredWithoutOverflow()
    {
        var document = GameplayTestData.Read("targeting_definitions.yml", "targeting_schema.yml");
        var row = document["TargetingDefinitions"]![0]!;
        var maximum = 1.3407807929942596e154;
        Assert.That(double.IsFinite(maximum * maximum), Is.True);
        row["MaxRange"] = maximum;
        AssertSchema(document, "targeting_schema.yml", true);
        row["MaxRange"] = double.MaxValue;
        AssertSchema(document, "targeting_schema.yml", false);
    }

    private static void AssertSchema(JObject document, string schema, bool valid)
    {
        var result = YamlParser.ValidateAndReturn(document.ToString(),
            File.ReadAllText(Path.Combine(GameplayTestData.DirectoryPath, "schemas", schema)), "test", schema);
        Assert.That(result.Error?.Exception, Is.Null, result.Error?.ToDisplayString());
        Assert.That(result.IsSuccess, Is.EqualTo(valid), $"{schema}: {document}\n{result.Error?.ToDisplayString()}");
    }
}
