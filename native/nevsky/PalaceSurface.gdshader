shader_type spatial;
render_mode cull_disabled;

uniform int finish = 0;
uniform sampler2D paving_albedo : source_color, repeat_enable, filter_linear_mipmap_anisotropic;
uniform sampler2D paving_normal : hint_normal, repeat_enable, filter_linear_mipmap_anisotropic;
uniform sampler2D paving_roughness : repeat_enable, filter_linear_mipmap_anisotropic;
uniform vec4 granite : source_color = vec4(0.58, 0.48, 0.43, 1.0);
uniform vec4 slabs : source_color = vec4(0.65, 0.62, 0.57, 1.0);

varying vec3 world_position;
varying vec3 world_normal;

void vertex() {
	world_position = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	world_normal = normalize(MODEL_NORMAL_MATRIX * NORMAL);
}

float stone_hash(vec2 p) {
	vec3 q = fract(p.xyx * 0.1031);
	q += dot(q, q.yzx + 33.33);
	return fract((q.x + q.y) * q.z);
}

float stone_noise(vec2 p) {
	vec2 i = floor(p);
	vec2 f = smoothstep(vec2(0.0), vec2(1.0), fract(p));
	return mix(mix(stone_hash(i), stone_hash(i + vec2(1.0, 0.0)), f.x),
		mix(stone_hash(i + vec2(0.0, 1.0)), stone_hash(i + 1.0), f.x), f.y);
}

vec3 mapped_normal(vec3 position, vec3 normal, vec2 st, vec3 sample_normal) {
	vec3 dp_x = dFdx(position);
	vec3 dp_y = dFdy(position);
	vec2 duv_x = dFdx(st);
	vec2 duv_y = dFdy(st);
	vec3 across = cross(dp_y, normal);
	vec3 along = cross(normal, dp_x);
	vec3 tangent = across * duv_x.x + along * duv_y.x;
	vec3 bitangent = across * duv_x.y + along * duv_y.y;
	float scale = inversesqrt(max(max(dot(tangent, tangent), dot(bitangent, bitangent)), 0.000001));
	return normalize(mat3(tangent * scale, bitangent * scale, normal) * sample_normal);
}

void fragment() {
	vec2 alignment = vec2(0.807, -0.589);
	vec2 across = vec2(0.589, 0.807);
	vec2 plan = vec2(dot(world_position.xz, alignment), dot(world_position.xz, across));
	if (finish == 0) {
		vec2 st = plan / vec2(1.95, 1.05);
		vec3 sample_color = texture(paving_albedo, st).rgb;
		float gray = dot(sample_color, vec3(0.2126, 0.7152, 0.0722));
		float broad = stone_noise(plan * 0.24);
		vec2 lines = min(fract(plan / vec2(13.8, 9.2)), 1.0 - fract(plan / vec2(13.8, 9.2)))
			* vec2(13.8, 9.2);
		float edge = min(lines.x, lines.y);
		float lane = 1.0 - smoothstep(0.067, 0.107 + length(fwidth(plan)) * 0.55, edge);
		vec3 stone = mix(sample_color, gray * vec3(1.02, 1.00, 0.96), 0.61);
		ALBEDO = mix(stone, vec3(0.34, 0.31, 0.28), 0.30)
			* mix(0.88, 1.12, broad) * (1.0 - lane * 0.23);
		vec3 bump = texture(paving_normal, st).xyz * 2.0 - 1.0;
		bump.xy *= 0.36;
		NORMAL = mapped_normal(VERTEX, NORMAL, st, normalize(bump));
		ROUGHNESS = mix(0.58, 0.96, texture(paving_roughness, st).r);
		SPECULAR = 0.30;
	} else {
		bool wall = finish == 1;
		vec3 n = normalize(world_normal);
		vec2 p = wall ? vec2(dot(world_position.xz, normalize(vec2(n.z, -n.x))), world_position.y) : plan;
		vec2 size = wall ? vec2(1.19, 0.51) : vec2(0.80, 0.56);
		float pixel = length(fwidth(p));
		vec2 tile = p / size;
		tile.x += mod(floor(tile.y), 2.0) * 0.5;
		vec2 to_edge = min(fract(tile), 1.0 - fract(tile)) * size;
		float joint = 1.0 - smoothstep(0.004, 0.017 + min(pixel, 0.035), min(to_edge.x, to_edge.y));
		float details = 1.0 - smoothstep(0.009, 0.065, pixel);
		float pore = (stone_noise(p * 95.0) - 0.5) * details;
		float salt = (stone_noise(p * 38.0) - 0.5) * details;
		float cloud = stone_noise(p * 3.9);
		float block = stone_hash(floor(tile));
		float damp = wall ? 1.0 - smoothstep(-0.02, 0.57 + cloud * 0.12, UV.y) : 0.0;
		float coping = wall ? 1.0 - smoothstep(0.16, 0.26, UV.x - UV.y) : 0.0;
		vec3 base = wall ? mix(granite.rgb, slabs.rgb, coping) : slabs.rgb;
		float depth = joint * (1.0 - coping * 0.87);
		float scale = 0.89 + 0.18 * block + 0.15 * (cloud - 0.5) + 0.22 * pore + 0.26 * salt;
		ALBEDO = base * scale * (1.0 - 0.36 * depth) * (1.0 - 0.54 * damp);
		float relief = (0.0018 * pore + 0.0015 * salt - depth * 0.014) * (1.0 - smoothstep(0.04, 0.30, pixel));
		vec3 dx = dFdx(VERTEX);
		vec3 dy = dFdy(VERTEX);
		vec3 r1 = cross(dy, NORMAL);
		vec3 r2 = cross(NORMAL, dx);
		float det = dot(dx, r1);
		vec3 gradient = (dFdx(relief) * r1 + dFdy(relief) * r2) * sign(det) / max(abs(det), 0.000001);
		NORMAL = normalize(NORMAL - gradient * min(1.0, 0.36 / max(length(gradient), 0.001)));
		ROUGHNESS = 0.82 - 0.28 * damp;
		SPECULAR = 0.37;
	}
}

