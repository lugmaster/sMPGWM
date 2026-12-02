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
        var baselineName = (string)GameplayTestData.Find((JArray)baseline["AbilityDefinitions"]!, "revive")["DisplayName"]!;
        GameplayTestData.Find((JArray)baseline["AbilityDefinitions"]!, "revive")["DisplayName"] = "Changed clone";
        var fresh = GameplayTestData.Read(file, schema);
        Assert.That((string)GameplayTestData.Find((JArray)fresh["AbilityDefinitions"]!, "revive")["DisplayName"]!, Is.EqualTo(baselineName));

        JObject? retained = null;
        var first = GameplayTestData.Load(edit: (name, document) =>
        {
            if (name != file) return;
            retained = document;
            GameplayTestData.Find((JArray)document["AbilityDefinitions"]!, "revive")["DisplayName"] = "Edited revive";
        });
        GameplayTestData.Find((JArray)retained!["AbilityDefinitions"]!, "revive")["DisplayName"] = "Changed after loading";
        var second = GameplayTestData.Load(edit: (name, document) =>
        {
            if (name == file)
                GameplayTestData.Find((JArray)document["AbilityDefinitions"]!, "revive")["DisplayName"] = "Edited revive";
        });
        Assert.That(first.AbilityDefinitions.GetById("revive").DisplayName, Is.EqualTo("Edited revive"));
        Assert.That(second.AbilityDefinitions.GetById("revive").DisplayName, Is.EqualTo("Edited revive"));
        Assert.That(second.AbilityDefinitions.GetById("revive"), Is.Not.SameAs(first.AbilityDefinitions.GetById("revive")));
        Assert.That(GameplayTestData.Load().AbilityDefinitions.GetById("revive").DisplayName, Is.EqualTo(baselineName));
    }
}
