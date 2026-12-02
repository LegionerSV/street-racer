extends SceneTree

const ROOT := "res://assets/city/"
const SOLID := ["terrain", "shoulders", "sidewalks", "paved", "road", "structures", "buildings", "landmarks", "Facade", "treeTrunks"]
const VISUAL := ["markings", "windows", "water"]
var counts: Dictionary

func _initialize() -> void:
	call_deferred("check")

func check() -> void:
	var city: Dictionary = JSON.parse_string(FileAccess.get_file_as_string(ROOT + "city.json"))
	var details: Dictionary = JSON.parse_string(FileAccess.get_file_as_string(ROOT + "details.json"))
	var seen: Dictionary
	for entry in city.chunks:
		var resource := ResourceLoader.load(ROOT + entry.file, "PackedScene", ResourceLoader.CACHE_MODE_IGNORE) as PackedScene
		if resource == null:
			fail("Не импортирован квартал " + entry.file)
			return
		var scene := resource.instantiate()
		var required: bool = entry.get("solid",true)
		var supports: bool = not scene.find_children("*","StaticBody3D",true,false).is_empty()
		if supports != required:
			fail("Неверная отметка коллизий квартала " + entry.file)
			return
		for mesh in scene.find_children("*", "MeshInstance3D", true, false):
			var role := role_for(str(mesh.name))
			if role.is_empty():
				continue
			var solid: bool = not mesh.find_children("*", "StaticBody3D", true, false).is_empty()
			if solid != SOLID.has(role) or mesh.mesh == null or mesh.mesh.get_surface_count() == 0:
				fail("Неверная геометрия или коллизия %s в %s" % [mesh.name,entry.file])
				return
			counts[role] = counts.get(role,0) + 1
			if role == "road" or role == "terrain" or role == "Facade":
				var material := mesh.get_active_material(0) as BaseMaterial3D
				if material == null or not material.vertex_color_use_as_albedo:
					fail("Потерян цвет вершин %s в %s" % [role,entry.file])
					return
		scene.free()
		seen[Vector2i(entry.x,entry.z)] = true
	for block in details.blocks:
		if not seen.has(Vector2i(block.x,block.z)) or block.trees[2].size() != 5 * block.trees[0].size():
			fail("Данные объектов не соответствуют кварталу")
			return
		for offset in range(0,block.trees[0].size(),12):
			var x := floori(block.trees[0][offset+9] / city.size)
			var z := floori(-block.trees[0][offset+11] / city.size)
			if x != block.x or z != block.z:
				fail("Ствол с неверной осью или ячейкой: %s/%s" % [x,z])
				return
	if counts.get("water",0) == 0 or counts.get("treeTrunks",0) == 0 or details.rails.is_empty():
		fail("Не найдены слои воды, деревьев или железной дороги")
		return
	print("PASS: %d кварталов, типы мешей, материалы, коллизии и координаты стволов проверены" % city.chunks.size())
	print(JSON.stringify(counts))
	quit()

func role_for(name: String) -> String:
	for role in SOLID + VISUAL:
		if name.begins_with(role):
			return role
	return ""

func fail(message: String) -> void:
	push_error("FAIL: " + message)
	quit(1)
