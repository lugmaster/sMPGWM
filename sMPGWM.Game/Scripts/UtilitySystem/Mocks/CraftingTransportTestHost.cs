using System;
using System.IO;
using System.Runtime.Loader;
using System.Threading.Tasks;
using Godot;
using GodotAdvancedLogger.addons.godot_advanced_logger.core;

namespace sMPGWM.Scripts.UtilitySystem.Mocks;

// TEST-SUPPORT-CLASS: CRAFTING-TRANSPORT-HOST-001
// Tests: tools/run_crafting_transport.py
public partial class CraftingTransportTestHost : Node
{
    public override async void _Ready()
    {
        var result = 1;
        try
        {
            var args = OS.GetCmdlineUserArgs();
            var directory = Path.GetDirectoryName(args[0])!;
            var context = AssemblyLoadContext.GetLoadContext(typeof(CraftingTransportTestHost).Assembly)!;
            context.Resolving += (_, name) =>
            {
                var path = Path.Combine(directory, name.Name + ".dll");
                return File.Exists(path) ? context.LoadFromAssemblyPath(path) : null;
            };
            var assembly = context.LoadFromAssemblyPath(args[0]);
            result = await (Task<int>)assembly.GetType("sMPGWM.Tests.NetworkSystem.CraftingTransportScenario")!
                .GetMethod("Run")!.Invoke(null, new object[] { this, args[1], args[2], int.Parse(args[3]) })!;
        }
        catch (Exception error) { LogManager.Error("Headless scenario failed.", error, channel: nameof(CraftingTransportTestHost)); }
        GetTree().Quit(result);
    }
}
