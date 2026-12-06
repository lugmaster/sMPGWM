using GodotAdvancedLogger.addons.godot_advanced_logger.core;
using System;
using System.IO;
using System.Runtime.Loader;
using System.Threading.Tasks;
using Godot;

namespace sMPGWM.Scripts.UtilitySystem.Mocks;

// TEST-SUPPORT-CLASS: VFX-RENDERED-BENCHMARK-HOST-001
// Tests: tools/run_vfx_performance.py
public partial class VfxBenchmarkHost : Node
{
    public override async void _Ready()
    {
        var exitCode = 1;
        try
        {
            var args = OS.GetCmdlineUserArgs();
            var directory = Path.GetDirectoryName(args[0])!;
            var context = AssemblyLoadContext.GetLoadContext(typeof(VfxBenchmarkHost).Assembly)!;
            context.Resolving += (_, name) =>
            {
                var path = Path.Combine(directory, name.Name + ".dll");
                return File.Exists(path) ? context.LoadFromAssemblyPath(path) : null;
            };
            var tests = context.LoadFromAssemblyPath(args[0]);
            exitCode = await (Task<int>)tests.GetType("sMPGWM.Tests.VfxSystem.VfxPerformanceBenchmark")!
                .GetMethod("Run")!.Invoke(null, new object[] { this, args[1], args[2], int.Parse(args[3]), args[4], int.Parse(args[5]) })!;
        }
        catch (Exception exception) { LogManager.Error("Headless scenario failed.", exception, channel: nameof(VfxBenchmarkHost)); }
        GetTree().Quit(exitCode);
    }
}
