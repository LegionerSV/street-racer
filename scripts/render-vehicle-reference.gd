extends SceneTree

var world: Node3D
var camera: Camera3D
var env: Environment
var capture: SubViewport

func _initialize() -> void:
	run.call_deferred()

func valid_camera_spec(spec: Variant) -> bool:
	if not spec is Dictionary or not spec.get("file") is String or spec.file.is_empty():
		return false
	var frame: Variant = spec.get("frame")
	var pose: Variant = spec.get("camera")
	if not frame is Array or frame.size() != 2 or not pose is Array or pose.size() < 7:
		return false
	for dimension: Variant in frame:
		if not (dimension is int or dimension is float) or not is_finite(dimension) or dimension < 1 or dimension != int(dimension):
			return false
	for value: Variant in pose:
		if not (value is int or value is float) or not is_finite(value):
			return false
	return pose[6] > 0

func run() -> void:
	var args := OS.get_cmdline_user_args()
	if args.size() != 3:
		quit(2)
		return
	var folder := args[0]
	var materials_dir := args[1]
	var suffix := args[2]
	var camera_file := folder.path_join("reference-cameras.json")
	if not FileAccess.file_exists(camera_file):
		push_error("Файл камер не найден: " + camera_file)
		quit(2)
		return
	var camera_hash := FileAccess.get_sha256(camera_file)
	var parser := JSON.new()
	var parsed := parser.parse(FileAccess.get_file_as_string(camera_file))
	if parsed != OK or not parser.data is Dictionary or parser.data.is_empty():
		push_error("В файле камер ожидается непустой JSON-объект: " + camera_file)
		quit(2)
		return
	var cameras: Dictionary = parser.data
	for id: String in cameras:
		if not valid_camera_spec(cameras[id]):
			push_error("Некорректное описание камеры: " + id)
			quit(2)
			return
	var stable := true
	var evidence := {"engine": Engine.get_version_info(), "camera_sha256": camera_hash, "models": {}, "frames": []}
	capture = SubViewport.new()
	capture.own_world_3d = true
	capture.render_target_update_mode = SubViewport.UPDATE_ALWAYS
	root.add_child(capture)
	world = Node3D.new()
	capture.add_child(world)
	env = Environment.new()
	env.background_mode = Environment.BG_COLOR
	env.background_color = Color.BLACK
	var atmosphere := WorldEnvironment.new()
	atmosphere.environment = env
	world.add_child(atmosphere)
	var sun := DirectionalLight3D.new()
	sun.rotation_degrees = Vector3(-34, 125, 0)
	sun.light_energy = 1.65
	sun.light_color = Color("#fff0db")
	world.add_child(sun)
	var fill := DirectionalLight3D.new()
	fill.rotation_degrees = Vector3(-32, -50, 0)
	fill.light_energy = .50
	world.add_child(fill)
	camera = Camera3D.new()
	world.add_child(camera)
	camera.current = true
	for id: String in cameras:
		var spec: Dictionary = cameras[id]
		var p: Array = spec.camera
		var width: int = spec.frame[0]
		var height: int = spec.frame[1]
		capture.size = Vector2i(width, height)
		var f := Vector3(cos(p[4])*sin(p[3]),sin(p[4]),cos(p[4])*cos(p[3]))
		var r := Vector3(-cos(p[3]),0,sin(p[3]))
		var u := r.cross(f)
		var position := Vector3(p[0],p[1],p[2])
		var depth := -position.dot(f)
		# Дальние проекции требуют более узкого диапазона глубины для тонких панелей и оптики.
		var near_plane := depth - 10.0 if depth > 45.0 else .05
		var far_plane := depth + 10.0 if depth > 45.0 else 300.0
		var focal := float(p[6])
		var offset := Vector2(-float(p[7]), float(p[8])) * (near_plane / focal) if p.size() > 8 else Vector2.ZERO
		camera.set_frustum(height * near_plane / focal, offset, near_plane, far_plane)
		camera.transform = Transform3D(Basis(r*cos(p[5])+u*sin(p[5]),u*cos(p[5])-r*sin(p[5]),-f), position)
		var file: String = materials_dir + "/" + spec.file
		var model_hash := FileAccess.get_sha256(file)
		if evidence.models.has(file):
			stable = stable and evidence.models[file] == model_hash
		else:
			evidence.models[file] = model_hash
		var document := GLTFDocument.new()
		var state := GLTFState.new()
		if document.append_from_file(file,state) != OK:
			quit(1)
			return
		var car := document.generate_scene(state) as Node3D
		world.add_child(car)
		car.position.y = .79
		var wheel_scale := float(spec.get("wheelScale", 1))
		for i in range(4):
			var axle := car.find_child("Wheel" + str(i), true, false) as Node3D
			if axle == null:
				push_error("В модели отсутствует точка колеса Wheel" + str(i) + ": " + file)
				quit(2)
				return
			axle.position.y = (axle.position.y + .79) * wheel_scale - .79
			axle.scale = Vector3(1, wheel_scale, wheel_scale)
		for i in [0, 1]:
			var front_axle := car.find_child("Wheel" + str(i), true, false) as Node3D
			front_axle.rotation.y = float(spec.get("steering", 0))
		for name in ["BrakeLights","LeftIndicator","RightIndicator"]:
			var node := car.find_child(name,true,false) as Node3D
			if node != null:
				node.visible = false
		var wing := car.find_child("RearSpoiler", true, false) as Node3D
		if wing != null:
			wing.visible = true
		var paints: Array[Array] = []
		for node in car.find_children("*","MeshInstance3D",true,false):
			var mesh := node as MeshInstance3D
			for index in mesh.mesh.get_surface_count():
				var mat := mesh.get_active_material(index) as StandardMaterial3D
				if mat == null:
					continue
				var name := mat.resource_name
				var copy := mat.duplicate() as StandardMaterial3D
				if name.ends_with("-paint"):
					copy.albedo_color = Color(spec.get("paint", "#cbd0d5"))
					copy.clearcoat_enabled = true
					copy.clearcoat = .78
				var role := "body"
				if wing != null and wing.is_ancestor_of(mesh):
					role = "wing"
				elif (name.ends_with("-glass") and not mesh.name.contains("mirror")) or mesh.name.contains("coupe-window-seal"):
					role = "glass"
				elif mesh.name.contains("headlight") or mesh.name.contains("coupe-pop-up-housing") or mesh.name.contains("coupe-projector") or mesh.name.contains("coupe-bumper-lens") or mesh.name.contains("coupe-bumper-light") or mesh.name.contains("coupe-front-indicator"):
					role = "headlights"
				elif mesh.name.contains("taillight") or mesh.name.contains("focus-tail-") or mesh.name.contains("coupe-tinted-tail-panel") or mesh.name.contains("coupe-tail-lens"):
					role = "taillights"
				paints.append([mesh,index,copy,name,role])
		for pass_name: String in ["beauty", "mask", "parts"]:
			var segment := pass_name != "beauty"
			env.ambient_light_color = Color.WHITE
			env.ambient_light_source = Environment.AMBIENT_SOURCE_DISABLED if segment else Environment.AMBIENT_SOURCE_COLOR
			env.ambient_light_energy = 0 if segment else .64
			env.background_color = Color.BLACK if segment else Color("#999da9")
			env.tonemap_mode = Environment.TONE_MAPPER_LINEAR if segment else Environment.TONE_MAPPER_AGX
			for item in paints:
				var mat := item[2] as StandardMaterial3D
				if segment:
					mat = StandardMaterial3D.new()
					mat.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
					mat.cull_mode = BaseMaterial3D.CULL_DISABLED
					var role: String = item[3]
					mat.albedo_color = Color.WHITE
					if pass_name == "parts":
						mat.albedo_color = {"glass": Color.MAGENTA, "wing": Color.CYAN, "headlights": Color.YELLOW, "taillights": Color.RED}.get(item[4], Color.BLACK)
				item[0].set_surface_override_material(item[1],mat)
			for tick in range(5):
				await RenderingServer.frame_post_draw
			var frame := capture.get_texture().get_image()
			var path := "%s/%s-%s%s.png" % [folder,id,suffix,"-" + pass_name if segment else ""]
			if frame.save_png(path) != OK:
				quit(1)
				return
			evidence.frames.append({"photo": id, "pass": pass_name, "path": path, "width": width, "height": height, "sha256": FileAccess.get_sha256(path)})
			print(id," ", frame.get_size())
		car.free()
	stable = stable and camera_hash == FileAccess.get_sha256(camera_file)
	for file: String in evidence.models:
		stable = stable and evidence.models[file] == FileAccess.get_sha256(file)
	evidence["inputs_stable"] = stable
	var report := FileAccess.open(folder.path_join(suffix + "-render-info.json"), FileAccess.WRITE)
	if report == null:
		quit(2)
		return
	report.store_string(JSON.stringify(evidence, "\t"))
	report.close()
	if not stable:
		push_error("Входные модели или камеры изменились во время рендера")
		quit(2)
		return
	quit()
