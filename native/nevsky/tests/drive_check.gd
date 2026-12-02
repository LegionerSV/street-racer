extends Node

var ticks := 0
var phase := 0
var car: RigidBody3D
var start: Vector3
var spawn: Vector3
var heading: Vector3
var finished := false
var screenshot_path := ""
var recorded := false

var report: FileAccess
var captured := false
var road_points: Array[Vector3] = []
var last_position: Vector3
var driven := 0.0

func _ready() -> void:
	if not "--drive-check" in OS.get_cmdline_user_args():
		set_physics_process(false)
		queue_free()
		return
	for arg in OS.get_cmdline_user_args():
		if arg.begins_with("--report="):
			report = FileAccess.open(arg.trim_prefix("--report="), FileAccess.WRITE)
		if arg.begins_with("--capture="):
			screenshot_path = arg.trim_prefix("--capture=")
	call_deferred("start_drive")

func start_drive() -> void:
	car = get_parent().get_node_or_null("Car")
	if car == null:
		fail("В загруженной сцене нет машины")
		return
	start = car.position
	spawn = start
	heading = -car.basis.z
	var road_meshes := get_parent().find_children("road*","MeshInstance3D",true,false)
	var facades := get_parent().find_children("Facade*","MeshInstance3D",true,false)
	if road_meshes.is_empty() or facades.is_empty():
		fail("Отсутствуют дороги или фасады")
		return
	for surface in road_meshes + facades:
		if not surface.get_active_material(0).vertex_color_use_as_albedo:
			fail("Материал не использует цвет вершин: "+str(surface.name))
			return
	for marking in get_parent().find_children("markings*","MeshInstance3D",true,false):
		if marking.cast_shadow != GeometryInstance3D.SHADOW_CASTING_SETTING_OFF:
			fail("Дорожная краска отбрасывает отдельную тень")
			return

func record(message: String) -> void:
	print(message)
	if report:
		report.store_line(message)
		report.flush()

func fail(message: String) -> void:
	finished = true
	record("FAIL: "+message)
	get_tree().quit(1)

func _physics_process(_delta: float) -> void:
	if finished or car == null:
		return
	ticks += 1
	if phase == 0 and ticks == 90:
		if car.linear_velocity.length() > 0.8 or absf(car.position.y - start.y) > 1.5:
			fail("Машина не стоит на дороге после загрузки: старт %s, сейчас %s, скорость %s" % [start, car.position, car.linear_velocity])
			return
		start = car.position
		var route: Dictionary = JSON.parse_string(FileAccess.get_file_as_string("res://assets/route.json"))
		for pose in route.poses:
			var origin := Vector3(pose[0],pose[1],pose[2])
			road_points.append(origin)
			var ray := PhysicsRayQueryParameters3D.create(origin+Vector3.UP,origin+Vector3.DOWN*2,1)
			var hit := car.get_world_3d().direct_space_state.intersect_ray(ray)
			if hit.is_empty() or (hit.normal as Vector3).y < 0.65:
				fail("Нет опоры на Невском: "+str(origin))
				return
		record("Опора проверена в %d точках Невского" % route.poses.size())
		Input.action_press("accelerate")
		phase = 1
	elif phase == 1:
		var distance := (car.position - start).dot(heading)
		if distance > 100:
			record("Разгон: %.1f м, %.1f км/ч" % [distance, car.linear_velocity.length()*3.6])
			if not screenshot_path.is_empty() and not recorded:
				recorded = true
				capture.call_deferred()
			Input.action_release("accelerate")
			Input.action_press("brake")
			phase = 2
			ticks = 0
		elif ticks > 900 or absf(car.position.y-start.y) > 4:
			fail("Машина не прошла 100 м по Невскому")
	elif phase == 2:
		if ticks == 150:
			if car.linear_velocity.dot(heading) >= -0.2:
				fail("Торможение и задний ход не сработали")
				return
			Input.action_release("brake")
			Input.action_press("recover")
			ticks = 0
			phase = 3
	elif phase == 3:
		Input.action_release("recover")
		if ticks == 50:
			if car.linear_velocity.length() > 1.2:
				fail("Возврат на дорогу не погасил скорость")
				return
			heading = -car.basis.z
			Input.action_press("accelerate")
		if ticks == 120:
			Input.action_press("right")
		if ticks == 155:
			var turn := heading.signed_angle_to(-car.basis.z, Vector3.UP)
			if turn >= -0.08:
				fail("Правый поворот не изменил курс вправо: "+str(turn))
				return
			Input.action_release("accelerate")
			Input.action_release("right")
			car.global_position = Vector3(5000,-45,5000)
		if ticks == 175:
			if car.global_position.distance_to(spawn) > 2:
				fail("Возврат с границы участка не сработал")
				return
			if not screenshot_path.is_empty() and not captured:
				fail("Кадр не был отрисован")
				return
			record("PASS: старт, проезд, торможение, задний ход, поворот, возврат на дорогу")
			if "--route-check" in OS.get_cmdline_user_args():
				last_position = car.position
				ticks = 0
				phase = 4
			else:
				finished = true
				get_tree().quit(0)
	elif phase == 4:
		var step := last_position.distance_to(car.position)
		if step > 3 or ticks > 9000:
			fail("Полный проезд прерван через %.1f м, позиция %s" % [driven,car.position])
			return
		driven += step
		last_position = car.position
		var target := road_points.back() as Vector3
		for point in road_points:
			if point.x > car.position.x+22:
				target = point
				break
		var local := car.to_local(target)
		var steer := clampf(atan2(local.x,-local.z)*2.2,-1,1)
		for action in ["right","left","accelerate"]:
			Input.action_release(action)
		Input.action_press("right" if steer>0 else "left",absf(steer))
		if car.linear_velocity.length()<15:
			Input.action_press("accelerate")
		if car.position.x >= road_points[-1].x-18:
			finished = true
			record("PASS: непрерывный проезд по Невскому %.0f м за %.1f с" % [driven,ticks/60.0])
			get_tree().quit(0)
	return

func capture() -> void:
	await RenderingServer.frame_post_draw
	var frame := get_viewport().get_texture().get_image()
	if frame == null or frame.is_empty() or frame.save_png(screenshot_path) != OK:
		fail("Не удалось сохранить кадр заезда")
	else:
		captured = true
