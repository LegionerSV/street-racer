shader_type spatial;
render_mode depth_draw_opaque, cull_disabled, shadows_disabled;

uniform vec4 reflected_sky : source_color = vec4(0.41, 0.56, 0.60, 1.0);
uniform vec4 river_color : source_color = vec4(0.16, 0.27, 0.30, 1.0);
uniform float sky_energy = 1.0;
uniform float detail : hint_range(0.0, 1.0) = 1.0;
uniform float rain : hint_range(0.0, 1.0) = 0.0;
uniform float fixed_time = -1.0;
uniform sampler2D river_reflection : source_color, repeat_disable, filter_linear;
uniform bool has_river_reflection = false;
varying vec3 water_position;

void vertex() {
	water_position = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}

void fragment() {
	vec2 p = water_position.xz;
	float clock = fixed_time < 0.0 ? TIME : fixed_time;
	float footprint = length(fwidth(p));
	float broad_fade = 1.0 - smoothstep(0.55, 3.5, footprint);
	float fine_fade = (1.0 - smoothstep(0.075, 0.48, footprint)) * detail;
	vec2 current = vec2(0.807, -0.589);
	vec2 wind = vec2(0.37, 0.929);
	float bend = sin(dot(p, vec2(0.061, 0.024)) - clock * 0.30);
	float a = dot(p, current) * 1.37 + bend * 0.79 - clock * 0.83;
	float b = dot(p, wind) * 2.21 - bend * 0.66 - clock * 1.26;
	float c = dot(p, vec2(-0.82, 0.57)) * 5.6 + sin(a) - clock * 2.18;
	float d = dot(p, vec2(0.95, 0.31)) * 11.6 + cos(b) * 0.61 + clock * 2.66;
	vec2 slope = broad_fade * (cos(a) * current * 0.008 + cos(b) * wind * 0.007);
	slope += fine_fade * (cos(c) * vec2(-0.82, 0.57) * 0.006 + cos(d) * vec2(0.95, 0.31) * 0.003);
	NORMAL = normalize((VIEW_MATRIX * vec4(-slope.x, 1.0, -slope.y, 0.0)).xyz);
	float grazing = pow(1.0 - clamp(dot(NORMAL, VIEW), 0.0, 1.0), 4.5);
	float variation = 1.0 + 0.06 * broad_fade * (sin(a * 0.48 + b * 0.24) + 0.51 * sin(c * 0.11));
	ALBEDO = river_color.rgb * mix(variation, 1.0, grazing * 0.55);
	EMISSION = reflected_sky.rgb * sky_energy * (0.026 + 0.039 * grazing);
	if (has_river_reflection) {
		vec2 mirror_uv = vec2(1.0 - SCREEN_UV.x, SCREEN_UV.y);
		mirror_uv += slope * vec2(0.86, 1.65) * (0.65 + 0.55 * rain);
		float border = smoothstep(0.0, 0.018, min(min(mirror_uv.x, 1.0 - mirror_uv.x),
			min(mirror_uv.y, 1.0 - mirror_uv.y)));
		vec4 mirror = texture(river_reflection, mirror_uv);
		float weight = mirror.a * border * (0.16 + 0.58 * grazing);
		ALBEDO *= 1.0 - weight * 0.55;
		EMISSION += mirror.rgb * weight * vec3(0.83, 0.91, 0.92);
	}
	ROUGHNESS = clamp(0.086 + 0.10 * rain + 0.03 * (1.0 - detail) - 0.026 * grazing, 0.058, 0.26);
	METALLIC = 0.06;
	SPECULAR = 0.92;
}

