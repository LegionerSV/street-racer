shader_type spatial;
render_mode cull_disabled;

uniform vec4 base_color : source_color = vec4(1.0);
uniform bool vertex_colors;
uniform float wetness : hint_range(0.0, 1.0) = 0.0;
uniform float rain : hint_range(0.0, 1.0) = 0.0;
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

// Keep the cell layout in sync with StreetWater.Puddle.
float puddle_hash(ivec2 cell, int salt) {
	int n = ((cell.x * 53 + cell.y * 97 + salt * 37) % 257 + 257) % 257;
	return float((n * n + 47 * n + 113) % 257) / 257.0;
}

float puddle_mask(vec2 point) {
	vec2 grid = point / 4.5;
	ivec2 cell = ivec2(floor(grid));
	if (puddle_hash(cell, 0) < .43) { return 0.0; }
	vec2 center = mix(vec2(.32, .25), vec2(.68, .75), vec2(puddle_hash(cell, 5), puddle_hash(cell, 7)));
	vec2 radii = mix(vec2(.12, .085), vec2(.27, .20), vec2(puddle_hash(cell, 11), puddle_hash(cell, 13)));
	vec2 local = (fract(grid) - center) / radii;
	float angle = puddle_hash(cell, 17) * TAU;
	local += vec2(.17 * sin(local.y * 4.1 + angle), .21 * sin(local.x * 3.8 - angle));
	return 1.0 - smoothstep(.67, 1.0, length(local));
}

vec2 rain_impact(vec2 point, float scale, float offset, float aa) {
	vec2 grid = point * scale + offset;
	float clock = TIME * 1.8 + noise_hash(floor(grid) + offset) * 7.0;
	vec2 center = vec2(.5) + .36 * (vec2(noise_hash(floor(grid) + floor(clock)),
		noise_hash(floor(grid) + floor(clock) + 71.0)) - .5);
	float age = fract(clock);
	float radius = age * .28 + .008;
	float distance = length(fract(grid) - center);
	float ring = (1.0 - smoothstep(.012, .012 + aa, abs(distance - radius))) * (1.0 - age);
	float crown = (1.0 - smoothstep(.012, .025 + aa, distance)) * (1.0 - smoothstep(0.0, .22, age));
	return vec2(ring, crown);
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
	float puddle = rain > .15 ? puddle_mask(road_position) * smoothstep(.15, .55, rain) : 0.0;
	ALBEDO = dry * (0.82 + 0.12 * patches + 0.22 * grain) * (1.0 - 0.38 * wetness - 0.12 * film);
	ROUGHNESS = clamp(0.86 - 0.35 * wetness - 0.34 * film + 0.06 * grain, 0.17, 1.0);
	SPECULAR = mix(0.38, 0.50, film);
	float distance_fade = 1.0 - smoothstep(.025, .09, length(fwidth(road_position)));
	if (puddle > .001) {
		float grazing = pow(1.0 - clamp(dot(NORMAL, VIEW), 0.0, 1.0), 4.0);
		ALBEDO = mix(ALBEDO, dry * .33, .77 * puddle);
		ROUGHNESS = mix(ROUGHNESS, .07, puddle);
		SPECULAR = mix(SPECULAR, .66, puddle);
		vec2 impact = vec2(0.0);
		if (distance_fade > 0.0) {
			impact = rain_impact(road_position, 2.4, 0.0, .014) + rain_impact(road_position, 3.2, 1.9, .014);
			impact *= rain * distance_fade;
		}
		EMISSION = vec3(.34, .43, .49) * puddle * (.07 * grazing + .13 * impact.x + .36 * impact.y);
	}
}
