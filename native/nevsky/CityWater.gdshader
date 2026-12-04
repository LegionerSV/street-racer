shader_type spatial;
render_mode cull_disabled, shadows_disabled;

uniform sampler2D scene_depth : hint_depth_texture, repeat_disable, filter_nearest;
uniform vec4 deep_water : source_color = vec4(0.13, 0.25, 0.28, 1.0);
uniform vec4 reflected_sky : source_color = vec4(0.41, 0.56, 0.60, 1.0);
uniform float sky_energy = 1.0;
uniform float detail : hint_range(0.0, 1.0) = 1.0;
uniform float rain : hint_range(0.0, 1.0) = 0.0;
varying vec3 water_position;

void vertex() {
	water_position = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}

float water_hash(vec2 point) {
	vec3 p = fract(point.xyx * 0.1031);
	p += dot(p, p.yzx + 33.33);
	return fract((p.x + p.y) * p.z);
}

vec2 rain_rings(vec2 position, float footprint) {
	vec2 grid = position * 1.3;
	vec2 cell = floor(grid);
	float seed = water_hash(cell);
	float clock = TIME * 1.25 + seed * 9.0;
	vec2 center = vec2(0.5) + 0.32 * vec2(seed - 0.5, water_hash(cell + floor(clock) + 17.0) - 0.5);
	vec2 offset = fract(grid) - center;
	float distance = length(offset);
	float age = fract(clock);
	float front = distance - mix(0.012, 0.36, age);
	float ring = (1.0 - smoothstep(0.007, 0.05 + footprint, abs(front))) * (1.0 - age);
	return offset / max(distance, 0.02) * (0.054 * ring * sin(front * 74.0));
}

void fragment() {
	vec2 p = water_position.xz;
	float bending = 0.43 * sin(dot(p, vec2(0.049, 0.036)) - TIME * 0.20);
	vec2 main_direction = vec2(0.87, 0.49);
	vec2 cross_direction = vec2(0.65, -0.76);
	float main_phase = dot(p, main_direction) * (TAU / 14.0) + bending - TIME * 0.96;
	float cross_phase = dot(p, cross_direction) * (TAU / 22.0) - bending - TIME * 0.62;
	float footprint = length(fwidth(p));
	float detail_fade = 1.0 - smoothstep(1.5, 6.0, footprint);
	vec2 slope = detail_fade * (0.045 * cos(main_phase) * main_direction + 0.019 * cos(cross_phase) * cross_direction);
	if (rain > 0.15 && footprint < 0.24) {
		float rain_fade = smoothstep(0.15, 0.72, rain) * (1.0 - smoothstep(0.06, 0.24, footprint));
		slope += rain_rings(p, footprint) * rain_fade * detail;
	}
	vec3 normal = normalize(vec3(-slope.x, 1.0, -slope.y));
	NORMAL = normalize((VIEW_MATRIX * vec4(normal, 0.0)).xyz);
	float grazing = pow(1.0 - clamp(dot(NORMAL, VIEW), 0.0, 1.0), 3.6);
	float raw_depth = textureLod(scene_depth, SCREEN_UV, 0.0).r;
	float depth = 2.5;
	if (raw_depth > 0.000001) {
#if CURRENT_RENDERER == RENDERER_COMPATIBILITY
		vec3 ndc = vec3(SCREEN_UV, raw_depth) * 2.0 - 1.0;
#else
		vec3 ndc = vec3(SCREEN_UV * 2.0 - 1.0, raw_depth);
#endif
		vec4 bed_view = INV_PROJECTION_MATRIX * vec4(ndc, 1.0);
		vec4 bed_world = INV_VIEW_MATRIX * (bed_view / bed_view.w);
		depth = max(0.0, water_position.y - bed_world.y);
	}
	float deep = smoothstep(.12, 1.65, depth);
	float wave_tint = 0.96 + detail_fade * (0.082 * sin(main_phase) + 0.034 * sin(cross_phase));
	ALBEDO = mix(vec3(.12, .28, .23), deep_water.rgb, deep) * wave_tint;
	EMISSION = reflected_sky.rgb * (0.09 + 0.40 * grazing) * sky_energy;
	METALLIC = 0.06;
	ROUGHNESS = mix(0.16, 0.06, grazing * detail);
	SPECULAR = 0.69;
	ALPHA = mix(mix(.25, 1.0, deep), 1.0, grazing * .78);
}
