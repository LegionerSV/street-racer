extends Node

var mode := ""
var game: Node
var car: RigidBody3D
var report: FileAccess
var report_path := ""
var flow_paused := false
var capture := ""
var capture_finish := false
var capture_side_guide := false
var capture_both_side_guides := false
var capture_yaw := INF
var ticks := 0
var stage := 0
var stage_tick := 0
var marks: Array[Vector3] = []
var lengths: Array[float] = [0.0]
var previous: Vector3
var start: Vector3
var cells: Dictionary
var race_index := 0
var race_laps := 1
var expected_route := ""
var expected_record_title := ""
var coordinates := ""
var profile_name := ""
var saved_position: Vector3
var focus_window: Window
var projected := 0.0
var last_progress_tick := 0
var progress_sample := 0.0
var give_way_until := 0.0
var give_way_offset := 0.0
var back_ticks := 0
var back_turn := 0.0
var last_avoid := -300
var last_avoid_station := -100.0
var recovery_gate := -1
var recoveries := 0
var screenshot_saved := false
var last_progress_log := -1
var race_tick_limit := 52000
var streamed_cells: Dictionary
var stream_lane := 0.0
var stream_low := INF
var stream_high := -INF
var verification_started := 0
var traffic_probe_radii: Dictionary
var traffic_probe_samples := 0
var traffic_probe_gap := 0.0
var traffic_previous: Dictionary
var traffic_disappeared := 0
var far_road := false
var wet_sunset := false
var ssr_comparison := ""
var underpass_ceiling := false
var motion_before_pause: Vector3
var spin_before_pause: Vector3

func _ready() -> void:
	verification_started=Time.get_ticks_msec()
	wet_sunset = "--wet-sunset" in OS.get_cmdline_user_args()
	capture_finish = "--capture-finish" in OS.get_cmdline_user_args()
	capture_both_side_guides = "--capture-both-side-guides" in OS.get_cmdline_user_args()
	capture_side_guide = capture_both_side_guides or "--capture-side-guide" in OS.get_cmdline_user_args()
	for arg in OS.get_cmdline_user_args():
		if arg.begins_with("--port-check="):
			mode = arg.trim_prefix("--port-check=")
		if arg.begins_with("--report="):
			report_path = arg.trim_prefix("--report=")
		if arg.begins_with("--capture="):
			capture = arg.trim_prefix("--capture=")
		if arg.begins_with("--capture-yaw="):
			capture_yaw = arg.trim_prefix("--capture-yaw=").to_float()
		if arg.begins_with("--capture-ssr-off="):
			ssr_comparison = arg.trim_prefix("--capture-ssr-off=")
		if arg.begins_with("--coordinates="):
			coordinates = arg.trim_prefix("--coordinates=")
		if arg.begins_with("--test-profile="):
			profile_name = arg.trim_prefix("--test-profile=")
		if arg.begins_with("--expect-record-title="):
			expected_record_title = arg.trim_prefix("--expect-record-title=")
	if mode not in ["drive", "race", "race-restart", "streamed-race", "record", "menu", "flow", "scenery", "circuit", "focus", "weather", "reopen", "reopen-legacy", "stream", "stream-raw", "map-coverage", "highway", "pause-speed", "underpass", "cache-missing", "cache-invalid", "finish-look"]:
		set_physics_process(false)
		return
	if not report_path.is_empty():
		report = FileAccess.open(report_path, FileAccess.WRITE)
	call_deferred("begin")

func begin() -> void:
	await get_tree().process_frame
	await get_tree().process_frame
	game = get_parent().get_node_or_null("StreetGame")
	if game == null:
		finish("FAIL: меню районов отсутствует", 1)
		return
	if mode == "menu":
		await RenderingServer.frame_post_draw
		take_frame()
		finish("PASS: меню районов отрисовано", 0)
		return
	if mode == "record":
		var saved := find_label(game, "Рекордов:") and (expected_record_title.is_empty() or find_label(game,expected_record_title+" · "))
		finish("PASS: после перезапуска показан сохранённый рекорд" if saved else "FAIL: рекорд отсутствует", 0 if saved else 1)
		return
	if mode == "cache-missing" or mode == "cache-invalid":
		var message := "Не найден кэш карты SaintPetersburg.srtmap." if mode == "cache-missing" else "Не удалось прочитать кэш карты SaintPetersburg.srtmap."
		var shown := find_label(game, message) and find_button(game, "Повторить") != null and game.get_node_or_null("Car") == null
		finish("PASS: показана ошибка кэша карты и доступен повтор" if shown else "FAIL: нет ожидаемой ошибки кэша карты", 0 if shown else 1)
		return
	if mode == "map-coverage":
		await check_map_selection()
		return
	if mode in ["reopen", "reopen-legacy"]:
		var profile := ConfigFile.new()
		var filename := "port-check-" + profile_name if not profile_name.is_empty() else "port-check"
		profile.load("user://" + filename + ".cfg")
		var pose: PackedFloat32Array = profile.get_value("ride", "pose", PackedFloat32Array())
		var resume := find_button(game, "Продолжить поездку")
		if pose.size() != 4 or resume == null:
			finish("FAIL: кнопка сохранённой поездки или её координаты отсутствуют",1)
			return
		saved_position = Vector3(pose[0],pose[1],pose[2])
		click_button(resume)
		return
	if mode == "circuit":
		var city: Dictionary = JSON.parse_string(FileAccess.get_file_as_string("res://assets/city/city.json"))
		var length := INF
		for i in range(city.routes.size()):
			var route: Dictionary = city.routes[i]
			if route.laps > 1 and route.length < length:
				race_index = i
				race_laps = route.laps
				length = route.length
		if not is_finite(length):
			finish("FAIL: нет кольцевого маршрута",1)
			return
		var point: Array = city.routes[race_index].points[0]
		var lat: float = city.center.lat - point[2] / 111320.0
		var lon: float = city.center.lon + point[0] / (111320.0 * cos(deg_to_rad(city.center.lat)))
		coordinates = "%.7f, %.7f" % [lat,lon]
	if mode == "stream" and coordinates.is_empty():
		coordinates = "59.94689, 30.37977"
	if mode == "stream-raw" and coordinates.is_empty():
		coordinates = "59.90597, 30.31822"
	if mode == "highway":
		if coordinates.is_empty():
			coordinates = "59.7474114, 30.3932237"
		for spec in JSON.parse_string(FileAccess.get_file_as_string("res://assets/traffic/fleet.json")):
			traffic_probe_radii[spec.id] = float(spec.wheelRadius)
	if mode == "pause-speed" and coordinates.is_empty():
		coordinates = "59.7474114, 30.3932237"
	if mode == "underpass" and coordinates.is_empty():
		coordinates = "59.8063296, 30.3870689"
	if not coordinates.is_empty():
		var lat_lon := coordinates.split(",")
		click_point(game.VerificationMapPoint(lat_lon[0].to_float(), lat_lon[1].to_float()))
	var button := find_button(game, "Выехать")
	if button == null:
		finish("FAIL: кнопка выезда отсутствует", 1)
		return
	click_button(button)

func click_button(button: Button) -> void:
	click_point(button.get_global_rect().get_center())

func click_point(point: Vector2, button := MOUSE_BUTTON_LEFT) -> void:
	var motion := InputEventMouseMotion.new()
	motion.position = point
	motion.global_position = point
	get_viewport().push_input(motion, true)
	for down in [true, false]:
		var click := InputEventMouseButton.new()
		click.position = point
		click.global_position = point
		click.button_index = button
		click.pressed = down
		get_viewport().push_input(click, true)

