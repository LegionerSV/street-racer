shader_type spatial;
render_mode cull_disabled, shadows_disabled;

uniform sampler2D scene_depth : hint_depth_texture, repeat_disable, filter_nearest;
uniform vec4 deep_water : source_color = vec4(0.13, 0.25, 0.28, 1.0);
uniform vec4 reflected_sky : source_color = vec4(0.41, 0.56, 0.60, 1.0);
uniform float sky_energy = 1.0;
uniform float detail : hint_range(0.0, 1.0) = 1.0;
varying vec3 water_position;

void vertex() {
	water_position = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}

vec2 ripple(vec2 position, vec2 direction, float wavelength, float speed) {
	float phase = dot(position, direction) * (TAU / wavelength) - TIME * speed;
	float footprint = dot(abs(direction), fwidth(position));
	return direction * cos(phase) * (1.0 - smoothstep(wavelength * 0.13, wavelength * 0.55, footprint));
}

float water_hash(vec2 point) {
	vec3 p = fract(point.xyx * 0.1031);
	p += dot(p, p.yzx + 33.33);
	return fract((p.x + p.y) * p.z);
}

float surface_drift(vec2 position) {
	vec2 cell = floor(position);
	vec2 t = smoothstep(vec2(0.0), vec2(1.0), fract(position));
	return mix(mix(water_hash(cell), water_hash(cell + vec2(1.0, 0.0)), t.x),
		mix(water_hash(cell + vec2(0.0, 1.0)), water_hash(cell + vec2(1.0, 1.0)), t.x), t.y);
}

void fragment() {
	vec2 p = water_position.xz;
	float drift = 0.0;
	float local_detail = detail * (1.0 - smoothstep(65.0, 175.0, length(VERTEX)));
	if (local_detail > 0.01) {
		drift = (surface_drift(p * 0.23 + vec2(TIME * 0.033, 0.0)) - 0.5) * local_detail;
	}
	vec2 warped = p + vec2(2.9, -1.6) * drift;
	vec2 slope = 0.048 * ripple(warped, vec2(0.96, 0.28), 3.9, 0.92);
	slope += 0.050 * ripple(warped, vec2(-0.57, 0.82), 1.68, 1.51);
	if (local_detail > 0.01) {
		slope += local_detail * (0.041 * ripple(warped, vec2(0.22, 0.976), 0.83, 2.71)
			+ 0.025 * ripple(warped, vec2(0.82, -0.57), 0.39, 3.80));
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
	float wave_tint = 0.96 + 0.21 * slope.x + 0.15 * slope.y + 0.07 * drift;
	ALBEDO = mix(vec3(.12, .28, .23), deep_water.rgb, deep) * wave_tint;
	EMISSION = reflected_sky.rgb * (0.09 + 0.40 * grazing) * sky_energy;
	METALLIC = 0.06;
	ROUGHNESS = mix(0.16, 0.06, grazing * detail) + 0.024 * drift;
	SPECULAR = 0.69;
	ALPHA = mix(mix(.25, 1.0, deep), 1.0, grazing * .78);
}
