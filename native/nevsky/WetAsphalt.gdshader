shader_type spatial;
render_mode cull_disabled;

uniform vec4 base_color : source_color = vec4(1.0);
uniform bool vertex_colors;
uniform float wetness : hint_range(0.0, 1.0) = 0.0;
varying vec2 road_position;

void vertex() {
	road_position = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xz;
}

float noise_hash(vec2 point) {
	vec3 p = fract(point.xyx * 0.1031);
	p += dot(p, p.yzx + 33.33);
	return fract((p.x + p.y) * p.z);
}

float road_noise(vec2 point) {
	vec2 cell = floor(point);
	vec2 t = smoothstep(vec2(0.0), vec2(1.0), fract(point));
	return mix(mix(noise_hash(cell), noise_hash(cell + vec2(1.0, 0.0)), t.x),
		mix(noise_hash(cell + vec2(0.0, 1.0)), noise_hash(cell + vec2(1.0)), t.x), t.y);
}

void fragment() {
	vec3 dry = base_color.rgb;
	if (vertex_colors) {
		dry = OUTPUT_IS_SRGB ? COLOR.rgb : pow(COLOR.rgb, vec3(2.2));
	}
	float patches = road_noise(road_position * vec2(0.36, 0.23));
	float grain_visibility = 1.0 - smoothstep(0.012, 0.10, length(fwidth(road_position)));
	float grain = 0.0;
	if (grain_visibility > 0.0) {
		grain = (road_noise(road_position * 22.0) - 0.5) * grain_visibility;
	}
	float film = smoothstep(0.26, 0.74, patches) * wetness;
	ALBEDO = dry * (0.82 + 0.12 * patches + 0.22 * grain) * (1.0 - 0.38 * wetness - 0.12 * film);
	ROUGHNESS = clamp(0.86 - 0.35 * wetness - 0.34 * film + 0.06 * grain, 0.17, 1.0);
	SPECULAR = mix(0.38, 0.50, film);
}
