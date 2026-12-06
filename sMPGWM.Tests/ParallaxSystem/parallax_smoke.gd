extends SceneTree

const Log = preload("res://addons/godot_advanced_logger/gdscript/GodotLogger.gd")

var background: Node2D
var camera: Camera2D
var world: Node2D

func _initialize() -> void:
    run.call_deferred()

func run() -> void:
    root.size = Vector2i(1280, 720)
    world = Node2D.new()
    root.add_child(world)
    camera = Camera2D.new()
    camera.ignore_rotation = false
    camera.rotation = 0.4
    world.add_child(camera)
    camera.make_current()
    background = load("res://Scripts/ParallaxSystem/ParallaxMotion.cs").new()
    world.add_child(background)
    if not await wait_for_coverage("initial view"):
        return
    if not await wait_for_detail():
        return
    var views: Array[Node2D] = []
    for child in background.get_children():
        if child is CanvasLayer and child.visible:
            var tiles := child.get_node_or_null("Tiles") as Node2D
            if tiles != null:
                if not tiles is Parallax2D or tiles.repeat_size != Vector2.ZERO:
                    fail("Background tiles must use native parallax without repetition")
                    return
                views.append(tiles)

    for step in range(120):
        camera.position = Vector2(step * 256, -step * 128)
        camera.force_update_scroll()
        await process_frame
        if not check_limits():
            return
    if not await wait_for_coverage("flight"):
        return

    camera.position = Vector2(-65536, 49152)
    camera.zoom = Vector2(0.5, 0.5)
    camera.rotation = 0
    root.size = Vector2i(1920, 1080)
    camera.force_update_scroll()
    if not await wait_for_coverage("teleport and zoom"):
        return
    var before_rebase: Array[Transform2D] = []
    for view in views:
        before_rebase.append(view.get_global_transform_with_canvas())
        if not is_equal_approx(view.get_global_transform_with_canvas().x.length(), 0.5):
            fail("Background layer %s did not follow camera zoom" % view.get_parent().name)
            return

    background.call("SetWorldOrigin", -65536, 49152)
    camera.position = Vector2.ZERO
    camera.force_update_scroll()
    if not await wait_for_coverage("equivalent rebased view"):
        return
    for index in range(views.size()):
        var after_rebase := views[index].get_global_transform_with_canvas()
        if after_rebase.origin.distance_to(before_rebase[index].origin) > 0.02 or not after_rebase.x.is_equal_approx(before_rebase[index].x) or not after_rebase.y.is_equal_approx(before_rebase[index].y):
            fail("Equivalent world-origin rebasing changed layer %s" % views[index].get_parent().name)
            return

    camera.position = Vector2(32768, 32768)
    camera.force_update_scroll()
    await process_frame
    background.queue_free()
    await process_frame
    background = load("res://Scripts/ParallaxSystem/ParallaxMotion.cs").new()
    world.add_child(background)
    if not await wait_for_coverage("replacement session"):
        return

    for argument in OS.get_cmdline_user_args():
        if argument.begins_with("--capture="):
            await RenderingServer.frame_post_draw
            var screenshot := root.get_texture().get_image()
            var result := screenshot.save_png(argument.trim_prefix("--capture="))
            if result != OK:
                fail("Screenshot save failed: %d" % result)
                return

    Log.info("PARALLAX_SMOKE passed: native scrolling, flight, zoom, rotation, teleport, rebasing, bounded cache, and session replacement", {}, "parallax_smoke")
    background.queue_free()
    await process_frame
    quit(0)

func wait_for_detail() -> bool:
    if int(background.get("ResidentTileCount")) == 0:
        return true
    var deadline := Time.get_ticks_msec() + 20000
    while int(background.get("CachedTextureBytes")) <= 256 * 1024:
        if Time.get_ticks_msec() >= deadline:
            fail("Background never installed worker-baked detail textures")
            return false
        await create_timer(0.01).timeout
    return true

func wait_for_coverage(stage: String) -> bool:
    await process_frame
    await process_frame
    var deadline := Time.get_ticks_msec() + 20000
    while not background.get("IsCoverageReady"):
        if Time.get_ticks_msec() >= deadline:
            fail("Coverage timed out during %s" % stage)
            return false
        if not check_limits():
            return false
        await create_timer(0.01).timeout
    Log.info("PARALLAX_SMOKE %s: tiles=%s pending=%s texture_bytes=%s" % [
        stage, background.get("ResidentTileCount"), background.get("PendingBakeCount"),
        background.get("CachedTextureBytes")], {}, "parallax_smoke")
    return check_limits()

func check_limits() -> bool:
    var resident: int = background.get("ResidentTileCount")
    var pending: int = background.get("PendingBakeCount")
    var texture_bytes: int = background.get("CachedTextureBytes")
    if resident < 0 or resident > 384 or pending < 0 or pending > 2 or texture_bytes < 0 or texture_bytes > 128 * 1024 * 1024:
        fail("Background exceeded configured default limits: %d tiles, %d bakes, %d bytes" % [resident, pending, texture_bytes])
        return false
    return true

func fail(message: String) -> void:
    Log.error(message, {}, "parallax_smoke")
    quit(1)
