shader_type spatial;
render_mode unshaded, cull_disabled, shadows_disabled, depth_draw_never;

uniform float arrow_side = 1.0;

void fragment() {
	float across = arrow_side > 0.0 ? UV.x : 1.0 - UV.x;
	float center_y = abs(UV.y - 0.52);
	float end_fade = smoothstep(0.0, 0.17, UV.x) * (1.0 - smoothstep(0.83, 1.0, UV.x));
	float panel = (1.0 - smoothstep(0.15, 0.48, center_y)) * end_fade;
	float strip_x = (across - 0.17) * 4.55;
	float tip = 0.67 - center_y * 2.12;
	float chevron = 1.0 - smoothstep(0.063, 0.13, abs(fract(strip_x) - tip));
	float arrow = chevron * step(0.0, strip_x) * (1.0 - step(3.0, strip_x)) *
		(1.0 - smoothstep(0.146, 0.178, center_y));
	float glow = (1.0 - smoothstep(0.06, 0.24, abs(fract(strip_x) - tip))) *
		step(0.0, strip_x) * (1.0 - step(3.0, strip_x)) * (1.0 - smoothstep(0.12, 0.22, center_y));
	ALBEDO = mix(vec3(0.19, 0.65, 0.51), vec3(0.70, 1.0, 0.88), max(arrow, glow * 0.32));
	ALPHA = clamp(panel * 0.128 + glow * 0.12 + arrow * 0.69, 0.0, 0.89);
}
