using NUnit.Framework.Api;
using NUnit.Framework.Internal;

namespace sMPGWM.Tests;

public static class GodotTestRunner
{
    public static int Run(string reportPath)
    {
        sMPGWM.Scripts.AsteroidSystem.AsteroidPreparation.PrepareAsync(() => Task.CompletedTask, (_, _) => { }).GetAwaiter().GetResult();
        var runner = new NUnitTestAssemblyRunner(new DefaultTestAssemblyBuilder());
        runner.Load(typeof(GodotTestRunner).Assembly, new Dictionary<string, object>
        {
            ["NumberOfTestWorkers"] = 0,
            ["RunOnMainThread"] = true
        });
        var fixtures = Environment.GetEnvironmentVariable("SMPGWM_GODOT_FIXTURES");
        var filter = "<filter><cat>Godot</cat></filter>";
        if (!string.IsNullOrWhiteSpace(fixtures))
        {
            var selected = new System.Text.StringBuilder("<filter><and><cat>Godot</cat><or>");
            foreach (var fixture in fixtures.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                selected.Append("<class>").Append(System.Security.SecurityElement.Escape(fixture)).Append("</class>");
            filter = selected.Append("</or></and></filter>").ToString();
        }
        var result = runner.Run(TestListener.NULL, TestFilter.FromXml(filter));
        File.WriteAllText(reportPath, result.ToXml(true).OuterXml);
        sMPGWM.Scripts.AsteroidSystem.AsteroidPreparation.Shutdown();
        return result.FailCount == 0 && result.SkipCount == 0 && result.PassCount > 0 ? 0 : 1;
    }
}

