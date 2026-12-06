using System.Diagnostics;
using System.Text.Json;
using Godot;

namespace sMPGWM.Tests.VfxSystem;

public static class VfxPerformanceBenchmark
{
    public static async Task<int> Run(Node host, string output, string mode, int players, string scenario, int measuredFrames)
    {
        if (DisplayServer.GetName() == "headless") throw new InvalidOperationException("Rendered benchmark requires a real rendering driver.");
        if (measuredFrames < 60) throw new ArgumentOutOfRangeException(nameof(measuredFrames));
        Engine.MaxFps = 60;
        DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
        var root = new Node2D();
        host.AddChild(root);
        var nodeAdds = 0;
        var nodeRemoves = 0;
        void Added(Node node) { nodeAdds++; }
        void Removed(Node node) { nodeRemoves++; }
        host.GetTree().NodeAdded += Added;
        host.GetTree().NodeRemoved += Removed;
        var setup = Stopwatch.GetTimestamp();
        var setupBytes = GC.GetAllocatedBytesForCurrentThread();
        var workload = new VfxBenchmarkWorkload(root, mode, players, scenario);
        var preparationMs = Stopwatch.GetElapsedTime(setup).TotalMilliseconds;
        var preparationBytes = GC.GetAllocatedBytesForCurrentThread() - setupBytes;
        var preparationNodes = nodeAdds;
        var firstUse = Stopwatch.GetTimestamp();
        workload.Step(6);
        var firstUseMs = Stopwatch.GetElapsedTime(firstUse).TotalMilliseconds;
        const int warmupFrames = 120;
        for (var tick = 7; tick < warmupFrames + 7; tick++)
        {
            workload.Step(tick);
            await host.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        }
        var cpu = new double[measuredFrames];
        var frameTimes = new double[measuredFrames];
        var engineProcess = new double[measuredFrames];
        var drawCalls = new double[measuredFrames];
        var memoryBefore = GC.GetTotalMemory(false);
        var nativeBefore = OS.GetStaticMemoryUsage();
        var gen0 = GC.CollectionCount(0); var gen1 = GC.CollectionCount(1); var gen2 = GC.CollectionCount(2);
        var addsBefore = nodeAdds; var removesBefore = nodeRemoves;
        var spawnedBefore = workload.Spawned;
        long measuredBytes = 0;
        var previous = Stopwatch.GetTimestamp();
        for (var frame = 0; frame < measuredFrames; frame++)
        {
            var bytes = GC.GetAllocatedBytesForCurrentThread();
            var start = Stopwatch.GetTimestamp();
            workload.Step(warmupFrames + 7 + frame);
            cpu[frame] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            measuredBytes += GC.GetAllocatedBytesForCurrentThread() - bytes;
            await host.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            var now = Stopwatch.GetTimestamp();
            frameTimes[frame] = (now - previous) * 1000d / Stopwatch.Frequency;
            previous = now;
            engineProcess[frame] = Performance.GetMonitor(Performance.Monitor.TimeProcess) * 1000;
            drawCalls[frame] = Performance.GetMonitor(Performance.Monitor.RenderTotalDrawCallsInFrame);
        }
        var measuredAdds = nodeAdds - addsBefore;
        var measuredRemoves = nodeRemoves - removesBefore;
        var memoryAfter = GC.GetTotalMemory(false);
        var nativeAfter = OS.GetStaticMemoryUsage();
        var drops = workload.Drops;
        var result = new
        {
            mode, scenario, players, build = "Release", warmup_frames = warmupFrames, measured_frames = measuredFrames,
            renderer = RenderingServer.GetCurrentRenderingMethod(), driver = RenderingServer.GetCurrentRenderingDriverName(),
            adapter = RenderingServer.GetVideoAdapterName(), cpu = OS.GetProcessorName(), godot = Engine.GetVersionInfo().ToString(),
            resolution = host.GetViewport().GetVisibleRect().Size.ToString(), fps_cap = Engine.MaxFps,
            preparation_ms = preparationMs, preparation_managed_bytes = preparationBytes, preparation_nodes = preparationNodes,
            first_use_ms = firstUseMs, managed_bytes_in_vfx_step = measuredBytes,
            created_nodes = measuredAdds, removed_nodes = measuredRemoves,
            displayed_effects_requested = workload.Spawned - spawnedBefore, drops,
            managed_memory_before = memoryBefore, managed_memory_after = memoryAfter,
            native_static_memory_before = nativeBefore, native_static_memory_after = nativeAfter,
            gc = new[] { GC.CollectionCount(0) - gen0, GC.CollectionCount(1) - gen1, GC.CollectionCount(2) - gen2 },
            vfx_cpu_ms = Summarize(cpu), frame_ms = Summarize(frameTimes), engine_process_ms = Summarize(engineProcess),
            draw_calls = Summarize(drawCalls), raw_cpu_ms = cpu, raw_frame_ms = frameTimes,
            limitations = "Focused deterministic rendered workload; frame timings include async harness and 60 FPS pacing. CPU scope includes all effect scheduling/update/lifecycle calls; deferred native deletion is covered by rendered frames. This is not a multiplayer/network cadence measurement."
        };
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        await File.WriteAllTextAsync(output, JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }));
        host.GetTree().NodeAdded -= Added;
        host.GetTree().NodeRemoved -= Removed;
        root.QueueFree();
        if (drops != 0) throw new InvalidOperationException("Benchmark invalid: effects dropped.");
        if (mode == "pooled" && (measuredBytes != 0 || measuredAdds != 0 || measuredRemoves != 0))
            throw new InvalidOperationException("Warmed pooled playback allocated or changed scene-tree nodes.");
        return 0;
    }

    private static object Summarize(double[] samples)
    {
        var sorted = (double[])samples.Clone();
        Array.Sort(sorted);
        var total = 0d;
        foreach (var value in sorted) total += value;
        double Percentile(double percent) => sorted[Math.Min(sorted.Length - 1, (int)Math.Ceiling(sorted.Length * percent) - 1)];
        return new { mean = total / sorted.Length, p50 = Percentile(.5), p95 = Percentile(.95), p99 = Percentile(.99), max = sorted[^1] };
    }
}