func find_button(root: Node, wanted: String) -> Button:
	for child in root.find_children("*", "Button", true, false):
		if child.text == wanted and child.is_visible_in_tree():
			return child
	return null

func find_label(root: Node, wanted: String) -> bool:
	for child in root.find_children("*", "Label", true, false):
		if wanted in child.text and child.is_visible_in_tree():
			return true
	return false

func key(code: Key) -> void:
	var event := InputEventKey.new()
	event.physical_keycode = code
	event.pressed = true
	Input.parse_input_event(event)
	var released := event.duplicate() as InputEventKey
	released.pressed = false
	Input.parse_input_event(released)

func _physics_process(_delta: float) -> void:
	if game != null and mode == "finish-look":
		check_finish_look()
		return
	if game == null or mode not in ["drive", "race", "race-restart", "streamed-race", "flow", "scenery", "circuit", "focus", "weather", "reopen", "reopen-legacy", "stream", "stream-raw", "highway", "pause-speed", "underpass"]:
		return
	ticks += 1
	if mode == "race-restart":
		check_race_restart()
		return
	if mode == "highway":
		check_highway()
		return
	if mode == "pause-speed":
		check_pause_speed()
		return
	if mode == "underpass":
		check_underpass()
		return
	if mode == "stream" or mode == "stream-raw":
		check_stream()
		return

	if mode == "scenery":
		if ticks > 1200:
			finish("FAIL: сцена для проверки окружения не готова",1)
			return
		car = game.get_node_or_null("Car")
		if car != null and not car.freeze:
			stage += 1
			if stage == 1 and is_finite(capture_yaw):
				car.call_deferred("ResetPose",car.position,capture_yaw)
			if stage == 200:
				finish_scenery.call_deferred()
		return
	if mode in ["reopen", "reopen-legacy"]:
		car = game.get_node_or_null("Car")
		if car != null and not car.freeze:
			if mode == "reopen-legacy":
				var new_position := car.position
				var move := Vector2(new_position.x-saved_position.x,new_position.z-saved_position.z).length()
				var road := ray_from(new_position,new_position+Vector3.DOWN*1.5,1)
				var corrected: bool = move < 8 and absf(saved_position.y-new_position.y)>1 and not road.is_empty() and \
					road.collider.get_parent().name == "road"
				finish("PASS: старое сохранение поднято к полотну Московского проспекта, сдвиг %.1f м" % move if corrected else
					"FAIL: старое сохранение не привязано к дороге %s → %s" % [saved_position,new_position],0 if corrected else 1)
				return
			var loaded := car.position.distance_to(saved_position) < 1
			finish("PASS: сохранённая поездка открылась у записанной полосы" if loaded else
				"FAIL: машина появилась в другом месте",0 if loaded else 1)
		elif Time.get_ticks_msec()-verification_started>20000:
			finish("FAIL: сохранённую поездку не удалось загрузить",1)
		return
	if mode == "focus":
		check_focus()
		return
	if mode == "weather":
		check_weather()
		return
	if mode == "flow":
		check_loading_flow()
		return
	if ticks > race_tick_limit:
		finish("FAIL: лимит времени, этап %d, позиция %s, км %.2f" % [stage,car.position if car else Vector3.ZERO,projected/1000],1)
		return
	if stage == 0:
		car = game.get_node_or_null("Car")
		if car == null or car.freeze:
			return
		if mode == "drive":
			if not game.IsGeneratedRoadReady(car.position) or game.get_node("City").find_child("facadeGlass", true, false) == null:
				finish("FAIL: на старте нет сгенерированных дороги и объёмных окон", 1)
				return
			trace("Старт в квартале из тайлов, объёмные окна в сцене")
			for name in ["BrakeLights", "LeftIndicator", "RightIndicator"]:
				var light := car.find_child(name, true, false) as Node3D
				if light == null or light.visible:
					finish("FAIL: световой узел при старте поездки — %s" % name, 1)
					return
		var route: Dictionary
		if mode == "streamed-race":
			var selection: String = game.VerificationStreamedRace()
			if selection.is_empty():
				if Time.get_ticks_msec()-verification_started>24000:
					finish("FAIL: старт на подгруженной карте не появился около позиции %s" % car.position,1)
				return
			route = JSON.parse_string(selection)
			race_laps = route.laps
		else:
			var city: Dictionary = JSON.parse_string(FileAccess.get_file_as_string("res://assets/city/city.json"))
			route = city.routes[race_index]
		start = car.position
		previous = start
		stage = 1
		stage_tick = ticks
		expected_route = route.id
		for lap in range(race_laps):
			for i in range(0 if lap == 0 else 1,route.points.size()):
				var item: Array = route.points[i]
				marks.append(Vector3(item[0],item[1],item[2]))
				if marks.size()>1:
					lengths.append(lengths.back()+marks[-1].distance_to(marks[-2]))
		race_tick_limit = maxi(race_tick_limit, stage_tick + 1200 + ceili(lengths.back() * Engine.physics_ticks_per_second / 8.0))
		return
	var p := car.position
	if mode == "drive":
		if p.distance_to(previous)>3 or p.y<start.y-4:
			finish("FAIL: разрыв у квартала, позиция %s" % p,1)
			return
		previous=p
		cells[Vector2i(floori(p.x/250),floori(-p.z/250))]=true
		projected=maxf(projected,find_projection(p))
		steer(along(projected+15),14.5)
		var milestone := floori(projected/250)
		if milestone>last_progress_log:
			last_progress_log=milestone
			trace("Свободная поездка: %.0f м, %d кварталов" % [projected,cells.size()])
		if p.distance_to(start)>780 and cells.size()>=4:
			if not game.SawPartialCollision() or game.ReleasedBlocks()==0:
				finish("FAIL: не наблюдалась частичная готовность или выгрузка",1)
				return
			finish("PASS: проезд %.0f м, %d кварталов, выгружено %d, проверена раздельная готовность коллизий" %
				[p.distance_to(start),cells.size(),game.ReleasedBlocks()],0)
		elif p.distance_to(start)>110 and not screenshot_saved and not capture.is_empty():
			capture_after_draw.call_deferred()
		return
	if stage == 1:
		if not find_label(game,"Начать заезд"):
			if ticks-stage_tick>400:
				finish("FAIL: приглашение к спринту отсутствует на старте",1)
			return
		key(KEY_E)
		stage=2
		stage_tick=ticks
		previous=p
		return
	if stage == 2:
		if car.freeze or game.VerificationGate()<=0:
			if ticks-stage_tick>1000:
				finish("FAIL: отсчёт или старт не завершился, %s, маршрут '%s', КП %d, блокировка %s, позиция %s" %
					[game.VerificationRaceState(),game.VerificationRoute(),game.VerificationGate(),car.freeze,car.position],1)
			return
		if not find_label(game," / 4"):
			return
		if not find_label(game,"Позиции") or not find_label(game,"Соперник 3"):
			finish("FAIL: после отсчёта не показаны позиции и состав заезда",1)
			return
		if game.VerificationRoute() != expected_route:
			finish("FAIL: стартовал маршрут " + game.VerificationRoute() + " вместо " + expected_route,1)
			return
		stage=3
		last_progress_tick=ticks
		previous=p
	if capture_side_guide and not screenshot_saved:
		var camera := get_viewport().get_camera_3d()
		if camera != null:
			var left_visible := false
			var right_visible := false
			var guide_range := 67.0 if capture_both_side_guides else 28.0
			for panel: MeshInstance3D in get_tree().get_nodes_in_group("race_branch_guide"):
				if not panel.is_visible_in_tree() or panel.global_position.distance_to(p) > guide_range:
					continue
				var view := get_viewport().get_visible_rect().size
				var screen := camera.unproject_position(panel.global_position) / view
				if camera.is_position_behind(panel.global_position) or screen.x < .09 or screen.x > .91 or screen.y < .21 or screen.y > .76:
					continue
				var sight := PhysicsRayQueryParameters3D.create(camera.global_position, panel.global_position, 1)
				if not car.get_world_3d().direct_space_state.intersect_ray(sight).is_empty():
					continue
				if not check_side_guide_clearance(panel):
					finish("FAIL: препятствие на месте направляющей", 1)
					return
				left_visible = left_visible or screen.x < .47
				right_visible = right_visible or screen.x > .53
				if capture_both_side_guides and not (left_visible and right_visible):
					continue
				screenshot_saved = true
				finish_side_guide.call_deferred()
				return
	if find_label(game,"Новый личный рекорд") or find_label(game,"Лучшее время:"):
		if stage == 3:
			if mode == "race" and game.VerificationRivalGates() <= 0:
				finish("FAIL: соперники не засчитали ни одной контрольной точки",1)
				return
			stage = 4
			stage_tick = ticks
		if ticks - stage_tick < 4:
			return
		var resume := find_button(game,"Вернуться на улицы (E)")
		if resume == null or not car.freeze:
			finish("FAIL: на экране результата нет возврата в поездку",1)
			return
		if resume.get_global_rect().intersects(find_button(game,"К карте").get_global_rect()):
			return
		click_button(resume)
		if car.freeze or game.VerificationRaceState().begins_with("Result"):
			finish("FAIL: машина осталась замороженной после результата",1)
			return
		var event := "спринт" if race_laps == 1 else "кольцо, %d круга" % race_laps
		finish("PASS: %s, %.0f м, результат сохранён, машина вернулась в поездку" % [event,lengths.back()],0)
		return
	var recovered := recovery_gate>=0
	if recovered:
		if game.VerificationGate()!=recovery_gate or p.distance_to(previous)>20:
			finish("FAIL: восстановление переместило машину за контрольную точку",1)
			return
		recovery_gate=-1
	if p.distance_to(previous)>3 and not recovered:
		finish("FAIL: позиция игрока изменилась скачком на этапе гонки: %s → %s" % [previous,p],1)
		return
	previous=p
	var pick := find_projection(p)
	if pick>projected:
		projected=pick
	var milestone:=floori(projected/500)
	if milestone>last_progress_log:
		last_progress_log=milestone
		trace("Маршрут: %.0f из %.0f м, контрольная точка %d" % [projected,lengths.back(),game.VerificationGate()])
	if projected>progress_sample+3:
		progress_sample=projected
		last_progress_tick=ticks
	var old_stall := ticks-last_progress_tick>720
	var traffic_detour := ticks-last_avoid<1100
	if mode in ["circuit", "race"] and ticks-last_progress_tick>600 and recoveries<4 and car.linear_velocity.length()<1.5:
		recoveries+=1
		recovery_gate=game.VerificationGate()
		last_progress_tick=ticks
		back_ticks=0
		give_way_until=0
		for action in ["right","left","accelerate","brake"]:
			Input.action_release(action)
		key(KEY_R)
		trace("R вернул машину на полосу у %.0f м, номер контрольной точки сверяется" % projected)
		return
	if old_stall and (not traffic_detour or ticks-last_progress_tick>3600):
		var facing: Vector3 = -car.basis.z
		var ray := PhysicsRayQueryParameters3D.create(p+Vector3.UP*.2,p+Vector3.UP*.2+facing*10,5)
		var hit := car.get_world_3d().direct_space_state.intersect_ray(ray)
		var detail := "свободно"
		if not hit.is_empty():
			var collider := hit.collider as Node
			detail = "%s, %s" % [str(collider.get_path()), str(hit.position)] if collider else "неизвестно"
		finish("FAIL: застревание на %.0f м, КП %d, позиция %s, курс %s, скорость %s, препятствие %s" %
			[projected,game.VerificationGate(),p,facing,car.linear_velocity,detail],1)
		return
	var path_direction: Vector3 = (along(projected+12)-along(projected+1)).normalized()
	var path_right: Vector3 = path_direction.cross(Vector3.UP)
	var bend := approaching_bend()
	var look:=clampf(7+car.linear_velocity.length()*.45,8,17)
	var target:=along(projected+lerpf(look,5.0,bend))
	var future:=along(projected+look+11)
	if ticks-last_progress_tick>120 and ticks-last_avoid>300 and car.linear_velocity.length()<1.5:
		var forward := -car.basis.z
		var other_car := false
		for lateral in [-.78,0.0,.78]:
			var bumper := car.position+car.basis.x*float(lateral)
			if not ray_from(bumper,bumper+forward*10,4).is_empty():
				other_car = true
		var tail := car.position-forward*2.2
		var can_back := ray_from(tail,tail-forward*4,5).is_empty()
		if can_back or other_car:
			give_way_offset=0.0 if not other_car else passing_offset(path_right,path_direction)
			back_ticks=(85 if other_car else 112) if can_back else 0
			back_turn=0.0 if other_car else -signf(car.to_local(target).x)
			give_way_until=projected+28
			last_avoid=ticks
			last_avoid_station=projected
			trace("%s на %.0f м" % ["Объезд обычной машины" if other_car else "Манёвр у края дороги",projected])
	if back_ticks>0:
		back_ticks-=1
		for action in ["right","left","accelerate","brake"]:
			Input.action_release(action)
		if back_ticks<65 and back_turn!=0:
			Input.action_press("right" if back_turn>0 else "left")
		Input.action_press("brake")
		return
	var avoiding:=projected<give_way_until and ticks-last_avoid<720
	if avoiding:
		target+=path_right*give_way_offset
		future+=path_right*give_way_offset
	var tangent := (target-p).normalized()
	var next_tangent := (future-target).normalized()
	var corner:=clampf(tangent.angle_to(next_tangent)/1.2,0,1)
	steer(target,lerpf(8.2 if avoiding else 16.5,5.6,maxf(corner,bend)))
	var capture_at: float = lengths.back()-65 if capture_finish else 125.0
	if not capture_side_guide and projected>capture_at and not screenshot_saved and not capture.is_empty() and (not capture_finish or find_label(game,"Финиш")):
		capture_after_draw.call_deferred()


