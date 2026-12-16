using System.Reflection;
using Godot;
using sMPGWM.Scripts.GameConfigSystem;
using sMPGWM.Scripts.GameFlowSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.ShipSystem;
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
        Assert.That(inputs["enemies.yml"], Is.EqualTo(File.ReadAllText(ProjectSettings.GlobalizePath("user://config/ships/enemies.yml"))));
        Assert.That(inputs.ContainsKey("enemies.schema.yml"), Is.True);
        Assert.That(inputs["ship_presentations.yml"], Is.EqualTo(File.ReadAllText(ProjectSettings.GlobalizePath("user://config/ships/ship_presentations.yml"))));
        Assert.That(inputs.ContainsKey("ship_presentations.schema.yml"), Is.True);
        foreach (var file in new[] { "loadouts.yml", "loadouts.schema.yml", "starting_inventories.yml", "starting_inventories.schema.yml",
                     "station_loadout.yml", "station_loadout.schema.yml", "trading_policy.yml", "trading_policy.schema.yml",
                     "space_station_definitions.yml", "space_station_schema.yml",
                     "space_station_presentations.yml", "space_station_presentations.schema.yml",
                     "explosion_definitions.yml", "explosion_definitions.schema.yml", "sound_effects.yml", "sound_effects.schema.yml",
                     "crafting_recipe_definitions.yml", "crafting_recipe_definitions.schema.yml" })
            Assert.That(inputs.ContainsKey(file), Is.True, file);
        Assert.That(inputs["weapon_presentations.yml"], Is.EqualTo(File.ReadAllText(ProjectSettings.GlobalizePath("user://config/gameplay/weapon_presentations.yml"))));
        Assert.That(inputs.ContainsKey("weapon_presentations.schema.yml"), Is.True);
        Assert.That(inputs["GameplayProtocol"], Is.EqualTo("22:guided-projectiles"));
        Assert.That(inputs.ContainsKey("item_schema.yml"), Is.False);
        Assert.That(inputs.ContainsKey("ItemDefinitions.yml"), Is.False);
        foreach (var file in new[] { "modifier_definitions.yml", "equipment_tier_definitions.yml", "equipment_category_definitions.yml",
                     "shard_quality_definitions.yml", "stardust_quality_definitions.yml", "shard_definitions.yml", "stardust_definition.yml" })
            Assert.That(inputs.ContainsKey(file), Is.True, file);
        Assert.That(GameConfig.GameDataChecksum, Is.EqualTo(ChecksumGenerator.Compute(inputs)));
        foreach (var pair in inputs)
        {
            if (pair.Key == "GameplayProtocol") continue;
            Assert.That(pair.Key.Contains('/'), Is.False);
            var root = ProjectSettings.GlobalizePath("res://assets/game_data");
            var files = System.IO.Directory.GetFiles(root, pair.Key, System.IO.SearchOption.AllDirectories);
            Assert.That(files, Has.Length.EqualTo(1), pair.Key);
            Assert.That(ChecksumGenerator.Hash(pair.Value), Is.EqualTo(ChecksumGenerator.Hash(File.ReadAllText(files[0]))), pair.Key);
        }
    }

    [Test]
    public void UninitializedLookupsAndCompatibilityChecksNeverLoadDefinitions()
    {
        var previous = PreparedData.GetValue(null);
        try
        {
            PreparedData.SetValue(null, null);
            AssertUnavailable();
            Assert.That(PreparedData.GetValue(null), Is.Null);
        }
        finally
        {
            PreparedData.SetValue(null, previous);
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
        var invalid = original.Replace("TargetingId: revivableAlly", "TargetingId: missing_targeting", StringComparison.Ordinal);
        Assert.That(invalid, Is.Not.EqualTo(original));
        try
        {
            reload.SetValue(null, false);
            PreparedData.SetValue(null, null);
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

    [Test]
    public void UnknownWeaponPresentationFailsBeforeDefinitionsArePublished()
    {
        var previous = PreparedData.GetValue(null);
        var reload = typeof(GameConfig).GetProperty(nameof(GameConfig.ReloadConfigOnStart))!;
        var previousReload = GameConfig.ReloadConfigOnStart;
        var path = ProjectSettings.GlobalizePath("user://config/items/light_weapon.yml");
        var original = File.ReadAllText(path);
        try
        {
            reload.SetValue(null, false);
            PreparedData.SetValue(null, null);
            File.WriteAllText(path, original.Replace("PresentationId: smg_standard", "PresentationId: missing_visual", StringComparison.Ordinal));
            Assert.Throws<InvalidOperationException>(GameplayDefinitions.Initialize);
            AssertUnavailable();
            Assert.That(PreparedData.GetValue(null), Is.Null);
            File.WriteAllText(path, original);
            Assert.DoesNotThrow(GameplayDefinitions.Initialize);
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
        Assert.Throws<InvalidOperationException>(() => _ = GameplayDefinitions.Current.Items.All);
        Assert.Throws<InvalidOperationException>(() => _ = GameplayDefinitions.Current.ItemCategories.All);
        Assert.Throws<InvalidOperationException>(() => _ = GameplayDefinitions.Current.Ships.All);
        Assert.Throws<InvalidOperationException>(() => _ = GameplayDefinitions.Current.Loadouts.All);
        Assert.Throws<InvalidOperationException>(() => _ = GameplayDefinitions.Current.StartingInventories.All);
        Assert.Throws<InvalidOperationException>(GameConfig.EnsureCompatibilityData);
    }
}
