extends SceneTree

const ROUTE: Array[Vector2] = [Vector2(-118, -158), Vector2(-154, -109), Vector2(-183, -70),
	Vector2(-200, -43), Vector2(-194, -23), Vector2(-154, 7), Vector2(-107, 44),
	Vector2(-51, 84), Vector2(44, 153), Vector2(77, 178), Vector2(125, 213), Vector2(168, 237)]

var game: Node
var car: RigidBody3D
var capture: AudioEffectRecord
var record_path := ""
var frame_path := ""
var report_path := ""
var expect_rain := false
var marks: Array[Vector3] = []
var lengths: Array[float] = [0.0]
var samples: Array[Dictionary] = []
var maximum := Vector4.ZERO
var rainfall := 0.0
var speed_max := 0.0
var progress := 0.0
var start_ticks := 0
var frames := 0
var finish_frames := 0
var finished := false

func _initialize() -> void:
	for argument in OS.get_cmdline_user_args():
		if argument.begins_with("--sound-record="):
			record_path = argument.trim_prefix("--sound-record=")
		if argument.begins_with("--sound-frame="):
			frame_path = argument.trim_prefix("--sound-frame=")
		if argument.begins_with("--report="):
			report_path = argument.trim_prefix("--report=")
		expect_rain = expect_rain or argument == "--sound-rain"
	start_ticks = Time.get_ticks_msec()
	start.call_deferred()

func start() -> void:
	if record_path.is_empty():
		push_error("Для контрольного проезда укажите --sound-record=ПУТЬ.wav")
		quit(1)
		return
	capture = AudioEffectRecord.new()
	capture.format = AudioStreamWAV.FORMAT_16_BITS
	AudioServer.add_bus_effect(0, capture)
	change_scene_to_file("res://Drive.tscn")
	await scene_changed
	game = current_scene.get_node("StreetGame")
	physics_frame.connect(drive)

func drive() -> void:
	if finished:
		return
	if Time.get_ticks_msec() - start_ticks > 110000:
		finish("Контрольный проезд не завершился в срок")
		return
	if car == null:
		var candidate := game.get_node_or_null("Car") as RigidBody3D
		if candidate == null or candidate.freeze or game.get_node_or_null("DrivingAudio") == null:
			return
		if not game.VerificationSupraAudio():
			finish("При обычном запуске не загрузилась запись двигателя Supra")
			return
		car = candidate
		var data: Dictionary = JSON.parse_string(FileAccess.get_file_as_string("res://assets/city/city.json"))
		var center: Dictionary = data.center
		var origin := Vector3((30.3137 - float(center.lon)) * 111320 * cos(deg_to_rad(float(center.lat))),
			0, (float(center.lat) - 59.9404) * 111320)
		for i in range(ROUTE.size()):
			var tangent := (ROUTE[mini(i + 1, ROUTE.size() - 1)] - ROUTE[maxi(0, i - 1)]).normalized()
			var lane := ROUTE[i] + Vector2(tangent.y, -tangent.x) * (2.1 if i < 4 else 3.2)
			marks.append(origin + Vector3(lane.x, car.position.y, -lane.y))
			if i > 0:
				lengths.append(lengths[-1] + marks[i - 1].distance_to(marks[i]))
		capture.set_recording_active(true)
	frames += 1
	var statistics: Vector4 = game.VerificationAudio()
	maximum = maximum.max(statistics)
	rainfall = maxf(rainfall, game.VerificationRainAudio())
	var speed := Vector2(car.linear_velocity.x, car.linear_velocity.z).length()
	speed_max = maxf(speed_max, speed)
	progress = maxf(progress, project(car.position))
	if frames % 60 == 0:
		samples.append({"second": frames / 60.0, "metres": progress, "kmh": speed * 3.6,
			"gear": statistics.x, "river": statistics.y, "pass": statistics.z, "traffic": statistics.w,
			"rain": game.VerificationRainAudio(), "x": car.position.x, "z": car.position.z})
	if progress >= lengths[-1] - 15:
		finish_frames += 1
		if finish_frames == 22 and not frame_path.is_empty():
			save_frame.call_deferred()
		if finish_frames >= 155:
			finish("")
			return
	if car.freeze or frames <= 100:
		return
	var remaining := lengths[-1] - progress
	var target_speed := 25.0 if progress < 74 or progress > 180 else 12.0
	if remaining < 42:
		target_speed = maxf(2.5, remaining * .35) if finish_frames == 0 else 0.0
	var look := 6.5 + speed * .42
	var target := point_at(progress + look)
	var relative := car.to_local(target)
	var turn := clampf(atan2(relative.x, -relative.z) * 2.45, -1, 1)
	for action in ["right", "left", "accelerate", "brake"]:
		Input.action_release(action)
	Input.action_press("right" if turn > 0 else "left", absf(turn))
	if speed < target_speed:
		Input.action_press("accelerate")
	elif speed > target_speed + 1.8 or (finish_frames > 0 and speed > 1):
		Input.action_press("brake")

func project(point: Vector3) -> float:
	var closest := INF
	var result := progress
	point.y = marks[0].y
	for i in range(1, marks.size()):
		if lengths[i] < progress - 20 or lengths[i - 1] > progress + 65:
			continue
		var start := marks[i - 1]
		var segment := marks[i] - start
		var along := clampf((point - start).dot(segment) / segment.length_squared(), 0, 1)
		var distance := point.distance_squared_to(start + segment * along)
		if distance < closest:
			closest = distance
			result = lerpf(lengths[i - 1], lengths[i], along)
	return result

func point_at(distance: float) -> Vector3:
	for i in range(1, lengths.size()):
		if lengths[i] >= distance:
			return marks[i - 1].lerp(marks[i], (distance - lengths[i - 1]) / (lengths[i] - lengths[i - 1]))
	return marks[-1]

func save_frame() -> void:
	await RenderingServer.frame_post_draw
	var image := root.get_texture().get_image()
	if image != null and not image.is_empty():
		image.save_png(frame_path)

func finish(error: String) -> void:
	finished = true
	if capture.is_recording_active():
		capture.set_recording_active(false)
		var sound := capture.get_recording()
		if (sound == null or sound.get_length() < 5 or sound.save_to_wav(record_path) != OK) and error.is_empty():
			error = "Не удалось сохранить запись игрового микшера"
	AudioServer.remove_bus_effect(0, AudioServer.get_bus_effect_count(0) - 1)
	capture = null
	if error.is_empty() and (maximum.x < 2 or maximum.y < .65 or maximum.z < .15 or maximum.w < .18):
		error = "На проезде недостаточно различимы двигатель, берег, пролёт или трафик"
	if error.is_empty() and ((expect_rain and rainfall < .8) or (not expect_rain and rainfall > 0)):
		error = "Условия дождя не совпадают со сценарием"
	var summary := {"metres": progress, "peak_kmh": speed_max * 3.6, "gear": maximum.x, "river": maximum.y,
		"pass": maximum.z, "traffic": maximum.w, "rain": rainfall, "samples": samples, "error": error}
	if not report_path.is_empty():
		var report := FileAccess.open(report_path, FileAccess.WRITE)
		if report != null:
			report.store_string(JSON.stringify(summary, "  "))
	print("Проезд %.0f м, %.0f км/ч, передача %d, берег %.2f, пролёт %.2f, трафик %.2f, дождь %.2f" %
		[progress, speed_max * 3.6, maximum.x, maximum.y, maximum.z, maximum.w, rainfall])
	if not error.is_empty():
		push_error(error)
	game.RequestQuit.call_deferred(0 if error.is_empty() else 1)