func check_finish_look() -> void:
	ticks += 1
	if ticks > 2800:
		finish("FAIL: финишная арка не появилась", 1)
		return
	car = game.get_node_or_null("Car")
	if car == null or car.freeze:
		return
	if stage == 0:
		stage = 1
		game.call_deferred("VerificationStartFinishLook")
	elif stage == 1 and game.VerificationFinishVisible() and find_label(game,"Финиш"):
		stage = 2
		save_finish_look.call_deferred()

func save_finish_look() -> void:
	await RenderingServer.frame_post_draw
	take_frame()
	finish("PASS: высокая финишная арка с полупрозрачным флагом", 0)

func check_map_selection() -> void:
	var reset := find_button(game,"Весь город")
	var go := find_button(game,"Выехать")
	if reset == null or go == null:
		finish("FAIL: обзорная карта или кнопка выезда отсутствуют",1)
		return
	var pushkin: Vector2 = game.VerificationMapPoint(59.7057,30.3805)
	if not get_viewport().get_visible_rect().grow(-18).has_point(pushkin):
		finish("FAIL: Пушкин не виден при открытии карты",1)
		return
	if not capture.is_empty():
		await RenderingServer.frame_post_draw
		take_frame()
	click_point(pushkin,MOUSE_BUTTON_WHEEL_UP)
	var anchored: Vector2 = game.VerificationMapPoint(59.7057,30.3805)
	if anchored.distance_to(pushkin)>.5:
		finish("FAIL: приближение уводит выбранную точку из-под указателя",1)
		return
	var offset := Vector2(-82,-55)
	var drag := InputEventMouseButton.new()
	drag.position = anchored
	drag.button_index = MOUSE_BUTTON_RIGHT
	drag.button_mask = MOUSE_BUTTON_MASK_RIGHT
	drag.pressed = true
	get_viewport().push_input(drag,true)
	var motion := InputEventMouseMotion.new()
	motion.position = anchored + offset
	motion.relative = offset
	motion.button_mask = MOUSE_BUTTON_MASK_RIGHT
	get_viewport().push_input(motion,true)
	var release := InputEventMouseButton.new()
	release.position = motion.position
	release.button_index = MOUSE_BUTTON_RIGHT
	get_viewport().push_input(release,true)
	var moved: Vector2 = game.VerificationMapPoint(59.7057,30.3805)
	if moved.distance_to(anchored+offset)>.5:
		finish("FAIL: карта не перемещается правой кнопкой",1)
		return
	click_button(reset)
	click_point(pushkin)
	for field in game.find_children("*","LineEdit",true,false):
		if field.is_visible_in_tree():
			finish("FAIL: на карте остался ручной ввод координат",1)
			return
	if go.disabled or not find_label(game,"Точка на карте"):
		finish("FAIL: клик по Пушкину не выбрал точку выезда",1)
		return
	click_button(go)
	var deadline := Time.get_ticks_msec()+15000
	while Time.get_ticks_msec()<deadline:
		await get_tree().process_frame
		car=game.get_node_or_null("Car")
		if car != null and not car.freeze:
			var distance: float = game.VerificationSpawnDistance(59.7057,30.3805)
			finish("PASS: обзор, приближение, перемещение и выезд в Пушкине, до выбранной точки %.1f м" % distance
				if distance<180 else "FAIL: машина выехала в другом районе",0 if distance<180 else 1)
			return
	finish("FAIL: не удалось открыть Пушкин",1)

