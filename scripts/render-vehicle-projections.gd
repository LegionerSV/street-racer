extends SceneTree

func _initialize() -> void:
	run.call_deferred()

func run() -> void:
	var args := OS.get_cmdline_user_args()
	if args.size() != 2:
		push_error("Ожидаются каталог моделей и каталог кадров")
		quit(2)
		return
	DirAccess.make_dir_recursive_absolute(args[1])
	var viewport := SubViewport.new()
	viewport.own_world_3d = true
	viewport.render_target_update_mode = SubViewport.UPDATE_ALWAYS
	root.add_child(viewport)
	var world := Node3D.new()
	viewport.add_child(world)
	var environment := Environment.new()
	environment.background_mode = Environment.BG_COLOR
	environment.background_color = Color("#a5acb6")
	environment.ambient_light_source = Environment.AMBIENT_SOURCE_COLOR
	environment.ambient_light_color = Color.WHITE
	environment.ambient_light_energy = 0.65
	environment.tonemap_mode = Environment.TONE_MAPPER_AGX
	var atmosphere := WorldEnvironment.new()
	atmosphere.environment = environment
	world.add_child(atmosphere)
	var sun := DirectionalLight3D.new()
	sun.rotation_degrees = Vector3(-35, 130, 0)
	sun.light_energy = 1.8
	world.add_child(sun)
	var fill := DirectionalLight3D.new()
	fill.rotation_degrees = Vector3(-35, -50, 0)
	fill.light_energy = 0.6
	world.add_child(fill)
	var camera := Camera3D.new()
	world.add_child(camera)
	camera.current = true
	camera.projection = Camera3D.PROJECTION_ORTHOGONAL
	camera.size = 2.1
	var views := {
		"side": [Vector3(-8, 0.8, 0), Vector2i(1400, 600)],
		"front": [Vector3(0, 0.8, -8), Vector2i(700, 600)],
		"rear": [Vector3(0, 0.8, 8), Vector2i(700, 600)],
	}
	for model: String in ["urban-hatch", "rx-low-closed", "rx-oem-raised", "rx-high-raised"]:
		var document := GLTFDocument.new()
		var state := GLTFState.new()
		if document.append_from_file(args[0].path_join(model + ".glb"), state) != OK:
			quit(1)
			return
		var car := document.generate_scene(state) as Node3D
		world.add_child(car)
		car.position.y = 0.79
		for name in ["BrakeLights", "LeftIndicator", "RightIndicator"]:
			var lights := car.find_child(name, true, false) as Node3D
			if lights != null:
				lights.visible = false
		for view: String in views:
			viewport.size = views[view][1]
			camera.position = views[view][0]
			camera.look_at(Vector3(0, 0.8, 0))
			for frame in range(5):
				await RenderingServer.frame_post_draw
			var path := args[1].path_join(model + "-" + view + ".png")
			if viewport.get_texture().get_image().save_png(path) != OK:
				quit(1)
				return
			print(path)
		car.free()
	quit()
