extends SceneTree

# Run with use_dev_spawning_fixture=true and --headless --script <this file>.
func _initialize() -> void:
    run.call_deferred()

func run() -> void:
    await process_frame
    var flow := root.get_node("GameFlowManager")
    flow.StartGame(0, 0)
    var deadline := Time.get_ticks_msec() + 15000
    while Time.get_ticks_msec() < deadline:
        await process_frame
        if current_scene == null or flow.get("GameFlowState") != 2:
            continue
        var world := current_scene.get_node("WorldViewPortContainer/WorldViewport/WorldScene/GameWorld")
        var aliens := 0
        for child in world.get_children():
            var sprite := child.get_node_or_null("ShipVisuals/Sprite2D") as Sprite2D
            if sprite == null or sprite.texture.resource_path != "res://assets/mocks/ship_hostile_reference.png":
                continue
            aliens += 1
            var near_spawn: bool = child.global_position.distance_to(Vector2(640, 100)) < 64 or child.global_position.distance_to(Vector2(640, 300)) < 64
            if not sprite.is_visible_in_tree() or not near_spawn:
                push_error("Alien is hidden or incorrectly placed")
                quit(1)
                return
            if child.get_node("CollisionPolygon2D").polygon.size() != 35:
                push_error("Alien collider does not have 35 points")
                quit(1)
                return
        if aliens != 2:
            push_error("Expected exactly two aliens in the active host session, found %d" % aliens)
            quit(1)
            return
        print("ENEMY_SPAWNING_SMOKE passed: active host has two visible aliens at separated positions")
        flow.QuitToStartMenu("", 0)
        await create_timer(0.2).timeout
        quit(0)
        return
    push_error("Enemy spawning smoke timed out before entering gameplay")
    quit(1)