func check_stream() -> void:
	car = game.get_node_or_null("Car")
	var raw := mode=="stream-raw"
	if ticks > 2800:
		finish("FAIL: проезд через границу не завершился, позиция %s, динамических кварталов %d" %
			[car.position if car != null else Vector3.ZERO,game.GeneratedBlocks()],1)
		return
	if car == null or car.freeze:
		return
	var p := car.position
	if stage == 0:
		start=p
		previous=p
		stream_lane=clampf((p.x+959) if raw else (p.z+1380),-5.0,4.0)
		stage=1
		trace("Выезд из локального кэша с позиции %s" % p)
	if p.distance_to(previous)>3 or p.y<start.y-3.5:
		finish("FAIL: скачок позиции или провал у границы %s → %s" % [previous,p],1)
		return
	previous=p
	stream_low = minf(stream_low,p.y)
	stream_high = maxf(stream_high,p.y)
	if ticks % 240 == 0:
		var ground := ray_from(p,p+Vector3.DOWN*2.5,1)
		var front := ray_from(p,p-car.basis.z*3,5)
		trace("Позиция %s, скорость %s, контакт %s, нормаль %s, колёса на земле %s, газ %s, вперёд %s, препятствие %s" % [
			p,car.linear_velocity,ground.collider.get_parent().name if not ground.is_empty() else "нет",
			ground.get("normal",Vector3.ZERO),car.get("Grounded"),Input.is_action_pressed("accelerate"),
			-car.basis.z,front.collider.name if not front.is_empty() else "нет"])
		if not car.get("Grounded"):
			var contacts: Array = []
			for i in range(4):
				var wheel: Node3D = car.find_child("Wheel%d" % i,true,false)
				var local := car.to_local(wheel.global_position)
				var mount := car.to_global(Vector3(local.x,.05,local.z))
				var hit := ray_from(mount+Vector3.UP*2,mount+Vector3.DOWN*2,1)
				contacts.append([] if hit.is_empty() else [hit.collider.get_parent().name,mount.distance_to(hit.position),hit.normal.y])
			var footprint := PhysicsShapeQueryParameters3D.new()
			var chassis := BoxShape3D.new()
			chassis.size = Vector3(1.88,.76,4.28)
			footprint.shape=chassis
			footprint.transform=car.global_transform
			footprint.collision_mask=5
			footprint.exclude=[car.get_rid()]
			var chassis_hits := car.get_world_3d().direct_space_state.intersect_shape(footprint)
			trace("Луч в центре: %s. Колёса: %s. Опора кузова %s" % [ground.get("position",Vector3.ZERO),contacts,
				chassis_hits.map(func(hit): return str(hit.collider.get_path()))])
	var cell := floori((p.z if raw else p.x)/250)
	if (p.z>3003 if raw else p.x>2503) and game.IsGeneratedRoadReady(p):
		if not streamed_cells.has(cell):
			streamed_cells[cell]=true
			trace("Колёса на квартале из кэша, %s" % p)
		if (p.z>3280 if raw else p.x>2516) and not screenshot_saved and not capture.is_empty():
			capture_after_draw.call_deferred()
	var look := p.z+14
	var x := -959.0+maxf(0,look-3159)*.03+stream_lane
	var reached := p.z>3490 and p.distance_to(start)>290 if raw else p.x>2531 and p.distance_to(start)>55
	if reached and streamed_cells.size()>=(2 if raw else 1) and game.GeneratedBlocks()>=4:
		if raw:
			var rise := stream_high-stream_low
			trace("Московский проспект в движении: диапазон высоты машины %.2f м" % rise)
			if rise>1.0:
				finish("FAIL: ложный подъём на дороге",1)
				return
		finish("PASS: %.0f м, %s, %d разных нативных квартала под колёсами, собрано %d" %
			[p.distance_to(start),"по кварталам из кэша" if raw else "переход за прежнюю границу карты",
			streamed_cells.size(),game.GeneratedBlocks()],0)
		return
	var target := Vector3(x,p.y,look) if raw else Vector3(p.x+14,p.y,-1380+maxf(0,p.x+14-2440)*.021+stream_lane)
	steer(target,13.5)

func ray_from(from: Vector3, to: Vector3, mask: int) -> Dictionary:
	var ray := PhysicsRayQueryParameters3D.create(from+Vector3.UP*.05,to+Vector3.UP*.05,mask)
	ray.hit_from_inside=true
	return car.get_world_3d().direct_space_state.intersect_ray(ray)

func passing_offset(right: Vector3, forward: Vector3) -> float:
	if absf(projected-last_avoid_station)<3 and give_way_offset!=0:
		return -give_way_offset
	var side := car.position+right*4
	return 4.0 if ray_from(side,side+forward*16,5).is_empty() else -4.0

func approaching_bend() -> float:
	var bend := 0.0
	for i in range(1,lengths.size()-1):
		var ahead := lengths[i]-projected
		if ahead < -3:
			continue
		if ahead > 35:
			break
		var before := (marks[i]-marks[i-1]).normalized()
		var after := (marks[i+1]-marks[i]).normalized()
		var weight := 1.0-maxf(ahead-9,0)/26
		bend=maxf(bend,clampf(before.angle_to(after)/1.2,0,1)*weight)
	return bend

