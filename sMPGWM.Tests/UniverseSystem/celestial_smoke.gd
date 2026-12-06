extends SceneTree

const Log = preload("res://addons/godot_advanced_logger/gdscript/GodotLogger.gd")

var fixture: Node
var presenter: Node
var camera: Camera2D
var parallax: Parallax2D
var checked_bodies := 0

func _initialize() -> void:
    run.call_deferred()

func run() -> void:
    # TEMPORARY-TEST: CELESTIAL-TEXTURE-EXPORT-002
    # Remove overlap_directory/overlap_metadata and their export blocks once universe settings are stable.
    var overlap_directory := ""
    var overlap_metadata: FileAccess = null
    for argument in OS.get_cmdline_user_args():
        if argument.begins_with("--overlap-textures="):
            overlap_directory = argument.trim_prefix("--overlap-textures=")
            if not overlap_directory.is_absolute_path() or not DirAccess.dir_exists_absolute(overlap_directory):
                fail("Overlap texture export directory must be an existing absolute path")
                return
            overlap_metadata = FileAccess.open(overlap_directory.path_join("bodies.csv"), FileAccess.WRITE)
            if overlap_metadata == null:
                fail("Overlap metadata file could not be opened")
                return
            overlap_metadata.store_csv_line(PackedStringArray(["id", "x", "y", "radius", "resolution"]))
    root.size = Vector2i(1280, 720)
    camera = Camera2D.new()
    camera.ignore_rotation = false
    root.add_child(camera)
    camera.make_current()
    fixture = load("res://Scripts/UniverseSystem/CelestialSmokeFixture.cs").new()
    root.add_child(fixture)
    presenter = fixture.get_node("Presenter")
    parallax = presenter.get_node("CelestialBackground/Bodies")
    if parallax.repeat_size != Vector2.ZERO:
        fail("Unique celestial objects must not repeat")
        return
    var bodies: int = fixture.call("BodyCount")
    camera.position = fixture.call("SpawnPosition")
    camera.force_update_scroll()
    if not await wait_for_coverage():
        return
    if not check_body(fixture.call("SpawnBodyId")):
        return
    if not await check_spawn_pixels():
        return
    for argument in OS.get_cmdline_user_args():
        if argument.begins_with("--capture="):
            var spawn_capture := argument.trim_prefix("--capture=").get_basename() + "-spawn.png"
            if root.get_texture().get_image().save_png(spawn_capture) != OK:
                fail("Spawn screenshot save failed")
                return
    Log.info("CELESTIAL_SPAWN visible at generated gameplay spawn: %s" % camera.position, {}, "celestial_smoke")
    for index in range(bodies):
        camera.position = fixture.call("BodyPosition", index)
        camera.force_update_scroll()
        if not await wait_for_coverage():
            return
        if not check_body(index, true):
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
        if overlap_metadata != null:
            if image.save_png(overlap_directory.path_join("body-%d.png" % index)) != OK:
                fail("Overlap texture export failed for body %d" % index)
                return
            var body_position: Vector2 = fixture.call("BodyPosition", index)
            var body_radius: float = fixture.call("BodyRadius", index)
            overlap_metadata.store_csv_line(PackedStringArray([str(index), String.num(body_position.x, 9),
                String.num(body_position.y, 9), String.num(body_radius, 9), str(image.get_width())]))
            if overlap_metadata.get_error() != OK:
                fail("Overlap metadata write failed for body %d" % index)
                return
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

    if overlap_metadata != null:
        overlap_metadata.flush()
        if overlap_metadata.get_error() != OK:
            fail("Overlap metadata flush failed")
            return
        overlap_metadata.close()

    # Exercise the real camera and unchanged celestial positions through every presentation basis.
    var spawn_id: int = fixture.call("SpawnBodyId")
    var coordinate: Vector2 = fixture.call("BodyPosition", spawn_id)
    for viewport_size in [Vector2i(1280, 720), Vector2i(960, 640)]:
        root.size = viewport_size
        for zoom in [Vector2.ONE, Vector2(0.5, 0.5), Vector2(1.5, 0.8)]:
            for angle in [0.0, 0.7]:
                camera.position = coordinate
                camera.zoom = zoom
                camera.rotation = angle
                camera.force_update_scroll()
                if not await wait_for_coverage() or not check_body(spawn_id, true):
                    return
                var before := body_sprite(spawn_id).get_global_transform_with_canvas().origin
                var basis := root.canvas_transform
                var delta := Vector2(1024, -512)
                camera.position += delta
                camera.force_update_scroll()
                if not await wait_for_coverage() or not check_body(spawn_id):
                    return
                var actual := body_sprite(spawn_id).get_global_transform_with_canvas().origin - before
                var expected := basis.basis_xform(-parallax.scroll_scale * delta)
                if actual.distance_to(expected) > 0.3:
                    fail("Celestial displacement differs from -k * real camera delta: %s versus %s" % [actual, expected])
                    return

    root.size = Vector2i(1280, 720)
    camera.zoom = Vector2.ONE
    camera.rotation = 0
    var radius: float = fixture.call("BodyRadius", spawn_id)
    for edge_offset in [-4.0, 4.0, -4.0]:
        camera.position = coordinate + Vector2((640.0 + radius + edge_offset) / parallax.scroll_scale.x, 0)
        camera.force_update_scroll()
        if not await wait_for_coverage():
            return
        var edge_sprite := body_sprite(spawn_id)
        if edge_offset < 0:
            if not check_body(spawn_id):
                return
        elif edge_sprite != null and edge_sprite.visible:
            fail("Body remains visible beyond its projected sprite boundary")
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
    Log.info("CELESTIAL_SMOKE passed: %d bodies rendered, %d geometry checks, generated spawn, zoom, rotation, resize, bounded cache, flight, release" % [bodies, checked_bodies], {}, "celestial_smoke")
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
    var maps_ready: bool = presenter.get("AreMapTexturesReady")
    var maximum_pending := 1 if maps_ready else 5
    if presenter.get("CachedTextureBytes") > fixture.call("TextureBudgetBytes") or presenter.get("PendingBakeCount") > maximum_pending:
        fail("Celestial cache exceeded its budget")
        return false
    if maps_ready:
        var thumbnail_resolution := 64 if fixture.call("BodyCount") <= 1024 else 32
        var expected_map_bytes: int = fixture.call("BodyCount") * thumbnail_resolution * thumbnail_resolution * 4
        if presenter.get("MapTextureBytes") != expected_map_bytes:
            fail("Completed map thumbnails are missing from memory accounting")
            return false
        if presenter.get_child_count() != 2:
            fail("Only one shared bake viewport and the celestial canvas may survive loading")
            return false
        var bake_bytes := 0
        var bake_viewports := 0
        for child in presenter.get_children():
            if child is SubViewport:
                bake_viewports += 1
                bake_bytes += child.size.x * child.size.y * 4
        if bake_viewports != 1 or presenter.get("BakeTextureBytes") != bake_bytes:
            fail("The resized bake target is missing from memory accounting")
            return false
    if presenter.get("IsCoverageReady") and not maps_ready:
        fail("Gameplay became ready before thumbnails finished baking")
        return false
    return true

