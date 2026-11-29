extends "res://assets/world/celestial/PixelPlanets/Planets/Planet.gd"

func set_pixels(amount):
	$Star.material.set_shader_parameter("pixels", amount)

	$Star.size = Vector2(amount, amount)


func set_light(_pos):
	pass

func set_seed(sd):
	surface_rng.seed = sd
	var converted_seed = sd%1000/100.0
	$Star.material.set_shader_parameter("seed", converted_seed)

func set_rotates(r):
	$Star.material.set_shader_parameter("rotation", r)

func update_time(t):
	$Star.material.set_shader_parameter("time", t * get_multiplier($Star.material) * 0.005)

func set_custom_time(t):
	$Star.material.set_shader_parameter("time", t * (1.0 / $Star.material.get_shader_parameter("time_speed")))

func set_dither(d):
	$Star.material.set_shader_parameter("should_dither", d)

func get_dither():
	return $Star.material.get_shader_parameter("should_dither")

func get_colors():
	return get_colors_from_shader($Star.material)

func set_colors(colors):
	set_colors_on_shader($Star.material, colors.slice(0, 4))


func randomize_colors():
	var seed_colors = _generate_new_colorscheme(4, randf_range(0.2, 0.4), 2.0)
	var cols = []
	for i in 4:
		var new_col = seed_colors[i].darkened((i/4.0) * 0.9)
		new_col = new_col.lightened((1.0 - (i/4.0)) * 0.8)

		cols.append(new_col)
	cols[0] = cols[0].lightened(0.8)

	set_colors(cols)