func steer(target: Vector3, speed: float) -> void:
	var local := car.to_local(target)
	var turn := clampf(atan2(local.x,-local.z)*2.4,-1,1)
	var forward_speed := car.linear_velocity.dot(-car.basis.z)
	for action in ["right","left","accelerate","brake"]:
		Input.action_release(action)
	Input.action_press("right" if turn>0 else "left",absf(turn))
	if forward_speed<speed:
		Input.action_press("accelerate")
	elif forward_speed>speed+1.8:
		Input.action_press("brake")

func find_projection(p: Vector3) -> float:
	var distance:=INF
	var progress:=projected
	for i in range(1,marks.size()):
		if lengths[i]<projected-25 or lengths[i-1]>projected+72:
			continue
		var a:=marks[i-1]
		var ab:=marks[i]-a
		var t:=clampf((p-a).dot(ab)/maxf(.001,ab.length_squared()),0,1)
		var delta:=p.distance_squared_to(a+ab*t)
		if delta<distance:
			distance=delta
			progress=lerpf(lengths[i-1],lengths[i],t)
	return progress

func along(at: float) -> Vector3:
	for i in range(1,lengths.size()):
		if lengths[i]>=at:
			return marks[i-1].lerp(marks[i],(at-lengths[i-1])/maxf(.001,lengths[i]-lengths[i-1]))
	return marks[-1]+(marks[-1]-marks[-2]).normalized()*maxf(0,at-lengths[-1])

func capture_after_draw() -> void:
	if screenshot_saved:
		return
	screenshot_saved=true
	await RenderingServer.frame_post_draw
	take_frame()

func check_highway() -> void:
	car = game.get_node_or_null("Car")
	if ticks > 2400:
		finish("FAIL: шоссе не загрузилось",1)
		return
	if car == null or car.freeze:
		return
	stage += 1
	if stage == 1:
		start = car.position
		trace("Старт на Петербургском шоссе %s, курс %s" % [start,-car.global_basis.z])
	if stage == 60 and not wet_sunset:
		var dry := check_asphalt(0.0)
		var materials := check_vehicle_materials(car)
		var environment: Environment = get_parent().get_node("Day").environment
		if not (dry and materials) or environment.ssr_enabled:
			finish("FAIL: сухой асфальт %s · материалы игрока %s · SSR %s" % [dry, materials, environment.ssr_enabled],1)
			return
		var model := load("res://assets/traffic/urban-hatch.glb") as PackedScene
		if model == null:
			finish("FAIL: отсутствует модель хэтчбека",1)
			return
		var focus_car := model.instantiate()
		var mounts := check_vehicle_mounts(car) and check_vehicle_mounts(focus_car)
		focus_car.free()
		if not mounts:
			finish("FAIL: GLB не сохранил крепления колёс, стоп-сигналов или спойлера",1)
			return
	if wet_sunset and stage == 60 and not check_wet_sunset():
		finish("FAIL: мокрый закат на Петербургском шоссе не включился", 1)
		return
	if stage >= 360 and stage < 840 and car.linear_velocity.length() < 14:
		Input.action_press("accelerate")
	else:
		Input.action_release("accelerate")
	var heading := -car.global_basis.z
	var visible_traffic := {}
	for node in game.get_children():
		var vehicle := node as RigidBody3D
		if vehicle == null or not vehicle.visible or not str(vehicle.name).contains("Traffic_"):
			continue
		var delta := vehicle.global_position - car.global_position
		visible_traffic[vehicle.get_instance_id()] = vehicle.global_position
		if delta.length_squared() > 110 * 110 or delta.dot(heading) < -5 or absf(delta.dot(car.global_basis.x)) > 18:
			continue
		var kind := str(vehicle.name).split("Traffic_")[-1].split("_")[0]
		var radius: float = traffic_probe_radii.get(kind,.36)
		var total := 0.0
		var count := 0
		for joint in vehicle.find_children("Wheel?", "Node3D", true, false):
			var center: Vector3 = joint.global_position
			var hit := ray_from(center + Vector3.UP,center + Vector3.DOWN * 5,1)
			if hit.is_empty() or (hit.normal as Vector3).y < .65:
				continue
			if str((hit.collider as Node).get_parent().name) not in ["road","junction","structures"]:
				continue
			total += center.y - radius - (hit.position as Vector3).y
			count += 1
		if count < 3:
			continue
		traffic_probe_samples += 1
		var gap := total / count
		if gap > traffic_probe_gap + .06:
			traffic_probe_gap = gap
			trace("Трафик %.2f м · %s · замёрз %s · позиция %s · шаг %d" %
				[gap,vehicle.name,vehicle.freeze,vehicle.position,stage])
			if not capture.is_empty():
				take_highway_frame.call_deferred()
	for id in traffic_previous:
		if visible_traffic.has(id):
			continue
		var delta: Vector3 = traffic_previous[id] - car.global_position
		if delta.dot(heading) > 4 and delta.length_squared() < 110 * 110 and absf(delta.dot(car.global_basis.x)) < 18:
			traffic_disappeared += 1
			trace("Машина исчезла перед игроком в %.1f м, позиция %s" % [delta.length(),traffic_previous[id]])
	traffic_previous = visible_traffic
	if stage % 40 == 0 and not far_road:
		var city_node := game.get_node_or_null("City")
		if city_node != null:
			for block in city_node.get_children():
				if not str(block.name).begins_with("stream_") or not block.has_node("road"):
					continue
				var parts := str(block.name).split("_")
				var offset := Vector3((int(parts[1])+.5)*250,car.position.y,-(int(parts[2])+.5)*250)-car.position
				if offset.dot(heading) > 690 and absf(offset.dot(car.global_basis.x)) < 180:
					far_road = true
					break
	if stage == 950:
		var traffic_cars := game.get_children().filter(func(node): return str(node.name).begins_with("Traffic_"))
		if traffic_cars.is_empty() or not traffic_cars.all(check_vehicle_materials):
			finish("FAIL: материалы машин трафика отличаются от настроек кузова игрока",1)
			return
		if traffic_probe_gap < .35 and not capture.is_empty():
			if wet_sunset and not ssr_comparison.is_empty() and RenderingServer.get_current_rendering_method() == "forward_plus":
				take_ssr_comparison.call_deferred()
			else:
				take_highway_frame.call_deferred()
		stage += 1
	elif stage == 960:
		var valid := traffic_probe_samples > 60 and traffic_probe_gap <= .35 and car.position.distance_to(start) > 55 and traffic_disappeared == 0 and far_road
		finish("%s: движение %.0f м, %d положений трафика, зазор %.2f м, исчезновений впереди %d, дорога за 690 м %s" %
			["PASS" if valid else "FAIL",car.position.distance_to(start),traffic_probe_samples,traffic_probe_gap,traffic_disappeared,far_road],0 if valid else 1)

