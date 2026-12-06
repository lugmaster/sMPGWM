extends SceneTree

const Log = preload("res://addons/godot_advanced_logger/gdscript/GodotLogger.gd")

var output_directory := "res://measurements"
var travel_samples := 1800
var cruise_speed := 500.0
var startup_delay := 0.0
var background: Node2D
var camera: Camera2D
var world: Node2D
var update_method := ""
var scenarios: Array[Dictionary] = []

func _initialize() -> void:
    run.call_deferred()

func run() -> void:
    for argument in OS.get_cmdline_user_args():
        if argument.begins_with("--output="):
            output_directory = argument.trim_prefix("--output=")
        elif argument.begins_with("--samples="):
            travel_samples = int(argument.trim_prefix("--samples="))
        elif argument.begins_with("--speed="):
            cruise_speed = float(argument.trim_prefix("--speed="))
        elif argument.begins_with("--startup-delay="):
            startup_delay = float(argument.trim_prefix("--startup-delay="))
    DirAccess.make_dir_recursive_absolute(output_directory)
    Engine.max_fps = 60
    DisplayServer.window_set_vsync_mode(DisplayServer.VSYNC_DISABLED)
    root.size = Vector2i(2560, 1440)
    RenderingServer.viewport_set_measure_render_time(root.get_viewport_rid(), true)
    if startup_delay > 0:
        await create_timer(startup_delay).timeout
    world = Node2D.new()
    root.add_child(world)
    camera = Camera2D.new()
    world.add_child(camera)
    camera.make_current()
    camera.force_update_scroll()
    await measure("disabled_baseline", 240, cruise_speed)
    camera.position = Vector2.ZERO
    camera.force_update_scroll()
    background = load("res://Scripts/ParallaxSystem/ParallaxMotion.cs").new()
    world.add_child(background)
    background.set_process(false)
    for method in ["_Process", "_process"]:
        if background.has_method(method):
            update_method = method
            break
    if update_method.is_empty():
        Log.error("No explicit background process binding", {}, "parallax_travel_benchmark")
        quit(1)
        return
    Log.info(str("PARALLAX_TRAVEL process_method=") + str(update_method), {}, "parallax_travel_benchmark")
    await measure("afterburner_cold", travel_samples * 2, cruise_speed)
    await measure("fast_cold_cache_pressure", travel_samples, cruise_speed * 4)
    await measure("reverse", travel_samples, -cruise_speed * 4)
    var report := {
        "engine": Engine.get_version_info()["string"], "adapter": RenderingServer.get_video_adapter_name(),
        "cpu": OS.get_processor_name(), "driver": RenderingServer.get_current_rendering_driver_name(),
        "width": root.size.x, "height": root.size.y, "frame_cap": Engine.max_fps,
        "scope": "Isolated rendering; background _Process invoked once per frame for direct timing; no ship simulation",
        "scenarios": scenarios
    }
    var file := FileAccess.open(output_directory.path_join("parallax_travel.json"), FileAccess.WRITE)
    file.store_string(JSON.stringify(report, "  "))
    file.close()
    background.queue_free()
    await process_frame
    Log.info("PARALLAX_TRAVEL passed", {}, "parallax_travel_benchmark")
    quit(0)

func measure(label: String, samples: int, speed: float) -> void:
    var intervals: Array[float] = []
    var background_ms: Array[float] = []
    var gpu_ms: Array[float] = []
    var held := 0
    var max_pending := 0
    var max_resident := 0
    var max_bytes := 0
    var raw_rows := PackedStringArray(["frame,frame_ms,background_ms,gpu_ms,coverage_ready,pending,resident,texture_bytes,x,y"])
    await process_frame
    await RenderingServer.frame_post_draw
    var previous := Time.get_ticks_usec()
    for frame in range(samples):
        await process_frame
        camera.position += Vector2(speed / 60.0, speed / 180.0)
        camera.force_update_scroll()
        var ready := true
        var pending := 0
        var resident := 0
        var bytes := 0
        var elapsed := 0.0
        if is_instance_valid(background):
            var started := Time.get_ticks_usec()
            background.call(update_method, 1.0 / 60.0)
            elapsed = (Time.get_ticks_usec() - started) / 1000.0
            ready = background.get("IsCoverageReady")
            pending = background.get("PendingBakeCount")
            resident = background.get("ResidentTileCount")
            bytes = background.get("CachedTextureBytes")
            if not ready:
                held += 1
        await RenderingServer.frame_post_draw
        var now := Time.get_ticks_usec()
        var interval := (now - previous) / 1000.0
        previous = now
        var gpu := RenderingServer.viewport_get_measured_render_time_gpu(root.get_viewport_rid())
        intervals.append(interval)
        background_ms.append(elapsed)
        gpu_ms.append(gpu)
        max_pending = maxi(max_pending, pending)
        max_resident = maxi(max_resident, resident)
        max_bytes = maxi(max_bytes, bytes)
        raw_rows.append("%d,%.3f,%.3f,%.3f,%d,%d,%d,%d,%.3f,%.3f" % [frame, interval, elapsed, gpu, int(ready), pending, resident, bytes, camera.position.x, camera.position.y])
    var file := FileAccess.open(output_directory.path_join(label + ".csv"), FileAccess.WRITE)
    file.store_string("\n".join(raw_rows))
    file.close()
    var result := {"phase": label, "samples": samples, "horizontal_speed": speed,
        "frame_ms": summarize(intervals), "background_process_ms": summarize(background_ms),
        "gpu_ms": summarize(gpu_ms), "held_frames": held,
        "max_pending": max_pending, "max_resident": max_resident, "max_texture_bytes": max_bytes}
    scenarios.append(result)
    Log.info(str("PARALLAX_TRAVEL ") + str(JSON.stringify(result)), {}, "parallax_travel_benchmark")

func summarize(values: Array[float]) -> Dictionary:
    var total := 0.0
    for value in values:
        total += value
    values.sort()
    return {"mean": total / values.size(), "p95": values[int(ceil(values.size() * 0.95)) - 1],
        "p99": values[int(ceil(values.size() * 0.99)) - 1], "max": values.back()}

