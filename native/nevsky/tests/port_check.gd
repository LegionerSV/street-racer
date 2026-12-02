extends SceneTree

const scene := preload("res://Drive.tscn")
var game: Node
var ticks := 0
var start: Vector3
var previous: Vector3
var seen: Dictionary
var stage := 0
var car: RigidBody3D
var report: FileAccess

func _initialize() -> void:
	for arg in OS.get_cmdline_user_args():
		if arg.begins_with("--report="):
			report = FileAccess.open(arg.trim_prefix("--report="), FileAccess.WRITE)
	call_deferred("begin")

func begin() -> void:
	var drive := scene.instantiate()
	root.add_child(drive)
	game = drive.get_node_or_null("StreetGame")
	if game == null:
		finish("FAIL: нет выбора района в основной сцене", 1)
		return
	game.BeginDistrict(0)
	physics_frame.connect(step)

func step() -> void:
	ticks += 1
	if ticks > 7200:
		finish("FAIL: поездка не завершилась, этап %s" % stage, 1)
		return
	if stage == 0:
		car = game.get_node_or_null("Car")
		if car == null or car.freeze:
			return
		start = car.position
		previous = start
		stage = 1
		Input.action_press("accelerate")
		return
	var p := car.position
	if p.y < start.y - 4 or p.distance_to(previous) > 3:
		finish("FAIL: машина провалилась или была возвращена на старт", 1)
		return
	previous = p
	seen[Vector2i(floori(p.x / 250), floori(-p.z / 250))] = true
	var forward := -car.basis.z
	var target := game.GetDriveTarget(p, 18.0) as Vector3
	var local := car.to_local(target)
	var steer := clampf(atan2(local.x,-local.z)*2.2,-1,1)
	for action in ["right","left","accelerate"]:
		Input.action_release(action)
	Input.action_press("right" if steer>0 else "left",absf(steer))
	if car.linear_velocity.dot(forward) < 14:
		Input.action_press("accelerate")
	if p.distance_to(start) > 600 and seen.size() >= 3:
		finish("PASS: свободная поездка %.0f м, %d кварталов, без сброса" % [p.distance_to(start),seen.size()], 0)

func finish(message: String, code: int) -> void:
	print(message)
	if report:
		report.store_line(message)
		report.flush()
	quit(code)