func check_underpass() -> void:
	car = game.get_node_or_null("Car")
	if ticks > 2100:
		Input.action_release("accelerate")
		finish("FAIL: завис проезд под перекрытием, позиция %s" % [car.position if car != null else "нет машины"],1)
		return
	if car == null or car.freeze or not car.Grounded:
		return
	stage += 1
	if stage == 1:
		start = car.position
		trace("Старт проезда %s, курс %s" % [start,-car.global_basis.z])
		if is_finite(capture_yaw):
			car.call_deferred("ResetPose",car.position,capture_yaw)
	if stage < 240:
		return
	if car.linear_velocity.length() < 12:
		Input.action_press("accelerate")
	else:
		Input.action_release("accelerate")
	var hit := ray_from(car.position + Vector3.UP*1.4,car.position + Vector3.UP*11,1)
	if not underpass_ceiling and not hit.is_empty():
		underpass_ceiling = true
		trace("Перекрытие над кузовом на %.2f м · %s" % [(hit.position as Vector3).y-car.position.y,hit.collider.get_parent().name])
		if not capture.is_empty():
			capture_after_draw.call_deferred()
	var progress := start.distance_to(car.position)
	if progress > 58 and underpass_ceiling:
		Input.action_release("accelerate")
		finish("PASS: проехал %.1f м через проезд под перекрытием; колёса на дороге" % progress,0)

func check_wet_sunset() -> bool:
	var environment: Environment = get_parent().get_node("Day").environment
	var sun: DirectionalLight3D = get_parent().get_node("Sun")
	var reflections: bool = DisplayServer.get_name() != "headless" and RenderingServer.get_current_rendering_method() == "forward_plus"
	if environment.ssr_enabled != reflections or sun.basis.z.x >= 0.0 or sun.basis.z.y < .10 or sun.basis.z.y > .18:
		return false
	for mesh in game.get_node("City").find_children("road", "MeshInstance3D", true, false):
		var material := (mesh as MeshInstance3D).material_override as ShaderMaterial
		if material != null and material.shader.resource_path == "res://WetAsphalt.gdshader":
			trace("Мокрый асфальт · %s · SSR %s" % [RenderingServer.get_current_rendering_method(), reflections])
			return true
	return false

func check_asphalt(wetness: float) -> bool:
	var count := 0
	for mesh in game.get_node("City").find_children("road*", "MeshInstance3D", true, false):
		var material := (mesh as MeshInstance3D).get_active_material(0) as ShaderMaterial
		if material == null or material.shader.resource_path != "res://WetAsphalt.gdshader":
			return false
		if not is_equal_approx(float(material.get_shader_parameter("wetness")), wetness):
			return false
		count += 1
	return count > 0

func check_vehicle_materials(vehicle: Node) -> bool:
	var paint := false
	var glass := false
	var brake := false
	const vehicle_reflection_layer := 2
	const city_capture_layer := 1
	for mesh in vehicle.find_children("*", "MeshInstance3D", true, false):
		var material := (mesh as MeshInstance3D).get_active_material(0) as BaseMaterial3D
		if material == null:
			continue
		var material_name := material.resource_name
		var receives_probe: bool = (mesh.layers & vehicle_reflection_layer) != 0 and (mesh.layers & city_capture_layer) == 0
		if material_name.ends_with("-paint"):
			paint = material.clearcoat_enabled and receives_probe
		elif material_name.ends_with("-glass"):
			glass = (is_equal_approx(material.roughness, 0.07) and is_zero_approx(material.metallic)
				and is_equal_approx(material.metallic_specular, 0.73) and not material.clearcoat_enabled
				and receives_probe)
		elif material_name.ends_with("-brake"):
			brake = material.emission_enabled and material.emission_energy_multiplier > 1.0
		if paint and glass and brake:
			return true
	trace("Материалы %s · лак %s · стекло %s · стоп-сигнал %s" % [vehicle.name, paint, glass, brake])
	return false

func check_vehicle_mounts(vehicle: Node) -> bool:
	for mount in ["Wheel0", "Wheel1", "Wheel2", "Wheel3", "BrakeLights", "RearSpoiler"]:
		var part := vehicle.find_child(mount, true, false)
		if part == null or part.find_children("*", "MeshInstance3D", true, false).is_empty():
			return false
	return true

func take_ssr_comparison() -> void:
	if DisplayServer.get_name() == "headless":
		return
	var environment: Environment = get_parent().get_node("Day").environment
	get_tree().paused = true
	await RenderingServer.frame_post_draw
	take_frame()
	environment.ssr_enabled = false
	await RenderingServer.frame_post_draw
	var result := get_viewport().get_texture().get_image().save_png(ssr_comparison)
	environment.ssr_enabled = true
	get_tree().paused = false
	if result != OK:
		finish("FAIL: не удалось сохранить кадр без экранных отражений",1)

func take_highway_frame() -> void:
	await RenderingServer.frame_post_draw
	take_frame()

func check_pause_speed() -> void:
	if ticks > 1700:
		finish("FAIL: машина не вышла из паузы",1)
		return
	if stage == 0:
		car = game.get_node_or_null("Car")
		if car == null or car.freeze or not car.Grounded:
			return
		motion_before_pause = -car.global_basis.z * (200.0 / 3.6)
		spin_before_pause = Vector3(0,0.2,0)
		car.linear_velocity = motion_before_pause
		car.angular_velocity = spin_before_pause
		Input.action_press("accelerate")
		click_button(find_button(game,"Esc · Пауза"))
		stage_tick = ticks
		stage = 1
	elif stage == 1 and ticks - stage_tick >= 45:
		if not car.freeze or Input.is_action_pressed("accelerate"):
			finish("FAIL: пауза не удержала кузов или не отпустила газ",1)
			return
		var settings := find_button(game,"Настройки")
		if settings == null or find_button(game,"Восстановить машину (R)") == null or \
				find_button(game,"К карте") == null or find_button(game,"Покинуть заезд") != null:
			finish("FAIL: действия свободной поездки не видны сразу на паузе",1)
			return
		click_button(settings)
		stage = 2
	elif stage == 2:
		var back := find_button(game,"Назад к паузе")
		if back == null or not car.freeze:
			finish("FAIL: настройки прервали паузу",1)
			return
		click_button(back)
		stage = 3
	elif stage == 3:
		var resume := find_button(game,"Продолжить")
		if resume == null:
			finish("FAIL: из настроек не удалось вернуться к паузе",1)
			return
		click_button(resume)
		if car.linear_velocity.distance_to(motion_before_pause) > .05 or \
				car.angular_velocity.distance_to(spin_before_pause) > .05:
			finish("FAIL: нажатие «Продолжить» изменило скорость до следующего кадра",1)
			return
		stage = 4
	elif stage == 4 and not car.freeze:
		var restored := car.linear_velocity.distance_to(motion_before_pause) < 1.5 and car.angular_velocity.distance_to(spin_before_pause) < .18
		finish("%s: после паузы на 200 км/ч скорость %.1f км/ч, вращение %s" %
			["PASS" if restored else "FAIL",car.linear_velocity.length()*3.6,str(car.angular_velocity)],0 if restored else 1)

func take_frame() -> void:
	if capture.is_empty():
		return
	var image := get_viewport().get_texture().get_image()
	if image == null or image.is_empty() or image.save_png(capture)!=OK:
		trace("FAIL: кадр не сохранён")
	else:
		trace("Кадр: %s × %s" % [image.get_width(),image.get_height()])

func check_side_guide_clearance(panel: MeshInstance3D) -> bool:
	var normal := panel.global_basis.z.normalized()
	var center := panel.global_position - Vector3.UP * .72
	for direction in [-1, 1]:
		var start_ray: Vector3 = center + normal * direction * 2.5
		var end_ray: Vector3 = center - normal * direction * 2.5
		var ray := PhysicsRayQueryParameters3D.create(start_ray, end_ray, 1)
		if not car.get_world_3d().direct_space_state.intersect_ray(ray).is_empty():
			return false
	return true

