extends SceneTree

var failures := []
var output := ""
var game: Node
const WATER := Color("#397d94")
const DENSITY := [Color("#c7b9a7"), Color("#b39d89"), Color("#9d806c")]

func _initialize() -> void:
	for arg in OS.get_cmdline_user_args():
		if arg.begins_with("--capture-dir="):
			output = arg.trim_prefix("--capture-dir=")
	run.call_deferred()

func run() -> void:
	var scene := (load("res://Drive.tscn") as PackedScene).instantiate()
	root.add_child(scene)
	await process_frame
	game = scene.get_node("StreetGame")

	var overview := await frame("overview")
	expect_pixel(overview, 59.94298, 30.312, WATER, "Нева на общей карте")
	expect_pixel(overview, 59.98205, 30.1475, WATER, "Финский залив на общей карте")
	expect_pixel(overview, 59.993, 30.882, Color("#2a3d41"), "Дымка вне покрытия")
	Input.emulate_mouse_from_touch = true
	var focus: Vector2 = game.VerificationMapPoint(59.943, 30.315)
	await check_map_touch(focus)
	press_button("Весь город")
	await process_frame
	for i in range(13):
		var zoom := InputEventMouseButton.new()
		zoom.position = focus
		zoom.button_index = MOUSE_BUTTON_WHEEL_UP
		zoom.pressed = true
		root.push_input(zoom, true)
	var loading := await frame("zoom-loading")
	check(not has_density_cell(loading), "При зуме нет крупных ячеек застройки")
	await create_timer(3).timeout
	var detail := await frame("zoom-ready")
	check(has_color(detail, [DENSITY[2]]), "При зуме видны контуры зданий")
	expect_pixel(detail, 59.94298, 30.312, WATER, "Нева при приближении")
	press_button("Весь город")
	var reset := await frame("zoom-reset")
	expect_pixel(reset, 59.98205, 30.1475, WATER, "Залив после возврата к обзору")

	var start: Vector2 = game.VerificationMapPoint(59.9400, 30.3153)
	touch(0, start, true)
	touch(0, start, false)
	await frame("start-selected")
	press_button("Выехать")
	var end := Time.get_ticks_msec() + 30000
	while Time.get_ticks_msec() < end:
		await process_frame
		var car := game.get_node_or_null("Car") as RigidBody3D
		if car != null and not car.freeze and game.GeneratedBlocks() >= 9:
			break
	check(game.VerificationSpawnDistance(59.9400, 30.3153) < 70, "Касание на карте выбирает место выезда")
	if game.find_child("TouchControls", true, false) == null:
		press_button("Esc · Пауза")
		press_button("Настройки")
		for option in game.find_children("*", "OptionButton", true, false):
			if option.is_visible_in_tree() and option.get_item_text(0) == "Автоматически":
				option.select(1)
				option.item_selected.emit(1)
				break
		press_button("Назад к паузе")
		press_button("Продолжить")
	await frame("touch")
	var pedals := game.find_child("TouchControls", true, false)
	check(pedals != null, "Появилась отдельная панель сенсорного управления")
	if pedals != null:
		var gas := pedals.get_node("accelerate") as TouchScreenButton
		var left := pedals.get_node("left") as TouchScreenButton
		var boost := pedals.get_node("boost") as TouchScreenButton
		var hot_zones: Array[Rect2] = []
		for child in pedals.get_children():
			var control := child as TouchScreenButton
			var rect := Rect2(control.position - control.shape.size / 2, control.shape.size)
			check(rect.size.x >= 56 and rect.size.y >= 48, "Удобная зона касания " + control.action)
			check(Rect2(Vector2.ZERO, root.get_visible_rect().size).encloses(rect), "Зона касания на экране")
			for other in hot_zones:
				check(not rect.intersects(other), "Сенсорные зоны раздельные")
			hot_zones.append(rect)
		touch(0, gas.position, true)
		touch(1, left.position, true)
		touch(2, boost.position, true)
		await process_frame
		check(Input.is_action_pressed("accelerate") and Input.is_action_pressed("left") and Input.is_action_pressed("touch_boost"),
			"Газ, поворот и нитро работают одновременно")
		touch(1, left.position, false)
		await process_frame
		check(Input.is_action_pressed("accelerate") and not Input.is_action_pressed("left"), "Отпустили руль при зажатом газе")
		press_button("Ⅱ · Пауза")
		await frame("pause")
		check(not Input.is_action_pressed("accelerate") and not Input.is_action_pressed("touch_boost"), "Пауза сбрасывает зажатые кнопки")
		press_button("Настройки")
		await frame("settings")
	if failures.is_empty():
		print("PASS: обзор, приближение, сброс карты, берег и многопальцевое управление")
	else:
		for failure in failures:
			printerr("FAIL: ", failure)
	quit(0 if failures.is_empty() else 1)

