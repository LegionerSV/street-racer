extends SceneTree

const STRIPE_SHADER := """
shader_type spatial;
render_mode unshaded;
uniform vec3 direction;

void fragment() {
	vec3 normal_world = normalize(mat3(INV_VIEW_MATRIX) * NORMAL);
	vec3 eye_world = normalize(mat3(INV_VIEW_MATRIX) * VIEW);
	vec3 reflected = reflect(-eye_world, normal_world);
	float wave = cos(45.0 * dot(reflected, normalize(direction)));
	ALBEDO = mix(vec3(0.026, 0.042, 0.063), vec3(0.87, 0.93, 0.98), smoothstep(0.2, 0.7, wave));
}
"""

const VIEWS := {
	"side": [Vector3(-8, 1.15, 0), Vector2i(1540, 660), 2.45],
	"top": [Vector3(0, 8, 0), Vector2i(700, 1320), 5.3],
	"front-quarter": [Vector3(-6, 3.2, -7), Vector2i(1240, 760), 3.1],
	"rear-quarter": [Vector3(-6, 3.2, 7), Vector2i(1240, 760), 3.1],
}
const DIRECTIONS := {"length": Vector3(.16, .64, .75), "width": Vector3(.77, .60, .12)}

func _initialize() -> void:
	run.call_deferred()

func run() -> void:
	var args := OS.get_cmdline_user_args()
	if args.size() != 2 or not args[0].is_absolute_path() or not args[1].is_absolute_path():
		push_error("Ожидаются абсолютные пути GLB и каталога кадров")
		quit(2)
		return
	var source_hash := FileAccess.get_sha256(args[0])
	var document := GLTFDocument.new()
	var state := GLTFState.new()
	if document.append_from_file(args[0], state) != OK or DirAccess.make_dir_recursive_absolute(args[1]) != OK:
		quit(2)
		return
	var viewport := SubViewport.new()
	viewport.own_world_3d = true
	viewport.render_target_update_mode = SubViewport.UPDATE_ALWAYS
	viewport.msaa_3d = Viewport.MSAA_4X
	root.add_child(viewport)
	var world := Node3D.new()
	viewport.add_child(world)
	var atmosphere := WorldEnvironment.new()
	atmosphere.environment = Environment.new()
	atmosphere.environment.background_mode = Environment.BG_COLOR
	atmosphere.environment.background_color = Color("#435064")
	world.add_child(atmosphere)
	var camera := Camera3D.new()
	camera.projection = Camera3D.PROJECTION_ORTHOGONAL
	world.add_child(camera)
	camera.current = true
	var car := document.generate_scene(state) as Node3D
	world.add_child(car)
	car.position.y = .79
	for name in ["BrakeLights", "LeftIndicator", "RightIndicator"]:
		var group := car.find_child(name, true, false) as Node3D
		if group != null:
			group.hide()
	var paint := ShaderMaterial.new()
	paint.shader = Shader.new()
	paint.shader.code = STRIPE_SHADER
	var neutral := StandardMaterial3D.new()
	neutral.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
	neutral.albedo_color = Color("#242c37")
	var paint_surfaces := 0
	for child in car.find_children("*", "MeshInstance3D", true, false):
		var mesh := child as MeshInstance3D
		for i in mesh.mesh.get_surface_count():
			var material := mesh.get_active_material(i)
			var name := String(material.resource_name).to_lower() if material else ""
			var painted := name == "paint" or name.ends_with("-paint")
			mesh.set_surface_override_material(i, paint if painted else neutral)
			if painted:
				paint_surfaces += 1
	if paint_surfaces == 0:
		push_error("В GLB отсутствует материал окраски кузова")
		quit(2)
		return
	var frames: Dictionary = {}
	for view: String in VIEWS:
		viewport.size = VIEWS[view][1]
		camera.size = VIEWS[view][2]
		camera.position = VIEWS[view][0]
		camera.look_at(Vector3(0, .8, 0), Vector3.FORWARD if view == "top" else Vector3.UP)
		for axis: String in DIRECTIONS:
			paint.set_shader_parameter("direction", DIRECTIONS[axis])
			for frame in range(4):
				await RenderingServer.frame_post_draw
			var file := view + "-" + axis + ".png"
			var path := args[1].path_join(file)
			if viewport.get_texture().get_image().save_png(path) != OK:
				quit(2)
				return
			frames[file] = FileAccess.get_sha256(path)
	if source_hash != FileAccess.get_sha256(args[0]):
		push_error("Модель изменилась во время съёмки")
		quit(2)
		return
	var out := FileAccess.open(args[1].path_join("body-lines.json"), FileAccess.WRITE)
	if out == null:
		quit(2)
		return
	out.store_string(JSON.stringify({"engine": Engine.get_version_info().string, "model": args[0],
		"model_sha256": source_hash, "paint_surfaces": paint_surfaces, "frames": frames}, "\t"))
	out.close()
	print("Проверка блика: ", frames.size(), " кадров, ", paint_surfaces, " поверхностей кузова")
	quit()
