shader_type spatial;
render_mode cull_disabled;

uniform vec4 base_color : source_color = vec4(1.0);
uniform bool vertex_colors;
uniform float wetness : hint_range(0.0, 1.0) = 0.0;
uniform float rain : hint_range(0.0, 1.0) = 0.0;
uniform sampler2D main_color : source_color, repeat_enable, filter_linear_mipmap_anisotropic;
uniform sampler2D main_data : repeat_enable, filter_linear_mipmap_anisotropic;
uniform sampler2D local_data : repeat_enable, filter_linear_mipmap_anisotropic;
varying vec2 road_position;

void vertex() {
	VERTEX.y += .006;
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

float repair(vec2 point, float footprint) {
	vec2 grid = point / 5.5;
	vec2 cell = floor(grid);
	if (noise_hash(cell + 48.0) < .64) return 0.0;
	vec2 center = mix(vec2(.26), vec2(.74), vec2(noise_hash(cell + 5.0), noise_hash(cell + 17.0)));
	vec2 extent = mix(vec2(.085, .08), vec2(.22, .29), vec2(noise_hash(cell + 28.0), noise_hash(cell + 39.0)));
	vec2 edges = abs(fract(grid) - center) / extent;
	float edge = max(edges.x, edges.y) + (road_noise(point * 9.0) - .5) * .17;
	return 1.0 - smoothstep(.91, 1.07 + footprint * .9, edge);
}

// Keep the cell layout in sync with StreetWater.Puddle.
float puddle_hash(ivec2 cell, int salt) {
	int n = ((cell.x * 53 + cell.y * 97 + salt * 37) % 257 + 257) % 257;
	return float((n * n + 47 * n + 113) % 257) / 257.0;
}

// Keep the basins and wheel tracks in sync with RoadSurfaceProfile.
float pothole(vec2 point) {
	vec2 grid = point / 7.5;
	ivec2 cell = ivec2(floor(grid));
	if (puddle_hash(cell, 161) < .79) return 0.0;
	vec2 center = mix(vec2(.20), vec2(.80), vec2(puddle_hash(cell, 5), puddle_hash(cell, 18)));
	vec2 radius = mix(vec2(.035, .028), vec2(.071, .049), vec2(puddle_hash(cell, 29), puddle_hash(cell, 40)));
	vec2 shape = (fract(grid) - center) / radius;
	return 1.0 - smoothstep(.43, 1.02, length(shape));
}

float rut_wear(vec2 point) {
	vec2 grid = point / 14.0;
	ivec2 cell = ivec2(floor(grid));
	vec2 blend = smoothstep(vec2(0.0), vec2(1.0), fract(grid));
	return mix(mix(puddle_hash(cell, 211), puddle_hash(cell + ivec2(1, 0), 211), blend.x),
		mix(puddle_hash(cell + ivec2(0, 1), 211), puddle_hash(cell + ivec2(1, 1), 211), blend.x), blend.y);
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
	float footprint = length(fwidth(road_position));
	float detail = 1.0 - smoothstep(.015, .118, footprint);
	float wear_visibility = 1.0 - smoothstep(.045, .18, footprint);
	bool small_street = UV.x < -.5;
	float edge = smoothstep(.04, .20, min(UV.y, 1.0 - UV.y));
	float local_mix = small_street ? edge : 0.0;
	vec2 road_dx = dFdx(road_position);
	vec2 road_dy = dFdy(road_position);
	vec2 main_uv = road_position / 2.1;
	vec3 aggregate = textureGrad(main_color, main_uv, road_dx / 2.1, road_dy / 2.1).rgb * 1.39;
	vec3 scan_data = textureGrad(main_data, main_uv, road_dx / 2.1, road_dy / 2.1).rgb;
	vec2 surface_grain = scan_data.rg;
	if (local_mix > 0.0) {
		vec2 st = road_position / 4.0;
		surface_grain = mix(surface_grain, textureGrad(local_data, st, road_dx / 4.0, road_dy / 4.0).rg, local_mix);
	}
	float pit_shape = small_street ? pothole(road_position) * edge : 0.0;
	float wheel = abs(abs(fract(UV.x) - .5) - .235);
	float rut_shape = UV.x >= 1.0 ? 1.0 - smoothstep(.013, .086, wheel) : 0.0;
	float rut_capacity = rut_shape > 0.0 ? mix(.008, .018, rut_wear(road_position)) : 0.0;
	float pit_depth = .052 * pit_shape;
	float rut_depth = rut_capacity * rut_shape;
	float pit = pit_shape * wear_visibility;
	float rut = rut_shape * wear_visibility;
	float repaired = repair(road_position, footprint) * wear_visibility;
	float relief = -max(pit_depth, rut_depth) * wear_visibility;
	vec3 up = mat3(VIEW_MATRIX) * vec3(0.0, 1.0, 0.0);
	float incline = length(cross(NORMAL, up));
	NORMAL = normalize(mix(up, NORMAL, smoothstep(.032, .15, incline)));
	vec3 dx = dFdx(VERTEX);
	vec3 dy = dFdy(VERTEX);
	vec3 r1 = cross(dy, NORMAL);
	vec3 r2 = cross(NORMAL, dx);
	float determinant = dot(dx, r1);
	vec3 slope = (dFdx(relief) * r1 + dFdy(relief) * r2) * sign(determinant) / max(abs(determinant), .00001);
	vec2 grain = surface_grain * 2.0 - 1.0;
	vec3 micro = mat3(VIEW_MATRIX) * vec3(grain.x, 0.0, -grain.y);
	micro -= NORMAL * dot(micro, NORMAL);
	float film = smoothstep(0.26, 0.74, patches) * wetness;
	float rain_fill = smoothstep(.15, .55, rain);
	float basin_water = max(0.0, max(pit_depth - .052 * (1.0 - rain_fill), rut_depth - rut_capacity * (1.0 - rain_fill)));
	float puddle = max(puddle_mask(road_position) * rain_fill, basin_water / .055);
	NORMAL = normalize(NORMAL - slope * (1.0 - puddle * .90) + micro * detail *
		mix(.30, .49, local_mix) * (1.0 - .78 * max(puddle, film * .73)));
	aggregate *= 1.0 + .18 * (patches - .5) - .10 * rut - .36 * pit - .16 * repaired;
	dry = mix(dry * .70, aggregate, .86);
	ALBEDO = dry * (1.0 - .38 * wetness - .12 * film);
	ROUGHNESS = clamp(mix(.78, scan_data.b, .36) + pit * .08 - rut * .065 -
		.35 * wetness - .34 * film, .17, 1.0);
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
