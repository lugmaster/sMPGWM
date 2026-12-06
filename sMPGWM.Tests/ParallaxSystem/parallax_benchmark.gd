extends SceneTree

const Log = preload("res://addons/godot_advanced_logger/gdscript/GodotLogger.gd")

var sample_count := 240
var build_configuration := "Debug"
var output_directory := "res://measurements"
var background: Node2D
var camera: Camera2D
var world: Node2D
var report: Dictionary = {}
var scenarios: Array[Dictionary] = []

func _initialize() -> void:
    run.call_deferred()

func run() -> void:
    for argument in OS.get_cmdline_user_args():
        if argument.begins_with("--samples="):
            sample_count = int(argument.trim_prefix("--samples="))
        elif argument.begins_with("--output=" ):
            output_directory = argument.trim_prefix("--output=")
        elif argument.begins_with("--build="):
            build_configuration = argument.trim_prefix("--build=")
    DirAccess.make_dir_recursive_absolute(output_directory)
    Engine.max_fps = 60
    DisplayServer.window_set_vsync_mode(DisplayServer.VSYNC_DISABLED)
    RenderingServer.viewport_set_measure_render_time(root.get_viewport_rid(), true)
    report = {
        "engine": Engine.get_version_info()["string"],
        "adapter": RenderingServer.get_video_adapter_name(),
        "driver": RenderingServer.get_current_rendering_driver_name(),
        "renderer": RenderingServer.get_current_rendering_method(),
        "cpu": OS.get_processor_name(),
        "frame_cap": Engine.max_fps,
        "build": build_configuration,
        "scope": "Isolated background only; no gameplay or networking; one run per phase"
    }
    Log.info(str("PARALLAX_BENCH hardware: ") + str(JSON.stringify(report)), {}, "parallax_benchmark")
    world = Node2D.new()
    root.add_child(world)
    camera = Camera2D.new()
    world.add_child(camera)
    camera.make_current()
    for dimensions in [Vector2i(1920, 1080), Vector2i(2560, 1440)]:
        if is_instance_valid(background):
            background.queue_free()
            await process_frame
        background = null
        root.size = dimensions
        DisplayServer.window_set_size(dimensions)
        camera.position = Vector2.ZERO
        camera.zoom = Vector2.ONE
        camera.force_update_scroll()
        await warm_frames(60)
        await measure("baseline", dimensions, 0)
        var initialized_at := Time.get_ticks_usec()
        background = load("res://Scripts/ParallaxSystem/ParallaxMotion.cs").new()
        world.add_child(background)
        Log.info(str("PARALLAX_BENCH coarse_startup_ms: ") + str((Time.get_ticks_usec() - initialized_at) / 1000.0), {}, "parallax_benchmark")
        if not await settle():
            return
        await warm_frames(60)
        await measure("stationary", dimensions, 0)
        await RenderingServer.frame_post_draw
        var capture := output_directory.path_join("parallax_%dx%d.png" % [dimensions.x, dimensions.y])
        var screenshot := root.get_texture().get_image()
        if screenshot.save_png(capture) != OK:
            Log.error("Could not save benchmark capture", {}, "parallax_benchmark")
            quit(1)
            return
        await measure("panning", dimensions, 1)
        await measure("zooming", dimensions, 2)
    report["scenarios"] = scenarios
    var file := FileAccess.open(output_directory.path_join("parallax_benchmark.json"), FileAccess.WRITE)
    file.store_string(JSON.stringify(report, "  "))
    file.close()
    background.queue_free()
    await process_frame
    Log.info("PARALLAX_BENCH passed", {}, "parallax_benchmark")
    quit(0)

func warm_frames(count: int) -> void:
    for index in range(count):
        await process_frame

func settle() -> bool:
    var deadline := Time.get_ticks_msec() + 30000
    var stable_frames := 0
    while stable_frames < 10:
        await process_frame
        if Time.get_ticks_msec() >= deadline:
            Log.error("Background did not settle before benchmark", {}, "parallax_benchmark")
            quit(1)
            return false
        if background.get("IsCoverageReady") and background.get("PendingBakeCount") == 0:
            stable_frames += 1
        else:
            stable_frames = 0
    return true

func measure(label: String, dimensions: Vector2i, motion: int) -> void:
    var frame_ms: Array[float] = []
    var cpu_ms: Array[float] = []
    var gpu_ms: Array[float] = []
    var max_pending := 0
    var max_resident := 0
    var max_bytes := 0
    var max_draw_calls := 0
    var uncovered_frames := 0
    await process_frame
    await RenderingServer.frame_post_draw
    var previous_tick := Time.get_ticks_usec()
    for index in range(sample_count):
        await process_frame
        if motion == 1:
            camera.position += Vector2(32, 12)
        elif motion == 2:
            var scale := lerpf(1.0, 0.5, float(index) / maxf(1.0, sample_count - 1))
            camera.zoom = Vector2(scale, scale)
        camera.force_update_scroll()
        await RenderingServer.frame_post_draw
        var now := Time.get_ticks_usec()
        frame_ms.append((now - previous_tick) / 1000.0)
        previous_tick = now
        cpu_ms.append(RenderingServer.viewport_get_measured_render_time_cpu(root.get_viewport_rid()) + RenderingServer.get_frame_setup_time_cpu())
        gpu_ms.append(RenderingServer.viewport_get_measured_render_time_gpu(root.get_viewport_rid()))
        max_draw_calls = maxi(max_draw_calls, int(Performance.get_monitor(Performance.RENDER_TOTAL_DRAW_CALLS_IN_FRAME)))
        if is_instance_valid(background):
            max_pending = maxi(max_pending, int(background.get("PendingBakeCount")))
            max_resident = maxi(max_resident, int(background.get("ResidentTileCount")))
            max_bytes = maxi(max_bytes, int(background.get("CachedTextureBytes")))
            if not background.get("IsCoverageReady"):
                uncovered_frames += 1
    var result := {
        "phase": label, "width": dimensions.x, "height": dimensions.y,
        "samples": sample_count, "frame_ms": summarize(frame_ms),
        "render_cpu_plus_setup_ms": summarize(cpu_ms), "render_gpu_ms": summarize(gpu_ms),
        "max_draw_calls": max_draw_calls,
        "max_pending": max_pending, "max_resident_tiles": max_resident,
        "max_cached_texture_bytes": max_bytes, "retained_previous_view_frames": uncovered_frames
    }
    scenarios.append(result)
    Log.info(str("PARALLAX_BENCH ") + str(JSON.stringify(result)), {}, "parallax_benchmark")

func summarize(values: Array[float]) -> Dictionary:
    var total := 0.0
    for value in values:
        total += value
    values.sort()
    return {"mean": total / values.size(), "p95": values[int(ceil(values.size() * 0.95)) - 1],
        "p99": values[int(ceil(values.size() * 0.99)) - 1], "max": values.back()}
