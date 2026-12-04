shader_type spatial;

uniform vec4 paint : source_color = vec4(1.0);
uniform int finish = 0;
uniform sampler2D plaster_albedo : source_color, repeat_enable, filter_linear_mipmap_anisotropic;
uniform sampler2D plaster_normal : hint_normal, repeat_enable, filter_linear_mipmap_anisotropic;
uniform sampler2D plaster_roughness : repeat_enable, filter_linear_mipmap_anisotropic;

varying vec3 local_position;

void vertex() {
	local_position = VERTEX;
}

float under_ledge(float height, float ledge) {
	float gap = ledge - height;
	return smoothstep(-0.07, 0.01, gap) * (1.0 - smoothstep(0.06, 0.62, gap));
}

void fragment() {
	if (finish == 4) {
		float sky = clamp(local_position.y * .022 + 0.32, 0.0, 1.0);
		float pane = sin(local_position.x * 4.1 + local_position.z * 1.9) * 0.12;
		ALBEDO = paint.rgb * (0.72 + sky * 0.24 + pane);
		ROUGHNESS = 0.27;
		METALLIC = 0.22;
		SPECULAR = 0.62;
	} else {
		vec2 st = UV * (finish == 2 ? 1.71 : 1.18);
		vec3 scan = texture(plaster_albedo, st).rgb;
		float luminance = dot(scan, vec3(0.2126, 0.7152, 0.0722));
		float mellow = 0.97 + 0.13 * sin(local_position.x * .038 + local_position.z * .011)
			* sin(local_position.z * .044 - local_position.y * .084);
		float tint = (finish == 0 ? 0.86 : 0.90) + smoothstep(0.07, 0.80, luminance) * 0.26;
		float y = local_position.y;
		float sheltered = max(max(under_ledge(y, 6.18), under_ledge(y, 13.02)), under_ledge(y, 19.84));
		float base_dirt = (1.0 - smoothstep(0.18, 1.62, y)) * mix(0.43, 1.0, luminance);
		float relief = finish == 3 ? 0.72 : 1.0;
		ALBEDO = paint.rgb * tint * mellow * relief * (1.0 - 0.20 * base_dirt - 0.16 * sheltered);
		AO = 1.0 - max(0.38 * sheltered, finish == 3 ? 0.32 : 0.09 * base_dirt);
		AO_LIGHT_AFFECT = 0.13;
		NORMAL_MAP = texture(plaster_normal, st).rgb;
		NORMAL_MAP_DEPTH = finish == 2 ? 0.48 : 0.24;
		ROUGHNESS = mix(0.61, 0.94, texture(plaster_roughness, st).r);
		SPECULAR = 0.29;
	}
}

