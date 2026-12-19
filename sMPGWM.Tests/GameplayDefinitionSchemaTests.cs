using Newtonsoft.Json.Linq;
using static sMPGWM.Tests.FileLoader.SchemaAssertions;

namespace sMPGWM.Tests;

public sealed class GameplayDefinitionSchemaTests
{
    [TestCase("iconsone.Software.WarningSignCircleQuestionMarkHelp")]
    [TestCase("IconsTwo.Andymeneely.PoliceBadge\n")]
    public void MalformedIconKeysAreRejected(string key)
    {
        foreach (var (name, field) in new[] { ("Ability", "Icon"), ("Ability", "ActiveIcon"), ("Behaviour", "Icon") })
        {
            var root = $"{name}Definitions";
            var schema = $"{name.ToLowerInvariant()}_schema.yml";
            var document = GameplayTestData.Read($"{name.ToLowerInvariant()}_definitions.yml", schema);
            document[root]![0]![field] = key;
            AssertSchema(document, schema, false);
        }
    }

    [TestCase("ability_definitions.yml", "ability_schema.yml", "AbilityDefinitions")]
    [TestCase("conditions.yml", "condition_schema.yml", "Conditions")]
    public void ReplicatedDefinitionsRequireBoundedIdsAndNonblankText(string file, string schema, string root)
    {
        var document = GameplayTestData.Read(file, schema);
        var row = document[root]![0]!;
        foreach (var field in new[] { "DisplayName", "Description" })
        {
            var original = row[field]!;
            row[field] = " \t\r\n";
            AssertSchema(document, schema, false);
            row[field] = original;
        }
        row["Id"] = "validId\n";
        AssertSchema(document, schema, false);
        row["Id"] = new string('a', 64);
        AssertSchema(document, schema, true);
        row["Id"] = new string('a', 65);
        AssertSchema(document, schema, false);
    }

    [TestCase("ability_definitions.yml", "ability_schema.yml", "AbilityDefinitions", "salvageDrones", "BlockedByConditions[0]")]
    [TestCase("behaviour_definitions.yml", "behaviour_schema.yml", "BehaviourDefinitions", "infection", "PeriodicAccumulator.BlockedByConditions[0]")]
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
    public void ActivationTermsCannotBePlacedOnAbilities(string field)
    {
        var document = GameplayTestData.Read("ability_definitions.yml", "ability_schema.yml");
        document["AbilityDefinitions"]![0]![field] = field == "Costs" ? new JArray() : new JValue(1000);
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
}
