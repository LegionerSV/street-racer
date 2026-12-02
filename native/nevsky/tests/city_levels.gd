extends SceneTree

const BRIDGE := "362796524/3670492420/7874733835/0"
const TUNNEL := "856305843/7984385585/7984385584/0"
var region: Node3D
var levels: Dictionary
var report: FileAccess

func _initialize() -> void:
	for arg in OS.get_cmdline_user_args():
		if arg.begins_with("--report="):
			report = FileAccess.open(arg.trim_prefix("--report="), FileAccess.WRITE)
	call_deferred("build")

func build() -> void:
	var city: Dictionary = JSON.parse_string(FileAccess.get_file_as_string("res://assets/city/city.json"))
	region = Node3D.new()
	root.add_child(region)
	var loaded: Dictionary
	for road in city.roads:
		if road.id != BRIDGE and road.id != TUNNEL:
			continue
		var points: Array[Vector3] = []
		for value in road.points:
			var p := Vector3(value[0], value[1], value[2])
			points.append(p)
			var cell := Vector2i(floori(p.x/250),floori(-p.z/250))
			if loaded.has(cell):
				continue
			var file := "res://assets/city/block_%d_%d.glb" % [cell.x,cell.y]
			var scene := load(file) as PackedScene
			if not scene:
				finish("FAIL: отсутствует квартал "+file, 1)
				return
			region.add_child(scene.instantiate())
			loaded[cell] = true
		levels[road.id] = points
	if levels.size() != 2:
		finish("FAIL: ожидаемый мост или тоннель отсутствует",1)
		return
	physics_frame.connect(check, CONNECT_ONE_SHOT)

func check() -> void:
	var world := region.get_world_3d().direct_space_state
	for id in [BRIDGE,TUNNEL]:
		var points: Array[Vector3] = levels[id]
		var checked := 0
		for n in range(1,points.size()-1):
			var p := points[n]
			var ray := PhysicsRayQueryParameters3D.create(p+Vector3.UP*.6,p+Vector3.DOWN*.45,1)
			var hit := world.intersect_ray(ray)
			if hit.is_empty() or (hit.normal as Vector3).y<.65:
				finish("FAIL: нет опоры сверху (%s), точка %s" % [id,p],1)
				return
			var body := hit.collider as Node
			var surface := str(body.get_parent().name) if body else ""
			if not surface.begins_with("road") and not surface.begins_with("structures"):
				finish("FAIL: физическая опора не совпала с полотном (%s), %s" % [surface,p],1)
				return
			checked+=1
		trace("PASS: %s · опора над полотном в %d точках" % ["Дворцовый мост" if id==BRIDGE else "тоннель у Обводного канала",checked])
	finish("PASS: высотные профили и ориентация коллизий",0)

func trace(message: String) -> void:
	print(message)
	if report:
		report.store_line(message)
		report.flush()

func finish(message: String, code: int) -> void:
	trace(message)
	quit(code)