func finish_side_guide() -> void:
	await RenderingServer.frame_post_draw
	take_frame()
	await get_tree().process_frame
	finish("PASS: в заезде видны стрелки слева и справа, оба проезда открыты" if capture_both_side_guides else
		"PASS: направляющая видна в заезде, проезд открыт с обеих сторон", 0)

func finish_scenery() -> void:
	await RenderingServer.frame_post_draw
	take_frame()
	var crowns := game.find_children("TreeCanopies","MultiMeshInstance3D",true,false).size()
	for batch in game.find_children("*Near", "MultiMeshInstance3D", true, false):
		if batch.get_parent().name == "Trees":
			crowns += 1
	if "--park-shade-check" in OS.get_cmdline_user_args():
		var shadows := game.find_children("TreeGroundShade", "MeshInstance3D", true, false).size()
		if crowns > 0 and shadows > 0:
			finish("PASS: посадка отрисована, пакеты крон %d, пакеты контактных теней %d" % [crowns, shadows], 0)
		else:
			finish("FAIL: кроны или контактные тени отсутствуют", 1)
		return
	var motors := game.find_children("Traffic_*","RigidBody3D",true,false).size()
	if crowns > 0 and motors > 0:
		finish("PASS: кварталы с кронами %d, машины трафика %d" % [crowns,motors],0)
	else:
		finish("FAIL: кроны или трафик отсутствуют",1)

func check_race_restart() -> void:
	if ticks > 3600:
		finish("FAIL: рестарт, этап %d, состояние %s" % [stage, game.VerificationRaceState()], 1)
		return
	car = game.get_node_or_null("Car")
	if car == null:
		return
	if stage == 0:
		if car.freeze or not find_label(game, "Начать заезд"):
			return
		key(KEY_ESCAPE)
		stage = 1
	elif stage == 1:
		if not find_button(game, "Продолжить"):
			return
		if find_button(game, "Рестарт"):
			finish("FAIL: «Рестарт» виден в свободной поездке", 1)
			return
		key(KEY_ESCAPE)
		car.call_deferred("ResetPose", car.position + car.basis.z * 22, car.rotation.y)
		stage = 2
	elif stage == 2:
		if car.freeze or not find_label(game, "Начать заезд"):
			return
		previous = car.position
		key(KEY_E)
		stage = 3
		stage_tick = ticks
	elif stage == 3:
		if ticks - stage_tick < 5 or not car.freeze or game.VerificationGate() != 1:
			return
		start = car.position
		if start.distance_to(previous) < 6 or car.linear_velocity.length() > .1:
			finish("FAIL: после E машина осталась в точке нажатия (%s → %s)" % [previous, start], 1)
			return
		expected_route = game.VerificationRoute()
		stage = 4
	elif stage == 4:
		if car.freeze or not find_label(game, "Точка 1 /"):
			return
		var gate := game.find_child("RaceCheckpoint", true, false) as Node3D
		var forward := -gate.global_basis.z
		var bar := gate.get_child(0) as Node3D
		saved_position = gate.basis.x * (bar.scale.x / 2 + 2.5) + Vector3.UP * .85
		car.call_deferred("ResetPose", gate.position - forward * 5 + saved_position, gate.rotation.y)
		stage = 5
		stage_tick = ticks
	elif stage == 5:
		if ticks - stage_tick < 5:
			return
		var gate := game.find_child("RaceCheckpoint", true, false) as Node3D
		car.call_deferred("ResetPose", gate.position - gate.global_basis.z * 19 + saved_position, gate.rotation.y)
		stage = 6
		stage_tick = ticks
	elif stage == 6:
		var hint := game.find_child("RaceManeuver", true, false) as Label
		if game.VerificationGate() != 1 or ticks - stage_tick > 75:
			finish("FAIL: при пропуске точки не появилась подсказка о возврате", 1)
			return
		if not hint.visible or not hint.text.begins_with("↶"):
			return
		var gate := game.find_child("RaceCheckpoint", true, false) as Node3D
		car.call_deferred("ResetPose", gate.position + gate.global_basis.z * 5 + Vector3.UP * .85, gate.rotation.y)
		stage = 7
		stage_tick = ticks
	elif stage == 7:
		if ticks - stage_tick < 5:
			return
		var gate := game.find_child("RaceCheckpoint", true, false) as Node3D
		car.call_deferred("ResetPose", gate.position - gate.global_basis.z * 3 + Vector3.UP * .85, gate.rotation.y)
		stage = 8
		stage_tick = ticks
	elif stage == 8:
		if game.VerificationGate() != 2:
			if ticks - stage_tick > 80:
				finish("FAIL: контрольная точка после стартовой решётки не засчитана", 1)
			return
		var notice := game.find_child("RaceCheckpointNotice", true, false) as Label
		var hint := game.find_child("RaceManeuver", true, false) as Label
		if not (notice.visible and hint.visible):
			if ticks - stage_tick > 45:
				finish("FAIL: уведомление о точке скрывает навигацию", 1)
			return
		if notice.get_global_rect().intersects(hint.get_global_rect()):
			finish("FAIL: уведомление и навигация перекрываются", 1)
			return
		click_button(find_button(game, "Esc · Пауза"))
		stage = 9
		stage_tick = ticks
	elif stage == 9:
		if ticks - stage_tick < 5:
			return
		var resume := find_button(game, "Продолжить")
		var restart := find_button(game, "Рестарт")
		if resume == null or restart == null:
			if ticks - stage_tick > 100:
				finish("FAIL: не показана пауза заезда с «Рестартом», состояние %s" % game.VerificationRaceState(), 1)
			return
		if restart.get_index() != resume.get_index() + 1:
			finish("FAIL: «Рестарт» стоит не после «Продолжить»", 1)
			return
		if not capture.is_empty() and not screenshot_saved:
			stage = 11
			capture_restart_menu.call_deferred()
			return
		click_button(restart)
		stage = 10
		stage_tick = ticks
	elif stage == 10:
		if ticks - stage_tick < 5:
			return
		var ok: bool = car.freeze and game.VerificationGate() == 1 and game.VerificationRoute() == expected_route and \
			car.position.distance_to(start) < .1 and not find_button(game, "Рестарт")
		finish("PASS: стартовая решётка, возврат к пропущенной точке, уведомление рядом с навигацией и рестарт" if ok else
			"FAIL: рестарт не восстановил стартовую позицию и отсчёт", 0 if ok else 1)

func capture_restart_menu() -> void:
	await RenderingServer.frame_post_draw
	take_frame()
	screenshot_saved = true
	stage = 9

func check_focus() -> void:
	if ticks > 1200:
		finish("FAIL: окно не завершило переход фокуса, этап %d, %s" % [stage,game.VerificationFocus()], 1)
		return
	if stage == 0:
		car = game.get_node_or_null("Car")
		if car == null or car.freeze:
			return
		Input.action_press("accelerate")
		stage = 1
		open_focus_window.call_deferred()
	elif stage == 1:
		if not car.freeze or not find_label(game,"Пауза"):
			return
		if Input.is_action_pressed("accelerate"):
			finish("FAIL: при потере фокуса остался зажат газ", 1)
			return
		stage = 2
		stage_tick = ticks
		focus_window.hide()
		focus_window.queue_free()
		get_tree().root.grab_focus.call_deferred()
	elif stage == 2:
		if not get_tree().root.has_focus():
			stage_tick = ticks
			if ticks % 15 == 0:
				get_tree().root.grab_focus.call_deferred()
			return
		if is_instance_valid(focus_window) or ticks-stage_tick<6:
			return
		trace("Возврат окна перед Esc: %s" % game.VerificationFocus())
		key(KEY_ESCAPE)
		stage = 3
	elif stage == 3 and not car.freeze:
		var echo := InputEventKey.new()
		echo.physical_keycode = KEY_W
		echo.pressed = true
		echo.echo = true
		Input.parse_input_event(echo)
		stage = 4
	elif stage == 4:
		var released := not Input.is_action_pressed("accelerate")
		finish("PASS: второе окно забрало фокус, поездка на паузе, повтор удержанной W не даёт газ" if released else
			"FAIL: после возврата в окно повтор W снова даёт газ",0 if released else 1)

