extends SceneTree

const FACTOR := 0.03
var failures := 0
var checks := 0
var maximum_error := 0.0

func _initialize() -> void:
    run.call_deferred()

func run() -> void:
    root.size = Vector2i(1280, 720)
    var world := Node2D.new()
    root.add_child(world)
    var camera := Camera2D.new()
    camera.ignore_rotation = false
    world.add_child(camera)
    camera.make_current()
    for mode in range(3):
        root.size = Vector2i(1280, 720)
        var parent: Node = world
        var canvas: CanvasLayer
        if mode > 0:
            canvas = CanvasLayer.new()
            canvas.follow_viewport_enabled = mode == 2
            canvas.follow_viewport_scale = 1.0
            world.add_child(canvas)
            parent = canvas
        var parallax := Parallax2D.new()
        parallax.scroll_scale = Vector2(FACTOR, FACTOR)
        parallax.repeat_size = Vector2.ZERO
        parent.add_child(parallax)
        var marker := Sprite2D.new()
        var pixels := Image.create(256, 128, false, Image.FORMAT_RGBA8)
        marker.texture = ImageTexture.create_from_image(pixels)
        parallax.add_child(marker)
        camera.position = Vector2(12000, -5000)
        camera.zoom = Vector2.ONE
        camera.rotation = 0
        marker.position = camera.position * FACTOR
        camera.force_update_scroll()
        await process_frame
        await process_frame
        # Capture native origin behavior before testing viewport-center compensation.
        print("NATIVE_RAW mode=%s actual=%s expected=%s screen_offset=%s" % [mode, marker.get_global_transform_with_canvas().origin, Vector2(root.size) / 2.0, parallax.screen_offset])
        if mode != 1:
            for viewport_size in [Vector2i(1280, 720), Vector2i(800, 600)]:
                root.size = viewport_size
                parallax.scroll_offset = Vector2(root.size) * 0.5 * (1.0 - FACTOR)
                for coordinate in [Vector2(12000, -5000), Vector2(900000, -700000)]:
                    marker.position = coordinate * FACTOR
                    for zoom in [Vector2.ONE, Vector2(0.5, 0.5), Vector2(1.5, 0.8)]:
                        for angle in [0.0, 0.7]:
                            camera.position = coordinate
                            camera.zoom = zoom
                            camera.rotation = angle
                            camera.force_update_scroll()
                            await process_frame
                            await process_frame
                            var before := marker.get_global_transform_with_canvas()
                            check_vector(before.origin, Vector2(root.size) / 2.0, "center", 0.15)
                            var camera_basis := root.canvas_transform
                            check_vector(before.x, camera_basis.x, "unscaled sprite x basis", 0.0001)
                            check_vector(before.y, camera_basis.y, "unscaled sprite y basis", 0.0001)
                            if marker.get_rect().size != Vector2(256, 128):
                                failures += 1
                                push_error("Sprite dimensions changed")
                            var delta := Vector2(1024, -512)
                            camera.position += delta
                            camera.force_update_scroll()
                            await process_frame
                            await process_frame
                            var expected_delta := camera_basis.basis_xform(-FACTOR * delta)
                            check_vector(marker.get_global_transform_with_canvas().origin - before.origin, expected_delta, "camera displacement", 0.2)
        parallax.free()
        if canvas != null:
            canvas.free()
    print("NATIVE_CENTER_ADAPTER checks=%s failures=%s maximum_error=%s" % [checks, failures, maximum_error])
    quit(0 if failures == 0 else 1)

func check_vector(actual: Vector2, expected: Vector2, label: String, tolerance: float) -> void:
    checks += 1
    var error := actual.distance_to(expected)
    maximum_error = maxf(maximum_error, error)
    if error > tolerance:
        failures += 1
        push_error("%s: actual=%s expected=%s error=%s" % [label, actual, expected, error])
