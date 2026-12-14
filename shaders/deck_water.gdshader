// Green water on the foredeck. One vertex per DeckWater cell; the vertex shader lifts it by the
// cell's water (or, for sea cells overtopping the bulwark, to the sea's level, so a sheet of water
// pours in over the side). Dry vertices sit just under the deck, out of sight.
//
// The `water` texture is RGBA float, one texel per cell: R = height above the deck, G = speed (m/s),
// B = 1 where there is water to draw, A = unused.
shader_type spatial;
render_mode blend_mix, cull_disabled, depth_draw_always;

uniform sampler2D water : filter_nearest;
uniform float cell = 1.0;
uniform vec3 green : source_color = vec3(0.06, 0.2, 0.17);
uniform vec3 foam_colour : source_color = vec3(0.86, 0.9, 0.9);

varying float v_depth;
varying float v_foam;
varying vec3 v_pos;

float height_at(ivec2 c, ivec2 size) {
	vec4 t = texelFetch(water, clamp(c, ivec2(0), size - 1), 0);
	return t.b > 0.5 ? t.r : -0.06;
}

void vertex() {
	ivec2 size = textureSize(water, 0);
	ivec2 c = ivec2(UV + 0.5);
	vec4 t = texelFetch(water, c, 0);
	float h = height_at(c, size);
	VERTEX.y += h;
	v_depth = t.b > 0.5 ? t.r : 0.0;
	v_foam = clamp(t.g / 2.5, 0.0, 1.0);
	v_pos = VERTEX;
	float hl = height_at(c - ivec2(1, 0), size), hr = height_at(c + ivec2(1, 0), size);
	float hd = height_at(c - ivec2(0, 1), size), hu = height_at(c + ivec2(0, 1), size);
	NORMAL = normalize(vec3(hl - hr, 2.0 * cell, hd - hu));
}

float hash(vec2 p) {
	return fract(sin(dot(p, vec2(41.3, 289.1))) * 13758.5453);
}

float noise(vec2 p) {
	vec2 i = floor(p), f = fract(p);
	f = f * f * (3.0 - 2.0 * f);
	return mix(mix(hash(i), hash(i + vec2(1, 0)), f.x), mix(hash(i + vec2(0, 1)), hash(i + vec2(1, 1)), f.x), f.y);
}

void fragment() {
	// Fast or thin water is broken white; deep, slower water shows green.
	float churn = noise(v_pos.xz * 1.7 + vec2(TIME * 1.3, -TIME * 2.1)) * 0.6 + noise(v_pos.xz * 4.3 - TIME * 3.0) * 0.4;
	float thin = 1.0 - smoothstep(0.05, 0.7, v_depth);
	float foam = clamp(v_foam * 0.7 + thin * 0.3 + (churn - 0.5) * 0.7, 0.0, 1.0);
	foam *= foam; // streaks of white on green, not a white blanket
	ALBEDO = mix(green, foam_colour, foam);
	ROUGHNESS = mix(0.08, 0.6, foam);
	SPECULAR = 0.5;
	ALPHA = smoothstep(0.0, 0.12, v_depth) * mix(0.8, 0.97, foam);
}
