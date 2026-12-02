shader_type spatial;
render_mode cull_disabled;

uniform vec4 base_color : source_color = vec4(1.0);
uniform bool vertex_colors = false;
uniform bool waterline = false;
uniform int finish = 0;
uniform float detail = 1.0;
varying vec3 world_position;
varying vec3 world_normal;

void vertex() {
	world_position = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	world_normal = normalize(MODEL_NORMAL_MATRIX * NORMAL);
}

float hash_cell(vec2 point) {
	vec3 p = fract(point.xyx * 0.1031);
	p += dot(p, p.yzx + 33.33);
	return fract((p.x + p.y) * p.z);
}

float noise_at(vec2 point) {
	vec2 cell = floor(point);
	vec2 t = smoothstep(vec2(0.0), vec2(1.0), fract(point));
	return mix(mix(hash_cell(cell), hash_cell(cell + vec2(1.0, 0.0)), t.x),
		mix(hash_cell(cell + vec2(0.0, 1.0)), hash_cell(cell + vec2(1.0, 1.0)), t.x), t.y);
}

vec2 surface_coords(vec3 position, vec3 normal) {
	vec2 level = normal.xz;
	float slope = length(level);
	if (slope < 0.09) {
		return position.xz;
	}
	vec2 downhill = level / slope;
	vec2 cross_slope = vec2(-downhill.y, downhill.x);
	return vec2(dot(position.xz, cross_slope),
		dot(position.xz, downhill) * abs(normal.y) - position.y * slope);
}

vec2 courses(vec2 coord, vec2 size, float joint, float stagger) {
	vec2 tile = coord / size;
	float row = floor(tile.y);
	tile.x += mod(row, 2.0) * stagger;
	vec2 shape = min(fract(tile), 1.0 - fract(tile));
	float coverage = min(shape.x * size.x, shape.y * size.y);
	float feather = clamp(length(fwidth(coord)), 0.001, 0.4 * min(size.x, size.y));
	float groove = 1.0 - smoothstep(joint * 0.45, joint + feather, coverage);
	return vec2(groove, hash_cell(floor(tile)));
}

void fragment() {
	vec3 tint = base_color.rgb;
	if (vertex_colors) {
		tint = OUTPUT_IS_SRGB ? COLOR.rgb : pow(max(COLOR.rgb, vec3(0.0)), vec3(2.2));
	}
	vec3 base_tint = tint;
	float distance_fade = 1.0 - smoothstep(55.0, mix(95.0, 155.0, detail), length(VERTEX));
	if (distance_fade == 0.0) {
		float damp = waterline ? 1.0 - smoothstep(0.05, 0.63, UV.y) : 0.0;
		ALBEDO = tint * (1.0 - 0.57 * damp);
		ROUGHNESS = 0.83 - 0.35 * damp;
	} else {
		vec3 normal = normalize(world_normal);
		bool roof_sheets = (finish >= 6 && finish <= 8) || finish == 15 || finish == 16;
		vec2 p = abs(normal.y) > 0.62 && !roof_sheets ? world_position.xz : surface_coords(world_position, normal);
		float pixel = length(fwidth(p));
		float close_detail = detail * (1.0 - smoothstep(0.027, 0.15, pixel));
		float distant_detail = 1.0 - smoothstep(0.12, 0.64, pixel);
		float broad = noise_at(p * 0.63) - 0.5;
		float grain = 0.0;
		if (close_detail > 0.001) {
			grain = (noise_at(p * 37.0) - 0.5) * close_detail;
		}
		float variation = 1.0 + broad * 0.24 + grain * 0.29;
		float relief = grain * 0.0018;
		float roughness = 0.83;
		float metal = 0.0;
		if (finish == 0 || finish == 4 || finish == 5 || finish == 8) {
			vec2 size = finish == 0 ? vec2(1.22, 0.54) :
				finish == 4 ? vec2(0.19, 0.13) : (finish == 5 ? vec2(0.72, 0.44) : vec2(0.34, 0.23));
			float depth = finish == 0 ? 0.012 : 0.007;
			vec2 joint = courses(p, size, depth, finish == 5 ? 0.0 : 0.5);
			float fade = 1.0 - smoothstep(0.035, min(size.x, size.y) * 1.2, pixel);
			variation *= 1.0 + (joint.y - 0.5) * 0.29 * fade - joint.x * 0.40 * fade;
			relief -= joint.x * depth * fade * detail;
		} else if (finish == 6) {
			vec2 joint = courses(p, vec2(0.29, 0.33), 0.012, 0.5);
			float roll = cos(p.x * (TAU / 0.29)) * 0.5 + 0.5;
			variation += (0.17 * roll - 0.30 * joint.x + 0.16 * (joint.y - 0.5)) * distant_detail;
			relief += (0.023 * roll - 0.008 * joint.x) * distant_detail * detail;
		} else if (finish == 7 || finish == 15 || finish == 16) {
			float seam = smoothstep(0.41, 0.49, abs(fract(p.x / 0.62) - 0.5));
			variation += 0.20 * seam * distant_detail;
			relief += seam * 0.008 * distant_detail * detail;
			metal = finish == 16 ? 0.78 : 0.48;
			roughness = finish == 16 ? 0.29 : 0.49;
			if (finish == 15) tint = mix(tint, tint * vec3(0.68, 1.13, 1.03), smoothstep(-0.16, 0.38, broad));
		} else if (finish == 10 || finish == 13) {
			metal = finish == 10 ? 0.63 : 0.42;
			roughness = finish == 10 ? 0.60 : 0.52;
			if (finish == 10) {
				tint = mix(tint, tint * vec3(0.65, 1.18, 1.05), smoothstep(-0.22, 0.28, broad));
			}
		} else if (finish == 14) {
			float grain_lines = (noise_at(p * vec2(3.0, 38.0)) - 0.5) * close_detail;
			variation += grain_lines * 0.42;
			relief += grain_lines * 0.003;
		} else if (finish == 3) {
			float earth = smoothstep(0.15, 0.43, noise_at(p * 0.19) - 0.5 + 0.27 * (1.0 - abs(normal.y)));
			tint = mix(tint * vec3(0.86, 0.97, 0.79), tint * vec3(1.35, 0.95, 0.67), earth);
			variation += mix(grain * 0.42, broad * 0.32, earth);
			relief += grain * mix(0.003, 0.007, earth);
		} else if (finish == 2) {
			variation += grain * 0.63;
			relief += grain * 0.007;
		} else if (finish == 11) {
			variation += grain * 0.32;
		} else if (finish == 9) {
			variation += broad * 0.17;
			roughness = 0.94;
		} else if (finish == 12) {
			relief += grain * 0.003;
		}

		vec3 dx = dFdx(VERTEX);
		vec3 dy = dFdy(VERTEX);
		vec3 r1 = cross(dy, NORMAL);
		vec3 r2 = cross(NORMAL, dx);
		float determinant = dot(dx, r1);
		vec3 gradient = (dFdx(relief) * r1 + dFdy(relief) * r2) * sign(determinant) / max(abs(determinant), 0.00001);
		NORMAL = normalize(NORMAL - gradient * min(1.0, 0.38 / max(length(gradient), 0.001)) * distance_fade);
		float damp = waterline ? 1.0 - smoothstep(0.05, 0.63 + broad * 0.37 * distance_fade, UV.y) : 0.0;
		ALBEDO = mix(base_tint, tint, distance_fade) * mix(1.0, variation, distance_fade) * (1.0 - 0.57 * damp);
		METALLIC = metal * distance_fade;
		ROUGHNESS = mix(0.83, roughness, distance_fade) - 0.35 * damp;
	}
}