func open_focus_window() -> void:
	get_tree().root.gui_embed_subwindows = false
	focus_window = Window.new()
	focus_window.title = "Street Racer · проверка фокуса"
	focus_window.size = Vector2i(300, 140)
	focus_window.transient = true
	get_tree().root.add_child(focus_window)
	focus_window.grab_focus()

func check_weather() -> void:
	if ticks > 1200:
		finish("FAIL: не завершилась проверка ночного дождя",1)
		return
	if stage == 0:
		car = game.get_node_or_null("Car")
		if car == null or car.freeze:
			return
		key(KEY_ESCAPE)
		stage = 1
	elif stage == 1:
		var settings := find_button(game,"Настройки")
		if settings == null:
			return
		settings.pressed.emit()
		stage = 2
	elif stage == 2:
		var back := find_button(game,"Назад к паузе")
		if back == null:
			return
		for control in game.find_children("*","OptionButton",true,false):
			if control.is_visible_in_tree() and control.item_count > 3 and control.get_item_text(3) == "Дождь":
				control.select(3)
				control.item_selected.emit(3)
		for clock in game.find_children("*","SpinBox",true,false):
			if clock.is_visible_in_tree():
				clock.value = 2
		back.pressed.emit()
		stage = 3
	elif stage == 3:
		var resume := find_button(game,"Продолжить")
		if resume == null:
			return
		resume.pressed.emit()
		stage = 4
	elif stage == 4:
		var rain := game.find_children("*","GPUParticles3D",true,false)
		var light := car.get_node_or_null("Headlight") as SpotLight3D
		var sound := game.find_children("*","AudioStreamPlayer",true,false)
		if rain.is_empty() or light == null or not light.visible:
			return
		if sound.is_empty() or not sound[0].playing:
			finish("FAIL: генератор звука двигателя не запущен в графической сцене",1)
			return
		var lights := game.find_children("*","OmniLight3D",true,false)
		var lit := lights.filter(func(lamp: OmniLight3D): return lamp.visible and lamp.light_energy > 0)
		if lit.size() != 4:
			finish("FAIL: ожидались четыре фонаря с освещением, найдено %d" % lit.size(),1)
			return
		var farthest_ahead := 0.0
		for lamp in lit:
			farthest_ahead = maxf(farthest_ahead, (lamp.global_position - car.global_position).dot(-car.global_basis.z))
		if farthest_ahead < 25:
			finish("FAIL: ночью свет не распределён вперёд по улице",1)
			return
		trace("Дальний активный фонарь в %.0f м по направлению движения" % farthest_ahead)
		if not find_label(game,"02:00 · Дождь · Мокрая дорога"):
			finish("FAIL: нет подписи часов и мокрой дороги",1)
			return
		if not check_asphalt(1.0):
			finish("FAIL: дождь не обновил материал дорожного покрытия",1)
			return
		var environment: Environment = get_parent().get_node("Day").environment
		if environment.ssr_enabled != (RenderingServer.get_current_rendering_method() == "forward_plus"):
			finish("FAIL: экранные отражения дождя не соответствуют выбранному рендереру",1)
			return
		var sun: DirectionalLight3D = get_parent().get_node("Sun")
		if sun.basis.z.y >= 0.0 or not is_zero_approx(sun.light_energy):
			finish("FAIL: ночью солнце освещает дорогу",1)
			return
		stage = 5
		Input.action_press("accelerate")
		Input.action_press("boost")
	elif stage == 5:
		var jets := car.get_node_or_null("ExhaustOutlet/NitroJets") as Node3D
		if jets == null or jets.get_child_count() != 2:
			finish("FAIL: не найдены две струи нитро",1)
			return
		if not jets.visible:
			return
		Input.action_release("boost")
		Input.action_release("accelerate")
		key(KEY_ESCAPE)
		stage = 6
	elif stage == 6:
		var jets := car.get_node("ExhaustOutlet/NitroJets") as Node3D
		if not car.freeze or not find_label(game,"Пауза"):
			return
		if jets.visible:
			finish("FAIL: при паузе нитро осталось видимым",1)
			return
		key(KEY_ESCAPE)
		stage = 7
	elif stage == 7:
		if car.freeze or find_label(game,"Пауза"):
			return
		stage = 8
		finish_weather.call_deferred()

func finish_weather() -> void:
	Input.action_press("brake")
	await get_tree().physics_frame
	await get_tree().physics_frame
	await RenderingServer.frame_post_draw
	var braking := car.find_child("BrakeLights", true, false) as Node3D
	if braking == null or not braking.visible:
		Input.action_release("brake")
		finish("FAIL: при торможении не включились стоп-сигналы",1)
		return
	take_frame()
	Input.action_release("brake")
	finish("PASS: дождь обновляет материал дороги, фары и четыре фонаря освещают дорогу, стоп-сигналы включаются при торможении, звук и пауза работают",0)

func trace(message: String) -> void:
	print(message)
	if report:
		report.store_line(message)
		report.flush()

func finish(message: String, code: int) -> void:
	trace(message)
	set_physics_process(false)
	if is_instance_valid(game):
		game.RequestQuit.call_deferred(code)
	else:
		get_tree().quit(code)

func check_loading_flow() -> void:
	if ticks>1200:
		finish("FAIL: отмена, повтор или пауза, этап %d" % stage,1)
		return
	if stage==0 and find_label(game,"Геометрия:"):
		click_button(find_button(game,"Отменить"))
		stage=1
		return
	if stage==1 and find_button(game,"Выехать"):
		click_point(Vector2(get_viewport().get_visible_rect().end.x - 60, 125))
		stage=2
		return
	if stage==2 and find_label(game,"Точка вне сохранённой карты"):
		if not find_button(game,"Выехать").disabled:
			finish("FAIL: выезд доступен за границами карты",1)
			return
		click_point(game.VerificationMapPoint(59.93454,30.32644))
		stage=3
		return
	if stage==3 and find_button(game,"Выехать"):
		click_button(find_button(game,"Выехать"))
		stage=4
		return
	if stage==4:
		car=game.get_node_or_null("Car")
		if car and not car.freeze:
			Input.action_press("accelerate")
			key(KEY_ESCAPE)
			stage=5
		return
	if stage==5 and car.freeze and find_button(game,"Продолжить"):
		var resume := find_button(game,"Продолжить")
		if resume.get_global_rect().intersects(find_button(game,"К карте").get_global_rect()):
			return
		flow_paused=not Input.is_action_pressed("accelerate")
		click_button(resume)
		stage=6
		return
	if stage==6 and not is_instance_valid(car):
		finish("FAIL: нажатие «Продолжить» отправило к карте",1)
		return
	if stage==6 and not car.freeze:
		if flow_paused and not Input.is_action_pressed("accelerate") and game.SawPartialCollision():
			finish("PASS: частичная готовность, отмена, выбор за границей карты, новый выезд и пауза со сбросом газа",0)
		else:
			finish("FAIL: при паузе или загрузке не было ожидаемого перехода",1)