func body_sprite(index: int) -> Sprite2D:
    return parallax.get_node_or_null("Body%d" % index)

func check_spawn_pixels() -> bool:
    var spawn := body_sprite(fixture.call("SpawnBodyId"))
    var displayed := root.get_texture().get_image()
    presenter.set_process(false)
    spawn.visible = false
    await process_frame
    await RenderingServer.frame_post_draw
    var without_spawn := root.get_texture().get_image()
    spawn.visible = true
    presenter.set_process(true)
    await process_frame
    await RenderingServer.frame_post_draw
    var visible_samples := 0
    for y in range(0, displayed.get_height(), 8):
        for x in range(0, displayed.get_width(), 8):
            var before := displayed.get_pixel(x, y)
            var after := without_spawn.get_pixel(x, y)
            if absf(before.r - after.r) + absf(before.g - after.g) + absf(before.b - after.b) > 0.01:
                visible_samples += 1
    if visible_samples == 0:
        fail("Generated spawn planet contributes no visible framebuffer pixels")
        return false
    Log.info("CELESTIAL_SPAWN framebuffer contribution: %d sampled pixels" % visible_samples, {}, "celestial_smoke")
    return true

func check_body(index: int, centered := false) -> bool:
    var sprite := body_sprite(index)
    if sprite == null or not sprite.visible:
        fail("Celestial is not visible: %d" % index)
        return false
    var real_position: Vector2 = fixture.call("BodyPosition", index)
    var radius: float = fixture.call("BodyRadius", index)
    var resolution: int = fixture.call("BodyResolution", index)
    var source_resolution: int = fixture.call("BodySourceResolution", index)
    var screen_center := Vector2(root.size) * 0.5
    var canvas := root.canvas_transform
    var real_camera_center := canvas.affine_inverse() * screen_center
    var expected := screen_center + canvas.basis_xform(parallax.scroll_scale * (real_position - real_camera_center))
    var actual := sprite.get_global_transform_with_canvas()
    if actual.origin.distance_to(expected) > 0.3 or (centered and actual.origin.distance_to(screen_center) > 0.3):
        fail("Body %d screen position %s differs from projection %s" % [index, actual.origin, expected])
        return false
    if sprite.position.distance_to(real_position * parallax.scroll_scale) > 0.01:
        fail("Body %d was repositioned away from its projected original coordinate" % index)
        return false
    var final_resolution := mini(ceili(2.0 * radius), source_resolution)
    if sprite.texture.get_size() != Vector2(final_resolution, final_resolution) or resolution != final_resolution:
        fail("Body %d was not baked directly to its final diameter or full source resolution" % index)
        return false
    var expected_scale := 2.0 * radius / resolution
    if sprite.scale.distance_to(Vector2.ONE * expected_scale) > 0.0001:
        fail("Body %d sprite dimensions differ from the generated diameter" % index)
        return false
    if actual.x.distance_to(canvas.x * expected_scale) > 0.001 or actual.y.distance_to(canvas.y * expected_scale) > 0.001:
        fail("Body %d sprite basis differs from the camera zoom/rotation" % index)
        return false
    checked_bodies += 1
    return true

func fail(message: String) -> void:
    Log.error(message, {}, "celestial_smoke")
    quit(1)
