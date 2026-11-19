extends SceneTree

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
    world.add_child(camera)
    camera.make_current()
    background = load("res://Scripts/ParallaxSystem/ParallaxMotion.cs").new()
    world.add_child(background)
    if not await wait_for_coverage("initial view"):
        return
    if not await wait_for_detail():
        return
    var deep_space := background.get_node("SpaceBackground/DeepSpace") as Node2D
    var initial_transform := deep_space.transform

    for step in range(120):
        camera.position = Vector2(step * 256, -step * 128)
        camera.force_update_scroll()
        await process_frame
        if not check_limits():
            return
    if not await wait_for_coverage("flight"):
        return
    if deep_space.transform.is_equal_approx(initial_transform):
        fail("Camera flight did not update the parallax transform")
        return

    camera.position = Vector2(-65536, 49152)
    camera.zoom = Vector2(0.5, 0.5)
    root.size = Vector2i(1920, 1080)
    camera.force_update_scroll()
    if not await wait_for_coverage("teleport and zoom"):
        return
    var before_rebase := deep_space.transform
    if not is_equal_approx(before_rebase.x.length(), 0.5):
        fail("Background did not follow camera zoom")
        return

    background.call("SetWorldOrigin", -65536, 49152)
    camera.position = Vector2.ZERO
    camera.force_update_scroll()
    if not await wait_for_coverage("equivalent rebased view"):
        return
    if not deep_space.transform.is_equal_approx(before_rebase):
        fail("Equivalent world-origin rebasing changed the parallax transform")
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

    print("PARALLAX_SMOKE passed: flight, zoom, teleport, rebasing, bounded cache, and session replacement")
    background.queue_free()
    await process_frame
    quit(0)

func wait_for_detail() -> bool:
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
    print("PARALLAX_SMOKE %s: tiles=%s pending=%s texture_bytes=%s" % [
        stage, background.get("ResidentTileCount"), background.get("PendingBakeCount"),
        background.get("CachedTextureBytes")])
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
    push_error(message)
    quit(1)
