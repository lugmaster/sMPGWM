using System.Diagnostics;
using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.FileLoadingSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;

namespace sMPGWM.Tests;

public sealed class DesignerAbilityExportTests
{
    [Test, Explicit("Requires Python and tools/gameplay-validation-requirements.txt.")]
    public async Task GameLoadsRenamedAbilitiesAndSourcesFromDesignerExport()
    {
        var start = new ProcessStartInfo("python", "-m tools.game_data_designer.tests.ability_mod")
        {
            WorkingDirectory = Path.GetFullPath(Path.Combine(GameplayTestData.DirectoryPath, "../../..")),
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException)
        {
            process.Kill(true);
            throw new AssertionException("Designer export timed out.");
        }
        Assert.That(process.ExitCode, Is.Zero, await errors);
        var documents = JObject.Parse(await output);
        var data = GameplayCatalogueLoader.Load(source =>
        {
            var file = source.DefaultDirectory + source.FileName;
            var schema = source.DefaultDirectory + source.SchemaName;
            var text = (string)documents[file]!;
            var schemaText = File.ReadAllText(Path.Combine(GameplayTestData.DirectoryPath, "schemas", schema));
            var result = YamlParser.ValidateAndReturn(text, schemaText, file, schema);
            Assert.That(result.IsSuccess, Is.True, result.Error?.ToDisplayString());
            return (JObject)result.Value!;
        }, _ => null!, _ => true);
        var loadout = data.Loadouts.GetById("starter");
        Assert.That(loadout.Equipment[^1].RuntimeIds, Is.EqualTo(new string?[] { null, "custom_medic_program", null }));
        Assert.That(loadout.SelectedAbilities[1].Key, Is.EqualTo("custom_medic_widget"));
        Assert.That(data.Items.GetById("custom_medic_program"), Is.TypeOf<PsionicRuntimeItemDefinition>());
        Assert.That(data.Items.GetById("custom_medic_widget"), Is.TypeOf<ConsumableItemDefinition>());
        Assert.That(data.AbilityDefinitions.TryGetPlan("custom_raiseHealth", out var plan), Is.True);
        Assert.That(plan.Effect.Id, Is.EqualTo("raiseHealth"));
        foreach (var id in new[] { "custom_medic_program", "custom_medic_widget" })
        {
            var entry = data.Items.GetById(id).Abilities[0];
            Assert.That(entry.AbilityId, Is.EqualTo(plan.Definition.Id));
            Assert.That(entry.EnergyCost, Is.EqualTo(10));
            Assert.That(entry.CooldownTicks, Is.EqualTo(90));
        }
    }
}
