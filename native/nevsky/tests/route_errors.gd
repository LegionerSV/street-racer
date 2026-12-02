extends SceneTree

func _initialize() -> void:
	call_deferred("check_errors")

func check_errors() -> void:
	var path := "user://nevsky-validation-%d.json" % OS.get_process_id()
	var main := load("res://Drive.tscn") as PackedScene
	for content in [null, "", "{}", "{\"bounds\":[0,1,0,1],\"start\":[0,1,0,0],\"poses\":[]}"]:
		if content != null:
			var file := FileAccess.open(path, FileAccess.WRITE)
			file.store_string(content)
			file.close()
		var scene := main.instantiate()
		scene.set("RouteFile",path)
		root.add_child(scene)
		var valid: bool = (not scene.has_node("Car") and not scene.get_node("HUD/Speed").visible
			and scene.get_node("HUD/Status").text == "Не удалось загрузить участок Невского. Проверьте файлы игры.")
		scene.free()
		if FileAccess.file_exists(path):
			DirAccess.remove_absolute(ProjectSettings.globalize_path(path))
		if not valid:
			printerr("FAIL: неверное состояние при недоступном маршруте")
			quit(1)
			return
	print("PASS: отсутствующий, пустой, неполный маршрут и маршрут без точек")
	quit(0)
