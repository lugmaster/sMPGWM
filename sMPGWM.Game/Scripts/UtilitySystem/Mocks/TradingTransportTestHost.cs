using GodotAdvancedLogger.addons.godot_advanced_logger.core;
using System;
using System.IO;
using System.Runtime.Loader;
using System.Threading.Tasks;
using Godot;

namespace sMPGWM.Scripts.UtilitySystem.Mocks;

// TEST-SUPPORT-CLASS: TRADING-TRANSPORT-HOST-001
// Tests: tools/run_trading_transport.py
public partial class TradingTransportTestHost : Node
{
    public override async void _Ready()
    {
        var result = 1;
        try
        {
            var args = OS.GetCmdlineUserArgs();
            var directory = Path.GetDirectoryName(args[0])!;
            var context = AssemblyLoadContext.GetLoadContext(typeof(TradingTransportTestHost).Assembly)!;
            context.Resolving += (_, name) =>
            {
                var path = Path.Combine(directory, name.Name + ".dll");
                return File.Exists(path) ? context.LoadFromAssemblyPath(path) : null;
            };
            var assembly = context.LoadFromAssemblyPath(args[0]);
            var scenario = OS.GetEnvironment("SMPGWM_TRADING_SCENARIO") == "closure"
                ? "TradingClosureTransportScenario" : "TradingTransportScenario";
            result = await (Task<int>)assembly.GetType("sMPGWM.Tests.NetworkSystem." + scenario)!
                .GetMethod("Run")!.Invoke(null, new object[] { this, args[1], args[2], int.Parse(args[3]) })!;
        }
        catch (Exception error) { LogManager.Error("Headless scenario failed.", error, channel: nameof(TradingTransportTestHost)); }
        GetTree().Quit(result);
    }
}
