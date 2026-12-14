// Deep Water sky. The camera lives aboard a ship that pitches and rolls, but the scene graph
// keeps the deck still and tilts the world instead. The sky must tilt with the world:
// sea_from_render turns the camera's view direction back into the level sea frame.
//
// Weather: a cloud deck at ~1.5 km (value-noise fbm on a plane, drifting with the wind),
// overcast greying, and lightning that lights the cloud from inside.
shader_type sky;

uniform mat3 sea_from_render = mat3(1.0);
uniform vec3 sun_dir = vec3(0.0, 1.0, 0.0);    // render space, towards the sun
uniform vec3 moon_dir = vec3(0.0, -1.0, 0.0);  // render space, towards the moon
uniform float daylight : hint_range(0.0, 1.0) = 1.0;
uniform float overcast : hint_range(0.0, 1.0) = 0.0;   // cloud cover 0..1
uniform float rain : hint_range(0.0, 1.0) = 0.0;       // darker, lower cloud base
uniform vec2 cloud_offset = vec2(0.0);                  // sea frame metres (east, -north), drifts with the wind
uniform float flash = 0.0;                              // lightning brightness, 0 = none
uniform vec3 flash_dir = vec3(0.0, 0.2, -1.0);          // sea frame, towards the strike

uniform vec3 day_zenith : source_color = vec3(0.18, 0.38, 0.72);
uniform vec3 day_horizon : source_color = vec3(0.68, 0.78, 0.86);
uniform vec3 night_zenith : source_color = vec3(0.003, 0.006, 0.016);
uniform vec3 night_horizon : source_color = vec3(0.016, 0.028, 0.05);
uniform vec3 below_horizon : source_color = vec3(0.02, 0.05, 0.07);
uniform vec3 sunset : source_color = vec3(1.0, 0.42, 0.18);

float hash(vec3 p) {
	p = fract(p * 0.3183099 + vec3(0.1, 0.2, 0.3));
	p *= 17.0;
	return fract(p.x * p.y * p.z * (p.x + p.y + p.z));
}

float hash2(vec2 p) {
	return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453);
}

float noise(vec2 p) {
	vec2 i = floor(p);
	vec2 f = fract(p);
	f = f * f * (3.0 - 2.0 * f);
	return mix(mix(hash2(i), hash2(i + vec2(1.0, 0.0)), f.x), mix(hash2(i + vec2(0.0, 1.0)), hash2(i + vec2(1.0, 1.0)), f.x), f.y);
}

float fbm(vec2 p) {
	float v = 0.0, a = 0.5;
	for (int i = 0; i < 5; i++) {
		v += a * noise(p);
		p = p * 2.03 + vec2(17.1, 9.2);
		a *= 0.5;
	}
	return v;
}

void sky() {
	vec3 d = normalize(sea_from_render * EYEDIR);
	float h = d.y;
	vec3 sun_sea = sea_from_render * sun_dir;
	float sun_height = sun_sea.y;

	vec3 zenith = mix(night_zenith, day_zenith, daylight);
	vec3 horizon = mix(night_horizon, day_horizon, daylight);
	vec3 grey = vec3(dot(horizon, vec3(0.33)));
	// Overcast is grey, and a rain sky is a dark grey: thick cloud lets much less light through.
	zenith = mix(zenith, grey * mix(0.62, 0.32, rain), overcast);
	horizon = mix(horizon, grey * mix(0.85, 0.55, rain), overcast);
	vec3 col = mix(horizon, zenith, pow(clamp(h, 0.0, 1.0), 0.45));

	// Low sun: warm glow around it, strongest at the horizon. Cloud smothers it.
	float towards_sun = max(dot(EYEDIR, sun_dir), 0.0);
	float low_sun = 1.0 - clamp(abs(sun_height) * 5.0, 0.0, 1.0);
	col += sunset * pow(towards_sun, 6.0) * low_sun * (1.0 - clamp(h * 2.5, 0.0, 1.0)) * 0.8 * (1.0 - 0.7 * overcast);

	// Sun and moon discs.
	col += vec3(1.0, 0.95, 0.85) * smoothstep(0.99975, 0.9999, towards_sun) * 30.0 * step(-0.02, sun_height) * (1.0 - overcast);
	float towards_moon = dot(EYEDIR, moon_dir);
	col += vec3(0.8, 0.85, 0.95) * smoothstep(0.99985, 0.99993, towards_moon) * 1.5 * (1.0 - daylight) * (1.0 - overcast);

	// Stars: fixed to the sea frame so they stay put while the ship rolls.
	if (h > 0.0) {
		vec3 cell = floor(d * 500.0);
		float star = step(0.9982, hash(cell)) * hash(cell + 7.0);
		col += vec3(star) * (1.0 - daylight) * (1.0 - overcast) * smoothstep(0.0, 0.12, h) * 1.6;
	}

	// Cloud deck: project the view ray onto a plane ~1.5 km up (lower in rain).
	if (h > 0.0 && overcast > 0.01) {
		float base = mix(1600.0, 700.0, rain);
		vec2 p = d.xz / max(h, 0.02) * base + cloud_offset;
		float n = fbm(p / 2600.0);
		// Cover 0 → a few wisps; cover 1 → solid overcast with texture.
		float density = smoothstep(1.0 - overcast * 0.95 - 0.1, 1.0 - overcast * 0.95 + 0.25, n + overcast * 0.25);
		// Light: sunlit tops near the sun, dark grey bases, much darker in rain; faint at night.
		vec3 lit = mix(vec3(0.03, 0.035, 0.045), vec3(0.92, 0.93, 0.95), daylight) * (1.0 - 0.4 * overcast * overcast);
		vec3 dark = mix(vec3(0.012, 0.014, 0.02), vec3(0.45, 0.48, 0.52), daylight) * mix(1.0, 0.45, rain) * (1.0 - 0.25 * overcast);
		float thick = smoothstep(0.4, 0.9, n);
		vec3 cloud = mix(lit, dark, thick * (0.5 + 0.5 * overcast));
		cloud += sunset * pow(towards_sun, 4.0) * low_sun * 0.5 * (1.0 - thick);
		// Lightning lights the cloud around the strike from inside.
		float near_flash = pow(max(dot(d, normalize(flash_dir)), 0.0), 3.0);
		cloud += vec3(0.75, 0.8, 1.0) * flash * (0.25 + 2.5 * near_flash) * (0.4 + 0.6 * thick);
		// Distant cloud fades into the horizon haze.
		float far = smoothstep(0.0, 0.12, h);
		col = mix(col, cloud, density * far);
	}

	// A flash also brightens the whole sky a little (and the haze near the horizon a lot).
	col += vec3(0.6, 0.65, 0.8) * flash * 0.15 * (1.0 - clamp(h * 3.0, 0.0, 1.0));

	// Below the horizon: only wave faces reflect this, and in reality they'd see other waves and haze.
	// A dimmed horizon reads right; the old dark colour sprinkled black specks over the distant sea.
	if (h < 0.0) {
		col = mix(horizon, mix(horizon * 0.6, below_horizon, 0.3) * max(daylight, 0.08), clamp(-h * 4.0, 0.0, 1.0));
	}
	COLOR = col;
}
