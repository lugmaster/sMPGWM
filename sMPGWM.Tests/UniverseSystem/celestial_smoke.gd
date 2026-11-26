extends SceneTree

var fixture: Node
var presenter: Node
var camera: Camera2D

func _initialize() -> void:
    run.call_deferred()

func run() -> void:
    root.size = Vector2i(1280, 720)
    camera = Camera2D.new()
    root.add_child(camera)
    camera.make_current()
    fixture = load("res://Scripts/UniverseSystem/CelestialSmokeFixture.cs").new()
    root.add_child(fixture)
    presenter = fixture.get_node("Presenter")
    var bodies: int = fixture.call("BodyCount")
    for index in range(bodies):
        camera.position = fixture.call("BodyPosition", index)
        camera.force_update_scroll()
        if not await wait_for_coverage():
            return
        var sprite: Sprite2D = null
        var deadline := Time.get_ticks_msec() + 30000
        while sprite == null:
            sprite = presenter.get_node("CelestialBackground/Bodies").get_node_or_null("Body%d" % index)
            if Time.get_ticks_msec() > deadline:
                fail("Body texture was not prepared: %d" % index)
                return
            await process_frame
        await RenderingServer.frame_post_draw
        var found_pixels := false
        var image: Image = sprite.texture.get_image()
        for y in range(0, image.get_height(), 16):
            for x in range(0, image.get_width(), 16):
                if image.get_pixel(x, y).a > 0.01:
                    found_pixels = true
                    break
            if found_pixels:
                break
        if not found_pixels:
            fail("No rendered celestial pixels at body %d" % index)
            return

    camera.position = fixture.call("BodyPosition", 1)
    camera.force_update_scroll()
    if not await wait_for_coverage():
        return
    for argument in OS.get_cmdline_user_args():
        if argument.begins_with("--capture="):
            await RenderingServer.frame_post_draw
            if root.get_texture().get_image().save_png(argument.trim_prefix("--capture=")) != OK:
                fail("Screenshot save failed")
                return

    camera.position.x = (floor(camera.position.x / 16384.0) + 1) * 16384.0 - 1000.0
    camera.force_update_scroll()
    if not await wait_for_coverage():
        return
    for step in range(180):
        camera.position += Vector2(700.0 / 60.0, 0)
        camera.force_update_scroll()
        await process_frame
        if not check_limits():
            return
    if not await wait_for_coverage():
        return

    fixture.queue_free()
    await process_frame
    print("CELESTIAL_SMOKE passed: %d bodies rendered, bounded cache, flight, release" % bodies)
    quit(0)

func wait_for_coverage() -> bool:
    await process_frame
    await process_frame
    var deadline := Time.get_ticks_msec() + 30000
    while not presenter.get("IsCoverageReady"):
        if Time.get_ticks_msec() > deadline:
            fail("Celestial coverage timed out")
            return false
        if not check_limits():
            return false
        await process_frame
    await RenderingServer.frame_post_draw
    return check_limits()

func check_limits() -> bool:
    if presenter.get("CachedTextureBytes") > 64 * 1024 * 1024 or presenter.get("PendingBakeCount") > 1:
        fail("Celestial cache exceeded its budget")
        return false
    return true

func fail(message: String) -> void:
    push_error(message)
    quit(1)
