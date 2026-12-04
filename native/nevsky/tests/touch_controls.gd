extends SceneTree

var game: Node

func _initialize() -> void:
	call_deferred("check")

func check() -> void:
	var scene := (load("res://Drive.tscn") as PackedScene).instantiate()
	root.add_child(scene)
	game = scene.get_node("StreetGame")
	game.BeginDistrict(0)
	var car: RigidBody3D
	for i in range(500):
		await physics_frame
		car = game.get_node_or_null("Car")
		if car != null and not car.freeze:
			break
	if car == null or car.freeze:
		finish(false,"не удалось открыть район")
		return
	key(KEY_ESCAPE)
	await process_frame
	for button in game.find_children("*","Button",true,false):
		if button.is_visible_in_tree() and button.text == "Настройки":
			button.pressed.emit()
			break
	await process_frame
	var enabled := false
	for settings in game.find_children("*","OptionButton",true,false):
		if settings.visible and settings.item_count==3 and settings.get_item_text(1)=="Включены":
			settings.select(1)
			settings.item_selected.emit(1)
			enabled = true
			break
	if not enabled:
		finish(false,"нет настройки сенсорных кнопок")
		return
	key(KEY_ESCAPE)
	await process_frame
	key(KEY_ESCAPE)
	await process_frame
	var controls: Dictionary
	for button in game.find_children("*","TouchScreenButton",true,false):
		controls[button.action] = button.position
	if controls.size()!=6:
		finish(false,"ожидались шесть сенсорных кнопок")
		return
	touch(controls.touch_boost,2,true)
	for i in range(24):
		await physics_frame
	if Input.is_action_pressed("accelerate") or Input.is_action_pressed("boost") or \
			not Input.is_action_pressed("touch_boost") or car.linear_velocity.length() < 2:
		finish(false,"сенсорная кнопка нитро не разгоняет машину самостоятельно")
		return
	touch(controls.accelerate,0,true)
	touch(controls.left,1,true)
	await process_frame
	if not (Input.is_action_pressed("accelerate") and Input.is_action_pressed("left") and Input.is_action_pressed("touch_boost")):
		for button in game.find_children("*","TouchScreenButton",true,false):
			print(button.action, " ", button.is_pressed(), " ", button.is_visible_in_tree(), " ", button.position)
		finish(false,"одновременный газ, руль и нитро не распознаны")
		return
	touch(controls.left,1,false,true)
	await process_frame
	if Input.is_action_pressed("left") or not Input.is_action_pressed("accelerate"):
		finish(false,"отмена одного касания повлияла на другой палец")
		return
	key(KEY_ESCAPE)
	await process_frame
	if Input.is_action_pressed("accelerate") or Input.is_action_pressed("touch_boost"):
		finish(false,"пауза оставила нажатые сенсорные кнопки")
		return
	touch(controls.accelerate,0,false)
	touch(controls.touch_boost,2,false)
	key(KEY_ESCAPE)
	await process_frame
	touch(controls.handbrake,3,true)
	await process_frame
	finish(Input.is_action_pressed("handbrake") and not Input.is_action_pressed("accelerate"),
		"одновременные касания, отмена жеста и сброс на паузе")

func key(code: Key) -> void:
	var event := InputEventKey.new()
	event.physical_keycode = code
	event.pressed = true
	root.push_input(event,true)
	event.pressed = false
	root.push_input(event)

func touch(point: Vector2, index: int, pressed: bool, cancelled := false) -> void:
	var event := InputEventScreenTouch.new()
	event.index = index
	event.position = point
	event.pressed = pressed
	event.canceled = cancelled
	root.push_input(event,true)

func finish(ok: bool, details: String) -> void:
	print(("%s: " % ["PASS" if ok else "FAIL"]) + details)
	quit(0 if ok else 1)
