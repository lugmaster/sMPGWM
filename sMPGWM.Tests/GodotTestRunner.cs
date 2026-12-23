using System.Xml.Linq;
using NUnit.Framework.Api;
using NUnit.Framework.Internal;

namespace sMPGWM.Tests;

public static class GodotTestRunner
{
    public static async Task<int> Run(Godot.Node host, string[] args)
    {
        if (args[0] == "transport")
        {
            await NetworkSystem.StationTransportTests.RunPeer(host, args[1], args[2], int.Parse(args[3]));
            return 0;
        }
        var reportPath = args[0];
        switch (Environment.GetEnvironmentVariable("SMPGWM_RENDER_SCENE"))
        {
            case "crafting": return await UiSystem.StationCraftingMenuTests.RenderPreview(reportPath);
            case "combat-profile": return await CombatPresentationProfile.Run(reportPath);
            case "station": return await SpaceStationRenderingTests.Run(reportPath);
            case "shield": return await ShieldRenderingTests.Run(reportPath);
            case "thruster": return await ThrusterRenderingTests.Run(reportPath);
            case "drone": return await DroneRenderingTests.Run(reportPath);
            case "kit": return await KitRenderingTests.Run(reportPath);
            case "loot": return await LootRenderingTests.Run(reportPath);
            case "tracer": return await TracerRenderingTests.Run(reportPath);
            case "mining": return await MiningBeamRenderingTests.Run(reportPath);
            case "orb": return await DisruptiveExplosionRenderingTests.Run(reportPath);
            case "target": return await AbilityTargetRenderingTests.Run(reportPath);
            case "drone-host": return await DroneRenderingTests.RunHost(host, reportPath);
            case "asteroid": return await AsteroidRenderingTests.Run(reportPath);
            case null: break;
            default: throw new InvalidOperationException("Unknown rendering test scene.");
        }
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
        var result = runner.Run(new GodotTestProgressListener(reportPath + ".progress"), TestFilter.FromXml(filter));
        var report = XElement.Parse(result.ToXml(true).OuterXml);
        var physicsSelected = string.IsNullOrWhiteSpace(fixtures);
        if (!physicsSelected)
            foreach (var fixture in fixtures!.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                physicsSelected |= fixture == typeof(CelestialAreaSimulationTests).FullName;
        var physicsPassed = 0;
        var physicsFailed = 0;
        if (physicsSelected)
        {
            var physics = await CelestialAreaSimulationTests.Run();
            physicsPassed = (int)physics.Attribute("passed")!;
            physicsFailed = (int)physics.Attribute("failed")!;
            report.Add(physics);
        }
        var teleportSelected = string.IsNullOrWhiteSpace(fixtures);
        if (!teleportSelected)
            foreach (var fixture in fixtures!.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                teleportSelected |= fixture == typeof(MovementSystem.ShipTeleportPhysicsTests).FullName;
        if (teleportSelected)
        {
            var teleports = await MovementSystem.ShipTeleportPhysicsTests.Run();
            physicsPassed += (int)teleports.Attribute("passed")!;
            physicsFailed += (int)teleports.Attribute("failed")!;
            report.Add(teleports);
        }
        report.SetAttributeValue("passed", result.PassCount + physicsPassed);
        report.SetAttributeValue("failed", result.FailCount + physicsFailed);
        report.SetAttributeValue("total", result.TotalCount + physicsPassed + physicsFailed);
        report.SetAttributeValue("result", result.FailCount + physicsFailed == 0 ? "Passed" : "Failed");
        File.WriteAllText(reportPath, report.ToString());
        sMPGWM.Scripts.AsteroidSystem.AsteroidPreparation.Shutdown();
        return result.FailCount + physicsFailed == 0 && result.SkipCount == 0 && result.PassCount + physicsPassed > 0 ? 0 : 1;
    }
}

