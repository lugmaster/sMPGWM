using GodotAdvancedLogger.addons.godot_advanced_logger.core;
using System;
using System.IO;
using System.Runtime.Loader;
using System.Threading.Tasks;
using Godot;

namespace sMPGWM.Scripts.UtilitySystem.Mocks;

/// <summary>Hosts the NUnit integration suite inside the engine, without a test-specific registry.</summary>
// TEST-SUPPORT-CLASS: HEADLESS-HOST-001
// Tests: sMPGWM.Tests.GodotIntegrationTests
// Tests: sMPGWM.Tests.NetworkSystem.StationTransportTests
public partial class HeadlessTestHost : Node
{
    private int _exitCode = 1;

    public override async void _Ready()
    {
        SetProcess(false);
        try
        {
            var args = OS.GetCmdlineUserArgs();
            var assemblyPath = args[0];
            var directory = Path.GetDirectoryName(assemblyPath)!;
            // Share the engine load context so tests use the initialized Godot bindings and the real registry.
            var context = AssemblyLoadContext.GetLoadContext(typeof(HeadlessTestHost).Assembly)!;
            context.Resolving += (_, name) =>
            {
                var path = Path.Combine(directory, name.Name + ".dll");
                return File.Exists(path) ? context.LoadFromAssemblyPath(path) : null;
            };
            var tests = context.LoadFromAssemblyPath(assemblyPath);
            var result = tests.GetType("sMPGWM.Tests.GodotTestRunner")!.GetMethod("Run")!
                .Invoke(null, new object[] { this, args[1..] });
            _exitCode = await (Task<int>)result!;
        }
        catch (Exception exception)
        {
            LogManager.Error("Headless scenario failed.", exception, channel: nameof(HeadlessTestHost));
        }
        SetProcess(true);
    }

    public override void _Process(double delta)
    {
        SetProcess(false);
        // Finalize test-created wrappers after the runner returns and before native bindings shut down.
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GetTree().Quit(_exitCode);
    }
}
