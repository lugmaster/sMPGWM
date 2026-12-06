using GodotAdvancedLogger.addons.godot_advanced_logger.core;
using System;
using System.IO;
using System.Runtime.Loader;
using System.Threading.Tasks;
using Godot;

namespace sMPGWM.Scripts.UtilitySystem.Mocks;

// TEST-SUPPORT-CLASS: INVENTORY-RENDERED-HOST-001
// Tests: tools/run_inventory_preparation.py
public partial class InventoryPreparationBenchmarkHost : Node
{
    public override async void _Ready()
    {
        var exitCode = 1;
        try
        {
            var args = OS.GetCmdlineUserArgs();
            var directory = Path.GetDirectoryName(args[0])!;
            var context = AssemblyLoadContext.GetLoadContext(typeof(InventoryPreparationBenchmarkHost).Assembly)!;
            context.Resolving += (_, name) =>
            {
                var path = Path.Combine(directory, name.Name + ".dll");
                return File.Exists(path) ? context.LoadFromAssemblyPath(path) : null;
            };
            var tests = context.LoadFromAssemblyPath(args[0]);
            var task = (Task<int>)tests.GetType("sMPGWM.Tests.UiSystem.InventoryPreparationPerformanceTests")!
                .GetMethod("Run")!.Invoke(null, new object[] { this, args[1], args[2], args[3] })!;
            exitCode = await task;
        }
        catch (Exception exception) { LogManager.Error("Headless scenario failed.", exception, channel: nameof(InventoryPreparationBenchmarkHost)); }
        GetTree().Quit(exitCode);
    }
}
