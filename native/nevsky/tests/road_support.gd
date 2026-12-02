extends SceneTree

const CITY := "res://assets/city/"
var tested := 0
var missing: Array[String] = []
var contacted_meshes: Dictionary

func _initialize() -> void:
	call_deferred("run_checks")

func run_checks() -> void:
	var data: Dictionary = JSON.parse_string(FileAccess.get_file_as_string(CITY+"city.json"))
	var samples: Dictionary
	for road in data.roads:
		var points: Array = road.points
		var index := (points.size()-1)/2
		var a := Vector3(points[index][0],points[index][1],points[index][2])
		var b := Vector3(points[index+1][0],points[index+1][1],points[index+1][2])
		var point := a.lerp(b,.5)
		var cell := Vector2i(floori(point.x/250),floori(-point.z/250))
		if absf(point.x-cell.x*250-125)>123 or absf(-point.z-cell.y*250-125)>123:
			continue
		if not samples.has(cell):
			samples[cell]=[]
		var group: Array = samples[cell]
		if road.bridge or road.tunnel or group.size()<7:
			group.append([road.name,road.id,point])
	for block in data.chunks:
		var cell := Vector2i(block.x,block.z)
		if not samples.has(cell):
			continue
		var packed := ResourceLoader.load(CITY+block.file,"PackedScene",ResourceLoader.CACHE_MODE_IGNORE) as PackedScene
		if packed == null:
			missing.append("Квартал не импортирован: "+block.file)
			continue
		var shape := packed.instantiate() as Node3D
		root.add_child(shape)
		await physics_frame
		await physics_frame
		var space := shape.get_world_3d().direct_space_state
		for sample in samples[cell]:
			var p: Vector3 = sample[2]
			var query := PhysicsRayQueryParameters3D.create(p+Vector3.UP*.55,p+Vector3.DOWN*.65,1)
			var hit := space.intersect_ray(query)
			tested+=1
			if hit.is_empty() or (hit.normal as Vector3).y<.55:
				missing.append("%s · %s, %s" % [sample[0],sample[1],p])
			else:
				var mesh_name: String = str(hit.collider.get_parent().name)
				contacted_meshes[mesh_name] = contacted_meshes.get(mesh_name, 0) + 1
				if mesh_name not in ["road", "paved"]:
					missing.append("%s · %s, %s: колесо встретило %s" % [sample[0],sample[1],p,mesh_name])
		shape.queue_free()
		await process_frame
	for row in missing:
		print("Без опоры: "+row)
	var passed := tested>0 and missing.is_empty()
	print("%s: дорожная опора найдена в %d из %d точек" % ["PASS" if passed else "FAIL",tested-missing.size(),tested])
	print("Меши под колёсами: " + JSON.stringify(contacted_meshes))
	quit(0 if passed else 1)
