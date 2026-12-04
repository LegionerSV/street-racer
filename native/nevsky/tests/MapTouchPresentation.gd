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
	var profile := ConfigFile.new()
	profile.set_value("settings", "touch", 1)
	profile.save("user://port-check-map-touch.cfg")
	var scene := (load("res://Drive.tscn") as PackedScene).instantiate()
	root.add_child(scene)
	await process_frame
	game = scene.get_node("StreetGame")

	var overview := await frame("overview")
	expect_pixel(overview, 59.94298, 30.312, WATER, "Нева на общей карте")
	expect_pixel(overview, 59.98205, 30.1475, WATER, "Финский залив на общей карте")
	expect_pixel(overview, 59.993, 30.882, Color("#2a3d41"), "Дымка вне покрытия")
	var focus: Vector2 = game.VerificationMapPoint(59.943, 30.315)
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
	press_button("Весь Петербург")
	var reset := await frame("zoom-reset")
	expect_pixel(reset, 59.98205, 30.1475, WATER, "Залив после возврата к обзору")

	for entry in game.find_children("*", "LineEdit", true, false):
		if entry.is_visible_in_tree():
			entry.text = "59.9400, 30.3153"
	press_button("Выехать на улицы")
	var end := Time.get_ticks_msec() + 30000
	while Time.get_ticks_msec() < end:
		await process_frame
		var car := game.get_node_or_null("Car") as RigidBody3D
		if car != null and not car.freeze and game.GeneratedBlocks() >= 9:
			break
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
		check(Input.is_action_pressed("accelerate") and Input.is_action_pressed("left") and Input.is_action_pressed("boost"),
			"Газ, поворот и нитро работают одновременно")
		touch(1, left.position, false)
		await process_frame
		check(Input.is_action_pressed("accelerate") and not Input.is_action_pressed("left"), "Отпустили руль при зажатом газе")
		press_button("Ⅱ · Пауза")
		await process_frame
		check(not Input.is_action_pressed("accelerate") and not Input.is_action_pressed("boost"), "Пауза сбрасывает зажатые кнопки")
	if failures.is_empty():
		print("PASS: обзор, приближение, сброс карты, берег и многопальцевое управление")
	else:
		for failure in failures:
			printerr("FAIL: ", failure)
	quit(0 if failures.is_empty() else 1)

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

func touch(index: int, point: Vector2, down: bool) -> void:
	var event := InputEventScreenTouch.new()
	event.index = index
	event.position = point
	event.pressed = down
	root.push_input(event, true)

