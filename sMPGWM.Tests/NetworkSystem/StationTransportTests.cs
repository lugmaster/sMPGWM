using System.Net;
using System.Net.Sockets;
using sMPGWM.Tests.Support;

namespace sMPGWM.Tests.NetworkSystem;

public sealed class StationTransportTests
{
    [Test, Explicit]
    public Task HostAndClientCollectOreAtTheirHulls() => Run("loot");

    [Test, Explicit]
    public Task RemoteThrustersShieldImpactAndHud() => Run("presentation");

    [Test, Explicit]
    public Task OnlyRemoteShooterSelectsFirstOfTwoSimultaneousHits() => Run("first-hit");

    [Test, Explicit]
    public Task RemotePlayerDeploysAndDetonatesOrb() => Run("orb");

    [Test, Explicit]
    public Task RemotePlayerMinesUntilTheShipMoves() => Run("mining");

    [Test, Explicit]
    public Task RemoteWeaponSettingsAndStationFine() => Run("fine");

    [Test, Explicit]
    public Task LanWalletAndStationFineSurviveHostRestoration() => Run("restore");

    [Test, Explicit]
    public Task CompetingPurchasesAndRestocking() => Run("trading");

    [Test, Explicit]
    public Task RejectIncompatibleModifiersThenUpgrade() => Run("upgrading");

    [Test, Explicit]
    public Task CraftingRefundAndPrivateCollection() => Run("crafting");

    [Test, Explicit]
    public Task CloseAndReopenWithTradeInFlight() => Run("closure");

    private static async Task Run(string scenario)
    {
        using var project = new GodotProject();
        project.StageIntegration();
        int port;
        using (var socket = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0)))
            port = ((IPEndPoint)socket.Client.LocalEndPoint!).Port;

        string[] clients = scenario switch
        {
            "crafting" => ["client", "observer"],
            "closure" => ["closer", "trader", "observer"],
            _ => ["client"]
        };
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(4));
        var peers = new List<Task>();
        try
        {
            var server = Start("server");
            peers.Add(server);
            while (!File.Exists(Path.Combine(project.Root, "server.ready")))
            {
                if (server.IsCompleted)
                {
                    await server;
                    Assert.Fail("Host exited before accepting clients.");
                }
                await Task.Delay(50, timeout.Token);
            }
            if (scenario == "restore") peers.Add(RunRestorationClients());
            else foreach (var role in clients) peers.Add(Start(role));
            while (peers.Count > 0)
            {
                var finished = await Task.WhenAny(peers);
                peers.Remove(finished);
                await finished;
            }
        }
        finally
        {
            await timeout.CancelAsync();
            await Task.WhenAll(peers).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            if (scenario == "presentation")
                foreach (var trace in Directory.EnumerateFiles(project.Root, "*.shots"))
                    TestContext.Progress.Write(File.ReadAllText(trace));
        }

        async Task RunRestorationClients()
        {
            await Start("client");
            await Start("fresh");
            await Start("returning", "client");
        }

        async Task Start(string role, string? profile = null)
        {
            var start = project.StartInfo("--headless", "--", typeof(GodotTestRunner).Assembly.Location,
                "transport", scenario, role, port.ToString());
            start.Environment["APPDATA"] = start.Environment["XDG_DATA_HOME"] = Path.Combine(project.Root, profile ?? role);
            var (code, output) = await GodotProject.Run(start, timeout.Token);
            Assert.That(code, Is.Zero, $"{role} failed.\n{output}");
            Assert.That(File.Exists(Path.Combine(project.Root, role + ".passed")), Is.True, output);
        }
    }

    internal static async Task RunPeer(Godot.Node host, string scenario, string role, int port)
    {
        var directory = Godot.ProjectSettings.GlobalizePath("res://");
        await (scenario switch
        {
            "loot" => LootTransportScenario.Run(host, directory, role, port),
            "presentation" => PresentationTransportScenario.Run(host, directory, role, port),
            "first-hit" => FirstHitTransportScenario.Run(host, directory, role, port),
            "orb" => OrbTransportScenario.Run(host, directory, role, port),
            "mining" => MiningTransportScenario.Run(host, directory, role, port),
            "fine" => StationFineTransportScenario.Run(host, directory, role, port),
            "restore" => LanAccountRestorationScenario.Run(host, directory, role, port),
            "trading" => TradingTransportScenario.Run(host, directory, role, port),
            "crafting" => CraftingTransportScenario.Run(host, directory, role, port),
            "upgrading" => UpgradeTransportScenario.Run(host, directory, role, port),
            "closure" => TradingClosureTransportScenario.Run(host, directory, role, port),
            _ => throw new ArgumentException("Unknown station scenario.", nameof(scenario))
        });
        File.WriteAllText(Path.Combine(directory, role + ".passed"), "");
    }
}
