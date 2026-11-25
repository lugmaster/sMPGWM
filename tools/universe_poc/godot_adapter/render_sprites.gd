extends SceneTree

# Shader capture requires a real renderer; Windows headless uses a dummy renderer.
# The adapter runs unattended in an offscreen, unfocused window instead.


func _initialize():
	call_deferred("_render_requests")


func _fail(message, code = 1):
	printerr("Sprite renderer: " + message)
	quit(code)


func _render_requests():
	if DisplayServer.get_name() == "headless":
		_fail("Godot --headless uses dummy rendering and cannot capture planet shaders. Use an offscreen Windows graphics renderer.", 2)
		return
	var arguments = OS.get_cmdline_user_args()
	if arguments.size() != 2:
		_fail("Expected: -- <requests.json> <sprites output directory>")
		return
	var input = FileAccess.open(arguments[0], FileAccess.READ)
	if input == null:
		_fail("Cannot read requests: " + arguments[0])
		return
	var parser = JSON.new()
	var parse_result = parser.parse(input.get_as_text())
	input.close()
	if parse_result != OK or not parser.data is Array:
		_fail("Requests must be a JSON array: " + parser.get_error_message())
		return
	var output_directory = arguments[1]
	var directory_result = DirAccess.make_dir_recursive_absolute(output_directory)
	if directory_result != OK:
		_fail("Cannot create output directory: " + output_directory)
		return
	var manifest = []
	var seen_ids = {}
	var requests = parser.data
	var viewport = SubViewport.new()
	viewport.size = Vector2i(512, 512)
	viewport.transparent_bg = true
	viewport.disable_3d = true
	viewport.render_target_clear_mode = SubViewport.CLEAR_MODE_ALWAYS
	viewport.render_target_update_mode = SubViewport.UPDATE_ALWAYS
	viewport.canvas_item_default_texture_filter = Viewport.DEFAULT_CANVAS_ITEM_TEXTURE_FILTER_NEAREST
	root.add_child(viewport)
	var holder: Node2D = null
	var planet = null
	var active_recipe = {}
	var body_pixels = 0.0
	var extent = 1.0
	for index in range(requests.size()):
		var request = requests[index]
		if not request is Dictionary:
			_fail("Request %s must be an object." % index)
			return
		for required in ["id", "scene", "render_px", "seed", "phase", "rotation_radians"]:
			if not request.has(required):
				_fail("Request %s is missing %s." % [index, required])
				return
		var sprite_id = str(request.id)
		if sprite_id.is_empty() or sprite_id != sprite_id.validate_filename() or sprite_id == "." or sprite_id == ".." or seen_ids.has(sprite_id):
			_fail("Invalid or duplicate sprite ID: " + sprite_id)
			return
		seen_ids[sprite_id] = true
		var scene_path = str(request.scene)
		if not scene_path.begins_with("res://Planets/") or ".." in scene_path:
			_fail("Scene must be inside the unchanged Planets directory: " + scene_path)
			return
		var render_px = int(request.render_px)
		if render_px < 8 or render_px > 4096:
			_fail("render_px must be between 8 and 4096: " + sprite_id)
			return
		var light = request.get("light_origin", [1.0, 0.5])
		if request.get("full_light", false):
			light = [0.5, 0.5]
		var recipe = request.duplicate(true)
		recipe.erase("id")
		recipe.erase("phase")
		if holder == null or recipe != active_recipe:
			if holder != null:
				holder.free()
			active_recipe = recipe
			var packed = ResourceLoader.load(scene_path, "PackedScene", ResourceLoader.CACHE_MODE_IGNORE)
			if packed == null:
				_fail("Cannot load " + scene_path)
				return
			planet = packed.instantiate()
			planet.override_time = true
			holder = Node2D.new()
			holder.scale = Vector2.ONE * (512.0 / 4096.0)
			viewport.add_child(holder)
			holder.add_child(planet)
			extent = float(planet.relative_scale)
			body_pixels = 4096.0 / extent
			seed(int(request.seed))
			planet.set_seed(int(request.seed))
			planet.set_pixels(body_pixels)
			planet.position = Vector2.ONE * body_pixels * 0.5 * (extent - 1.0)
			planet.set_dither(request.get("dither", false))
			var colors = PackedColorArray()
			for color in request.colors:
				colors.append(Color(color))
			if request.has("palette_groups"):
				for group in request.palette_groups:
					var layer = planet.get_node(str(group.node))
					layer.material.set_shader_parameter(str(group.uniform), colors.slice(int(group.offset), int(group.offset) + int(group.count)))
			else:
				planet.set_colors(colors)
			planet.set_rotates(float(request.rotation_radians))
			planet.set_light(Vector2(float(light[0]), float(light[1])))
			if request.has("layers"):
				var layers = planet.get_layers()
				if not request.layers is Dictionary or request.layers.size() != layers.size():
					_fail("Layers must match the scene's direct child layers: " + sprite_id)
					return
				for layer in layers:
					var layer_name = str(layer.name)
					if not request.layers.has(layer_name) or typeof(request.layers[layer_name]) != TYPE_BOOL:
						_fail("Layer checkbox state must be boolean: " + layer_name)
						return
					planet.get_node(NodePath(layer_name)).visible = request.layers[layer_name]
			for layer in planet.get_children():
				if layer is CanvasItem and layer.material is ShaderMaterial:
					layer.material.set_shader_parameter("smpgwm_full_light", request.get("full_light", false))
			planet.set_process(false)
		planet.set_custom_time(float(request.phase))
		await process_frame
		await RenderingServer.frame_post_draw
		var captured = viewport.get_texture().get_image()
		if captured == null or captured.is_empty():
			_fail("Renderer returned no pixels for " + sprite_id)
			return
		if render_px != 512:
			captured.resize(render_px, render_px, Image.INTERPOLATE_LANCZOS)
		var png_path = output_directory.path_join(sprite_id + ".png")
		var save_result = captured.save_png(png_path)
		if save_result != OK:
			_fail("Could not save " + png_path)
			return
		var entry = request.duplicate(true)
		entry["file"] = sprite_id + ".png"
		entry["body_pixels"] = body_pixels
		entry["relative_scale"] = extent
		entry["output_width"] = captured.get_width()
		entry["output_height"] = captured.get_height()
		entry["light_origin"] = light
		manifest.append(entry)
		print("SPRITE %s/%s %s (%s px)" % [index + 1, requests.size(), sprite_id, render_px])
	if holder != null:
		holder.free()
	var manifest_path = output_directory.path_join("render_manifest.json")
	var manifest_file = FileAccess.open(manifest_path, FileAccess.WRITE)
	if manifest_file == null:
		_fail("Cannot write render_manifest.json")
		return
	manifest_file.store_string(JSON.stringify(manifest, "\t"))
	manifest_file.close()
	print("SPRITE_RENDER_COMPLETE " + str(manifest.size()))
	quit(0)
