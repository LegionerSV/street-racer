extends SceneTree

func _initialize() -> void:
	run.call_deferred()

func run() -> void:
	var args := OS.get_cmdline_user_args()
	if args.size() != 3 or not args[2].is_valid_float():
		push_error("Ожидаются GLB, путь JSON и высота точки крепления кузова в метрах")
		quit(2)
		return
	var source_hash := FileAccess.get_sha256(args[0])
	var document := GLTFDocument.new()
	var state := GLTFState.new()
	if document.append_from_file(args[0], state) != OK:
		quit(2)
		return
	var car := document.generate_scene(state) as Node3D
	root.add_child(car)
	var ride_height := args[2].to_float()
	var parts: Array[Dictionary] = []
	var spoiler := car.find_child("RearSpoiler", true, false)
	var preview_hidden: Array[Node] = []
	for name in ["BrakeLights", "LeftIndicator", "RightIndicator"]:
		var group := car.find_child(name, true, false)
		if group != null:
			preview_hidden.append(group)
	var triangle_count := 0
	for child in car.find_children("*", "MeshInstance3D", true, false):
		var mesh := child as MeshInstance3D
		for i in mesh.mesh.get_surface_count():
			var arrays := mesh.mesh.surface_get_arrays(i)
			var points: PackedVector3Array = arrays[Mesh.ARRAY_VERTEX]
			var indices: PackedInt32Array = arrays[Mesh.ARRAY_INDEX] if arrays[Mesh.ARRAY_INDEX] != null else PackedInt32Array()
			if indices.is_empty():
				indices = PackedInt32Array(range(points.size()))
			if indices.size() % 3 != 0:
				push_error("Обнаружена поверхность без треугольников: " + mesh.name)
				quit(2)
				return
			triangle_count += int(indices.size() / 3.0)
			if preview_hidden.any(func(group: Node) -> bool: return group.is_ancestor_of(mesh)):
				continue
			var positions := PackedFloat64Array()
			positions.resize(points.size() * 3)
			for j in points.size():
				var p := mesh.global_transform * points[j]
				positions[j * 3] = p.x
				positions[j * 3 + 1] = p.y + ride_height
				positions[j * 3 + 2] = -p.z
			var material := mesh.get_active_material(i)
			parts.append({"name": String(mesh.name), "material": material.resource_name if material else "",
				"wing": spoiler != null and spoiler.is_ancestor_of(mesh), "positions": Array(positions), "indices": Array(indices)})
	if source_hash != FileAccess.get_sha256(args[0]):
		push_error("Модель изменилась во время проверки")
		quit(2)
		return
	var out := FileAccess.open(args[1], FileAccess.WRITE)
	if out == null:
		quit(2)
		return
	out.store_string(JSON.stringify({"model": args[0], "sha256": source_hash, "triangles": triangle_count, "parts": parts}))
	out.close()
	print("Проверяемых поверхностей: ", parts.size(), ", треугольников: ", triangle_count)
	quit()
