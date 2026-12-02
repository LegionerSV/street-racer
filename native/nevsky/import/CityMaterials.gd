@tool
extends EditorScenePostImport

func _post_import(scene: Node) -> Object:
	for instance: MeshInstance3D in scene.find_children("*", "MeshInstance3D", true, false):
		if str(instance.name).begins_with("markings"):
			instance.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
		var mesh := instance.mesh as ArrayMesh
		if not mesh:
			continue
		for index in mesh.get_surface_count():
			if (mesh.surface_get_format(index) & Mesh.ARRAY_FORMAT_COLOR) == 0:
				continue
			var material := mesh.surface_get_material(index) as BaseMaterial3D
			if material:
				material.vertex_color_use_as_albedo = true
				material.vertex_color_is_srgb = true
	return scene
