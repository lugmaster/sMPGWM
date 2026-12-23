using System.Diagnostics;
using Godot;

namespace sMPGWM.Tests;

internal sealed class CombatFrameProbe : IDisposable
{
    private readonly Rid _viewport;
    private readonly long _initialCanvasPipelines;
    private long _firstCanvasPipelines;
    private long _preDraw, _postDraw, _previousPostDraw;
    internal readonly double[] FrameIntervals, BeforeDraw, Draw, AfterDraw, Setup, Cpu, Gpu;
    internal readonly int[] CanvasDraws;
    internal int FirstMeasurement { get; private set; } = -1;
    private static long CanvasPipelines => (long)RenderingServer.GetRenderingInfo(
        RenderingServer.RenderingInfo.PipelineCompilationsCanvas);

    internal CombatFrameProbe(Viewport viewport, int frames)
    {
        _viewport = viewport.GetViewportRid();
        FrameIntervals = new double[frames];
        BeforeDraw = new double[frames];
        Draw = new double[frames];
        AfterDraw = new double[frames];
        Setup = new double[frames];
        Cpu = new double[frames];
        Gpu = new double[frames];
        CanvasDraws = new int[frames];
        _initialCanvasPipelines = CanvasPipelines;
        RenderingServer.ViewportSetMeasureRenderTime(_viewport, true);
        RenderingServer.FramePreDraw += OnPreDraw;
        RenderingServer.FramePostDraw += OnPostDraw;
    }

    private void OnPreDraw() => _preDraw = Stopwatch.GetTimestamp();
    private void OnPostDraw() => _postDraw = Stopwatch.GetTimestamp();

    internal void Record(int frame, long start, long submitted, long nextProcess)
    {
        if (_preDraw < submitted || _postDraw < _preDraw || nextProcess < _postDraw)
            throw new InvalidOperationException($"Missing or unordered render events for combat frame {frame}.");
        FrameIntervals[frame] = Stopwatch.GetElapsedTime(frame == 0 ? start : _previousPostDraw, _postDraw).TotalMilliseconds;
        BeforeDraw[frame] = Stopwatch.GetElapsedTime(submitted, _preDraw).TotalMilliseconds;
        Draw[frame] = Stopwatch.GetElapsedTime(_preDraw, _postDraw).TotalMilliseconds;
        AfterDraw[frame] = Stopwatch.GetElapsedTime(_postDraw, nextProcess).TotalMilliseconds;
        _previousPostDraw = _postDraw;
        if (frame == 0) _firstCanvasPipelines = CanvasPipelines;
        CanvasDraws[frame] = (int)RenderingServer.ViewportGetRenderInfo(_viewport,
            RenderingServer.ViewportRenderInfoType.Canvas, RenderingServer.ViewportRenderInfo.DrawCallsInFrame);
        Setup[frame] = RenderingServer.GetFrameSetupTimeCpu();

        // Viewport timestamps arrive after buffered frames. Never stall the GPU to fetch them.
        Cpu[frame] = RenderingServer.ViewportGetMeasuredRenderTimeCpu(_viewport);
        Gpu[frame] = RenderingServer.ViewportGetMeasuredRenderTimeGpu(_viewport);
        if (FirstMeasurement < 0 && Cpu[frame] > 0) FirstMeasurement = frame;
    }

    internal string CanvasSummary()
    {
        Array.Sort(CanvasDraws, 1, CanvasDraws.Length - 1);
        return $"Canvas draws first {CanvasDraws[0]}, subsequent p50 {CanvasDraws[CanvasDraws.Length / 2]}, " +
            $"p95 {CanvasDraws[CanvasDraws.Length * 95 / 100]}, canvas pipeline compilations " +
            $"first {_firstCanvasPipelines - _initialCanvasPipelines}, subsequent {CanvasPipelines - _firstCanvasPipelines}";
    }

    public void Dispose()
    {
        RenderingServer.FramePreDraw -= OnPreDraw;
        RenderingServer.FramePostDraw -= OnPostDraw;
        RenderingServer.ViewportSetMeasureRenderTime(_viewport, false);
    }
}
