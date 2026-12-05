using System.Diagnostics;

namespace sMPGWM.Tests;

public sealed class AsteroidNetworkProcessTests
{
    [TestCase(5)]
    [TestCase(10)]
    [Explicit("Builds an isolated project and runs a host, initial client and late joiner.")]
    public async Task PeersInstallIdenticalObstaclesBeforeActivationAndReleaseThem(int players)
    {
        var root = Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "../../../.."));
        var start = new ProcessStartInfo("python")
        {
            WorkingDirectory = root, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
        start.ArgumentList.Add("tools/run_asteroid_slice.py");
        start.ArgumentList.Add("--players");
        start.ArgumentList.Add(players.ToString());
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(20));
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException)
        {
            process.Kill(true);
            await process.WaitForExitAsync();
            throw new AssertionException("Asteroid network process verification timed out.");
        }
        Assert.That(process.ExitCode, Is.Zero, await output + await errors);
    }
}
