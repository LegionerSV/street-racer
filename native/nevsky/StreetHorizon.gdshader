shader_type spatial;
render_mode unshaded, fog_disabled, shadows_disabled, cull_disabled, depth_draw_always, blend_mix;

uniform sampler2D land_cover : source_color, filter_linear_mipmap, repeat_disable;
uniform sampler2D scene_depth : hint_depth_texture, filter_nearest, repeat_disable;
uniform vec2 cover_origin;
uniform vec2 cover_size;
uniform vec4 silhouette_color : source_color;
uniform vec4 air_color : source_color;
uniform vec2 enter_range;
uniform vec2 exit_range;
uniform vec2 color_range;
uniform float opacity;
uniform float damping;
uniform bool terrain_surface = false;
uniform float daylight = 1.0;

varying vec2 world_xz;
varying float distance_m;

void vertex() {
	world_xz = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xz;
	vec4 eye = MODELVIEW_MATRIX * vec4(VERTEX, 1.0);
	distance_m = length(eye.xyz);
	eye.y -= distance_m * distance_m / 12742000.0;
	POSITION = PROJECTION_MATRIX * eye;
	// Силуэты рисуются поверх неба, за глубиной обычной сцены.
	POSITION.z = mix(CLIP_SPACE_FAR, 1.0, 0.0018 / max(-eye.z, 300.0)) * POSITION.w;
}

void fragment() {
	if (texture(scene_depth, SCREEN_UV).r > 0.0) discard;
	float alpha = opacity * smoothstep(enter_range.x, enter_range.y, distance_m) *
		exp(-distance_m / damping) * (1.0 - smoothstep(exit_range.x, exit_range.y, distance_m));
	vec3 surface = silhouette_color.rgb;
	if (terrain_surface) {
		vec2 uv = (world_xz - cover_origin) / cover_size;
		surface = texture(land_cover, uv).rgb * mix(0.13, 1.0, daylight);
		float border = min(min(uv.x, uv.y), min(1.0 - uv.x, 1.0 - uv.y));
		alpha *= smoothstep(0.0, 0.065, border);
	}
	if (alpha < 0.01) discard;
	float aerial = smoothstep(color_range.x, color_range.y, distance_m);
	ALBEDO = mix(surface, air_color.rgb, aerial * (terrain_surface ? 0.85 : 0.53));
	ALPHA = alpha;
}
