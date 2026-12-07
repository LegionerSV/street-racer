shader_type sky;

global uniform float street_cloud_phase;
global uniform vec3 street_visible_sun;

uniform sampler2D overcast_sky : source_color, filter_linear, repeat_enable;
uniform sampler2D clear_sky : source_color, filter_linear, repeat_enable;
uniform vec3 sun_direction = vec3(-.8, .57, .2);
uniform float daylight = 1.0;
uniform float twilight = 0.0;
uniform float cloud_cover = 0.0;
uniform float clear_photo_weight = 0.0;

const vec2 PANORAMA_SUN_UV = vec2(.594970703125, .23388671875);

vec3 photo_sky(vec2 uv, vec3 sun, bool radiance_pass) {
	float target_u = atan(sun.x, -sun.z) / TAU;
	uv.x = fract(uv.x + PANORAMA_SUN_UV.x - target_u);
	if (uv.y < .5) {
		// Совмещаем высоту солнца, сохраняя горизонт и зенит на месте.
		float source = PANORAMA_SUN_UV.y * 2.0;
		float target = 2.0 * acos(clamp(sun.y, .03, .99)) / PI;
		float warp = (source * (1.0 - target)) / (target * (1.0 - source));
		float from_zenith = uv.y * 2.0;
		uv.y = .5 * warp * from_zenith / (1.0 + (warp - 1.0) * from_zenith);
	}
	vec3 rgb = texture(clear_sky, uv).rgb * .88;
	if (radiance_pass) {
		// Прямой свет задаёт Sun, поэтому в освещении от неба ограничиваем яркость диска.
		float luminance = dot(rgb, vec3(.2126, .7152, .0722));
		rgb = mix(vec3(luminance), rgb, .64) * min(1.0, 3.0 / max(luminance, .01));
	}
	return rgb;
}

void sky() {
	vec3 sun = AT_CUBEMAP_PASS ? sun_direction : normalize(street_visible_sun);
	float elevation = max(0.0, EYEDIR.y);
	float horizon = exp(-elevation * (5.0 - 1.5 * twilight));
	float sun_angle = max(0.0, dot(EYEDIR, sun));
	float rayleigh_phase = .75 * (1.0 + sun_angle * sun_angle);
	float haze = pow(sun_angle, 12.0) * (.55 + .45 * horizon);
	vec3 zenith = vec3(.16, .31, .54) * rayleigh_phase;
	vec3 horizon_color = mix(vec3(.50, .61, .73), vec3(.57, .32, .19), twilight * haze);
	vec3 clear = mix(zenith, horizon_color, horizon) + haze * mix(vec3(.15, .16, .16), vec3(.27, .13, .045), twilight);
	vec3 north_twilight = vec3(.019, .031, .057) * (.67 + .33 * horizon);
	clear = mix(north_twilight, clear, daylight);
	float sun_disk = smoothstep(.999976, .999992, sun_angle) * smoothstep(0.0, .032, sun.y);
	if (!AT_CUBEMAP_PASS) clear += vec3(6.6, 5.2, 3.8) * sun_disk;
	clear = mix(vec3(.065, .072, .077) * mix(.2, 1.0, daylight), clear, smoothstep(-.13, .01, EYEDIR.y));
	if (clear_photo_weight > 0.0 && cloud_cover < 1.0) {
		clear = mix(clear, photo_sky(SKY_COORDS, sun, AT_CUBEMAP_PASS), clear_photo_weight);
	}
	vec2 cloud_uv = SKY_COORDS;
	if (!AT_CUBEMAP_PASS) cloud_uv.x += street_cloud_phase;
	vec3 overcast = texture(overcast_sky, cloud_uv).rgb * mix(.023, .64, daylight);
	COLOR = mix(clear, overcast, cloud_cover);
}
