shader_type spatial;
render_mode cull_disabled;

uniform float night : hint_range(0, 1) = 0.0;

void fragment() {
	ALBEDO = OUTPUT_IS_SRGB ? COLOR.rgb : pow(COLOR.rgb, vec3(2.2));
	ROUGHNESS = 0.2;
	METALLIC = 0.25;
	float occupied = 1.0 - step(0.99, COLOR.a);
	float room = clamp((COLOR.a - 0.1) / 0.25, 0.0, 1.0);
	vec3 warm = mix(vec3(1.0, 0.55, 0.23), vec3(1.0, 0.82, 0.58), room);
	float interior = mix(0.7, 1.0, smoothstep(0.05, 0.68, UV.y));
	EMISSION = warm * occupied * night * interior * mix(0.25, 0.82, room);
}
