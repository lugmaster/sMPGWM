using System.Reflection;
using Godot;
using sMPGWM.Scripts.GameConfigSystem;
using sMPGWM.Scripts.GameFlowSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using File = System.IO.File;

namespace sMPGWM.Tests.FileLoader;

[Category("Godot")]
[NonParallelizable]
public class DefinitionPreparationTests
{
    private static readonly FieldInfo PreparedData = typeof(GameplayDefinitions)
        .GetField("Data", BindingFlags.NonPublic | BindingFlags.Static)!;

    [Test]
    public void StartupPublishesAllDefinitionsAndCompatibleSourceCapture()
    {
        Assert.DoesNotThrow(GameConfig.EnsureCompatibilityData);
        Assert.That(GameplayDefinitions.Current.Items.All, Is.Not.Empty);
        Assert.That(GameplayDefinitions.Current.ItemCategories.All, Is.Not.Empty);
        Assert.That(GameplayDefinitions.Current.Ships.All, Is.Not.Empty);
        Assert.That(GameplayDefinitions.Current.ShipPresentations.All, Is.Not.Empty);
        Assert.That(GameplayDefinitions.Current.SpaceStations.All, Is.Not.Empty);
        Assert.That(GameplayDefinitions.Current.Loadouts.All, Is.Not.Empty);
        Assert.That(GameplayDefinitions.Current.StartingInventories.All, Is.Not.Empty);
        var inputs = GetInputs();
        Assert.That(inputs.Count, Is.EqualTo(GameplayDefinitions.PreparedCatalogues.Count * 2 + 1));
        Assert.That(inputs["GameplayProtocol"], Is.EqualTo("30:shield-block-effect"));
        Assert.That(inputs.ContainsKey("item_schema.yml"), Is.False);
        Assert.That(GameConfig.GameDataChecksum, Is.EqualTo(ChecksumGenerator.Compute(inputs)));

        foreach (var source in SchemaAssertions.CatalogueSources())
        {
            var data = File.ReadAllText(ProjectSettings.GlobalizePath(source.UserPath));
            var schema = File.ReadAllText(ProjectSettings.GlobalizePath(source.SchemaPath));
            Assert.That(inputs[source.FileName], Is.EqualTo(data), source.FileName);
            var packaged = File.ReadAllText(ProjectSettings.GlobalizePath(source.DefaultPath));
            Assert.That(ChecksumGenerator.Hash(inputs[source.SchemaName]), Is.EqualTo(ChecksumGenerator.Hash(schema)), source.SchemaName);
            Assert.That(ChecksumGenerator.Hash(data), Is.EqualTo(ChecksumGenerator.Hash(packaged)), source.FileName);
        }
    }

    [Test]
    public void FailedStartupPublishesNothingAndExplicitRetryUsesRepairedInputs()
    {
        var previous = PreparedData.GetValue(null);
        var reload = typeof(GameConfig).GetProperty(nameof(GameConfig.ReloadConfigOnStart))!;
        var previousChecksum = GameConfig.GameDataChecksum;
        var previousReload = GameConfig.ReloadConfigOnStart;
        var path = ProjectSettings.GlobalizePath("user://config/gameplay/ability_definitions.yml");
        var original = File.ReadAllText(path);
        var invalid = original.Replace("TargetingId: wreck", "TargetingId: missing_targeting", StringComparison.Ordinal);
        Assert.That(invalid, Is.Not.EqualTo(original));
        try
        {
            reload.SetValue(null, false);
            PreparedData.SetValue(null, null);
            AssertUnavailable();
            Assert.That(PreparedData.GetValue(null), Is.Null);
            File.WriteAllText(path, invalid);
            var error = Assert.Throws<InvalidOperationException>(GameplayDefinitions.Initialize);
            Assert.That(error!.Message, Does.Contain("missing_targeting").And.Contain("TargetingId"));
            AssertUnavailable();
            Assert.That(PreparedData.GetValue(null), Is.Null);
            var repaired = original + "\n# repaired input\n";
            File.WriteAllText(path, repaired);
            AssertUnavailable();
            Assert.DoesNotThrow(GameplayDefinitions.Initialize);
            Assert.That(GameConfig.GameDataChecksum, Is.Not.Empty.And.Not.EqualTo(previousChecksum));
            Assert.That(GetInputs()["ability_definitions.yml"], Is.EqualTo(repaired));
            var prepared = GameplayDefinitions.Current;
            var successfulChecksum = GameConfig.GameDataChecksum;
            File.WriteAllText(path, invalid);
            GameplayDefinitions.Initialize();
            GameConfig.EnsureCompatibilityData();
            Assert.That(GameplayDefinitions.Current, Is.SameAs(prepared));
            Assert.That(GameConfig.GameDataChecksum, Is.EqualTo(successfulChecksum));
            Assert.That(GetInputs()["ability_definitions.yml"], Is.EqualTo(repaired));
        }
        finally
        {
            File.WriteAllText(path, original);
            reload.SetValue(null, previousReload);
            PreparedData.SetValue(null, previous);
        }
    }

    private static IReadOnlyDictionary<string, string> GetInputs()
    {
        var data = PreparedData.GetValue(null)!;
        return (IReadOnlyDictionary<string, string>)data.GetType().GetProperty("Inputs")!.GetValue(data)!;
    }

    private static void AssertUnavailable()
    {
        Assert.That(GameConfig.GameDataChecksum, Is.Empty);
        Assert.Throws<InvalidOperationException>(() => _ = GameplayDefinitions.Current);
        Assert.Throws<InvalidOperationException>(GameConfig.EnsureCompatibilityData);
    }
}