func check_map_touch(focus: Vector2) -> void:
	var shift := Vector2(-40, -24)
	touch(0, focus, true)
	drag(0, focus, focus + shift)
	touch(0, focus + shift, false)
	var moved: Vector2 = game.VerificationMapPoint(59.943, 30.315)
	check(moved.distance_to(focus + shift) < 1, "Один палец двигает карту")
	press_button("Весь город")
	var left := focus - Vector2(30, 0)
	var right := focus + Vector2(30, 0)
	var other: Vector2 = game.VerificationMapPoint(59.944, 30.325)
	touch(0, left, true)
	touch(1, right, true)
	drag(0, left, left - Vector2(30, 0))
	drag(1, right, right + Vector2(30, 0))
	var anchor: Vector2 = game.VerificationMapPoint(59.943, 30.315)
	var zoomed: Vector2 = game.VerificationMapPoint(59.944, 30.325)
	check(anchor.distance_to(focus) < 1 and zoomed.distance_to(anchor) > other.distance_to(focus) * 1.9,
		"Два пальца меняют масштаб вокруг центра жеста")
	touch(1, right + Vector2(30, 0), false)
	var drag_end := left - Vector2(30, 0)
	drag(0, drag_end, drag_end + shift)
	touch(0, drag_end + shift, false)
	check(game.VerificationMapPoint(59.943, 30.315).distance_to(focus + shift) < 1,
		"После отпускания второго пальца карта двигается без скачка")
	check(not shows_start_selection(), "Перетаскивание и масштабирование не выбирают старт")
	touch(2, focus, true)
	touch(2, focus, false, true)
	check(not shows_start_selection(), "Отмена касания не выбирает старт")
	await process_frame

func shows_start_selection() -> bool:
	for label in game.find_children("*", "Label", true, false):
		if label.is_visible_in_tree() and label.text == "Точка на карте":
			return true
	return false

func drag(index: int, from: Vector2, to: Vector2) -> void:
	var event := InputEventScreenDrag.new()
	event.index = index
	event.position = to
	event.relative = to - from
	Input.parse_input_event(event)
	Input.flush_buffered_events()

func check(ok: bool, message: String) -> void:
	if not ok:
		failures.append(message)

func expect_pixel(image: Image, lat: float, lon: float, color: Color, message: String) -> void:
	var p := Vector2i(game.VerificationMapPoint(lat, lon))
	var found := false
	for y in range(p.y - 2, p.y + 3):
		for x in range(p.x - 2, p.x + 3):
			if Rect2i(Vector2i.ZERO, image.get_size()).has_point(Vector2i(x, y)):
				if close_color(image.get_pixel(x, y), color):
					found = true
	check(found, message)

func close_color(a: Color, b: Color) -> bool:
	return absf(a.r-b.r) < .02 and absf(a.g-b.g) < .02 and absf(a.b-b.b) < .02

func has_color(image: Image, colors: Array) -> bool:
	for y in range(30, image.get_height() - 30, 5):
		for x in range(355, image.get_width() - 30, 5):
			for color in colors:
				if close_color(image.get_pixel(x, y), color):
					return true
	return false

func has_density_cell(image: Image) -> bool:
	for y in range(50, image.get_height() - 70, 12):
		for x in range(355, image.get_width() - 70, 12):
			for color in DENSITY.slice(0, 2):
				if close_color(image.get_pixel(x, y), color) and close_color(image.get_pixel(x + 24, y), color) \
						and close_color(image.get_pixel(x, y + 24), color) and close_color(image.get_pixel(x + 24, y + 24), color) \
						and close_color(image.get_pixel(x + 12, y + 12), color):
					return true
	return false

func frame(name: String) -> Image:
	await process_frame
	await RenderingServer.frame_post_draw
	var image := root.get_texture().get_image()
	if output != "":
		image.save_png(output.path_join(name + ".png"))
	return image

func press_button(title: String) -> void:
	for button in game.find_children("*", "Button", true, false):
		if button.is_visible_in_tree() and button.text == title:
			button.pressed.emit()
			return

func touch(index: int, point: Vector2, down: bool, cancelled := false) -> void:
	var event := InputEventScreenTouch.new()
	event.index = index
	event.position = point
	event.pressed = down
	event.canceled = cancelled
	Input.parse_input_event(event)
	Input.flush_buffered_events()

