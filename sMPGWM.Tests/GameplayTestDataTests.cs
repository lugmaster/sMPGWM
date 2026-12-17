using Newtonsoft.Json.Linq;

namespace sMPGWM.Tests;

public sealed class GameplayTestDataTests
{
    [Test]
    public void CachedDocumentsAndEditedLoadsRemainIndependent()
    {
        const string file = "ability_definitions.yml";
        const string schema = "ability_schema.yml";
        var baseline = GameplayTestData.Read(file, schema);
        var baselineName = (string)GameplayTestData.Find((JArray)baseline["AbilityDefinitions"]!, "salvageDrones")["DisplayName"]!;
        GameplayTestData.Find((JArray)baseline["AbilityDefinitions"]!, "salvageDrones")["DisplayName"] = "Changed clone";
        var fresh = GameplayTestData.Read(file, schema);
        Assert.That((string)GameplayTestData.Find((JArray)fresh["AbilityDefinitions"]!, "salvageDrones")["DisplayName"]!, Is.EqualTo(baselineName));

        JObject? retained = null;
        var first = GameplayTestData.Load(edit: (name, document) =>
        {
            if (name != file) return;
            retained = document;
            GameplayTestData.Find((JArray)document["AbilityDefinitions"]!, "salvageDrones")["DisplayName"] = "Edited salvage drones";
        });
        GameplayTestData.Find((JArray)retained!["AbilityDefinitions"]!, "salvageDrones")["DisplayName"] = "Changed after loading";
        var second = GameplayTestData.Load(edit: (name, document) =>
        {
            if (name == file)
                GameplayTestData.Find((JArray)document["AbilityDefinitions"]!, "salvageDrones")["DisplayName"] = "Edited salvage drones";
        });
        Assert.That(first.AbilityDefinitions.GetById("salvageDrones").DisplayName, Is.EqualTo("Edited salvage drones"));
        Assert.That(second.AbilityDefinitions.GetById("salvageDrones").DisplayName, Is.EqualTo("Edited salvage drones"));
        Assert.That(second.AbilityDefinitions.GetById("salvageDrones"), Is.Not.SameAs(first.AbilityDefinitions.GetById("salvageDrones")));
        Assert.That(GameplayTestData.Load().AbilityDefinitions.GetById("salvageDrones").DisplayName, Is.EqualTo(baselineName));
    }
}
