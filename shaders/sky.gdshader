// Deep Water sky. The camera lives aboard a ship that pitches and rolls, but the scene graph
// keeps the deck still and tilts the world instead. The sky must tilt with the world:
// sea_from_render turns the camera's view direction back into the level sea frame.
shader_type sky;

uniform mat3 sea_from_render = mat3(1.0);
uniform vec3 sun_dir = vec3(0.0, 1.0, 0.0);    // render space, towards the sun
uniform vec3 moon_dir = vec3(0.0, -1.0, 0.0);  // render space, towards the moon
uniform float daylight : hint_range(0.0, 1.0) = 1.0;
uniform float overcast : hint_range(0.0, 1.0) = 0.0;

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

void sky() {
	vec3 d = normalize(sea_from_render * EYEDIR);
	float h = d.y;
	float sun_height = (sea_from_render * sun_dir).y;

	vec3 zenith = mix(night_zenith, day_zenith, daylight);
	vec3 horizon = mix(night_horizon, day_horizon, daylight);
	vec3 grey = vec3(dot(horizon, vec3(0.33)));
	zenith = mix(zenith, grey * 0.8, overcast);
	horizon = mix(horizon, grey, overcast);
	vec3 col = mix(horizon, zenith, pow(clamp(h, 0.0, 1.0), 0.45));

	// Low sun: warm glow around it, strongest at the horizon.
	float towards_sun = max(dot(EYEDIR, sun_dir), 0.0);
	float low_sun = 1.0 - clamp(abs(sun_height) * 5.0, 0.0, 1.0);
	col += sunset * pow(towards_sun, 6.0) * low_sun * (1.0 - clamp(h * 2.5, 0.0, 1.0)) * 0.8;

	// Sun and moon discs.
	col += vec3(1.0, 0.95, 0.85) * smoothstep(0.99975, 0.9999, towards_sun) * 30.0 * step(-0.02, sun_height) * (1.0 - overcast);
	float towards_moon = dot(EYEDIR, moon_dir);
	col += vec3(0.8, 0.85, 0.95) * smoothstep(0.99985, 0.99993, towards_moon) * 1.5 * (1.0 - daylight);

	// Stars: fixed to the sea frame so they stay put while the ship rolls.
	if (h > 0.0) {
		vec3 cell = floor(d * 500.0);
		float star = step(0.9982, hash(cell)) * hash(cell + 7.0);
		col += vec3(star) * (1.0 - daylight) * (1.0 - overcast) * smoothstep(0.0, 0.12, h) * 1.6;
	}

	if (h < 0.0) {
		col = mix(horizon, below_horizon * max(daylight, 0.08), clamp(-h * 12.0, 0.0, 1.0));
	}
	COLOR = col;
}
