shader_type sky;

uniform sampler2D overcast_sky : source_color, filter_linear, repeat_enable;
uniform vec3 sun_direction = vec3(-.8, .57, .2);
uniform float daylight = 1.0;
uniform float twilight = 0.0;
uniform float cloud_cover = 0.0;

void sky() {
	float elevation = max(0.0, EYEDIR.y);
	float horizon = exp(-elevation * (5.0 - 1.5 * twilight));
	float sun_angle = max(0.0, dot(EYEDIR, sun_direction));
	float rayleigh_phase = .75 * (1.0 + sun_angle * sun_angle);
	float haze = pow(sun_angle, 12.0) * (.55 + .45 * horizon);
	vec3 zenith = vec3(.16, .31, .54) * rayleigh_phase;
	vec3 horizon_color = mix(vec3(.50, .61, .73), vec3(.57, .32, .19), twilight * haze);
	vec3 clear = mix(zenith, horizon_color, horizon) + haze * mix(vec3(.15, .16, .16), vec3(.27, .13, .045), twilight);
	vec3 north_twilight = vec3(.019, .031, .057) * (.67 + .33 * horizon);
	clear = mix(north_twilight, clear, daylight);
	float sun_disk = smoothstep(.999976, .999992, sun_angle) * smoothstep(0.0, .032, sun_direction.y);
	if (!AT_CUBEMAP_PASS) clear += vec3(6.6, 5.2, 3.8) * sun_disk;
	clear = mix(vec3(.065, .072, .077) * mix(.2, 1.0, daylight), clear, smoothstep(-.13, .01, EYEDIR.y));
	vec3 overcast = texture(overcast_sky, SKY_COORDS).rgb * mix(.023, .64, daylight);
	COLOR = mix(clear, overcast, cloud_cover);
}
