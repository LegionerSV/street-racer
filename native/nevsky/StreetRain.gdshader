shader_type spatial;
render_mode unshaded, cull_disabled, depth_draw_never, shadows_disabled;

uniform float intensity : hint_range(0.0, 1.0) = 1.0;

void vertex() {
	vec3 camera_right = normalize(vec3(INV_VIEW_MATRIX[0].x, 0.0, INV_VIEW_MATRIX[0].z));
	vec3 forward = cross(camera_right, vec3(0.0, 1.0, 0.0));
	MODELVIEW_MATRIX = VIEW_MATRIX * mat4(vec4(camera_right, 0.0), vec4(0.0, 1.0, 0.0, 0.0),
		vec4(forward, 0.0), MODEL_MATRIX[3]);
}

void fragment() {
	float across = abs(UV.x - mix(.69, .31, UV.y));
	float feather = max(fwidth(across), .08);
	float streak = 1.0 - smoothstep(.12, .18 + feather, across);
	float ends = smoothstep(0.0, .30, UV.y) * (1.0 - smoothstep(.58, 1.0, UV.y));
	float distance_fade = smoothstep(1.0, 4.0, length(VERTEX)) * (1.0 - smoothstep(17.0, 30.0, length(VERTEX)));
	ALBEDO = vec3(.64, .75, .81);
	ALPHA = streak * ends * distance_fade * mix(.18, .41, intensity);
}
