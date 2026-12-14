// Rainwater standing on deck. One MultiMesh instance per puddle site: a flat quad a couple of
// centimetres over the plating, scaled to the site's diameter. INSTANCE_CUSTOM:
//   x = fill 0..1 (the puddle grows with it), y/z = where the water has run to, as a fraction of the
//   radius (x starboard, z aft: she's rolling), w = seed (its own ragged outline).
// The shape here must match PuddleView.Shape, which the footsteps use to know you're in one.
// The instance COLOR is the floor it lies on (PuddleView knows which): a centimetre of water shows the plating
// through it, darker, under the reflection. Rain rings ripple the surface; wind roughens it.
shader_type spatial;
render_mode blend_mix, cull_back, depth_draw_never, shadows_disabled;

uniform float rain = 0.0;
uniform float wind = 0.0;   // 0..1

varying vec4 v_custom;
varying vec3 v_floor;
varying float v_radius;

void vertex() {
	v_custom = INSTANCE_CUSTOM;
	v_floor = COLOR.rgb;
	v_radius = length(MODEL_MATRIX[0].xyz) * 0.5;
	if (INSTANCE_CUSTOM.x < 0.01) VERTEX = vec3(0.0); // dry: draw nothing
}

float hash(vec2 p) {
	return fract(sin(dot(p, vec2(41.3, 289.1))) * 13758.5453);
}

float noise(vec2 p) {
	vec2 i = floor(p), f = fract(p);
	f = f * f * (3.0 - 2.0 * f);
	return mix(mix(hash(i), hash(i + vec2(1, 0)), f.x), mix(hash(i + vec2(0, 1)), hash(i + vec2(1, 1)), f.x), f.y);
}

// Rain rings: one per cell of a jittered grid, each opening and fading on its own clock.
// Returns the slope of the ripple (d height / d position) at w, in metres.
vec2 rings(vec2 w, float cell, float salt) {
	vec2 id = floor(w / cell);
	vec2 centre = (id + 0.5 + (vec2(hash(id + salt), hash(id + salt + 7.1)) - 0.5) * 0.2) * cell;
	float clock = TIME * (1.4 + hash(id + salt + 3.3)) + hash(id + salt + 1.9);
	float phase = fract(clock);
	// Not every cell has a drop in it every cycle: fewer in lighter rain.
	if (hash(id + floor(clock) * 0.37 + salt) > rain) return vec2(0.0);
	vec2 d = w - centre;
	float dist = length(d);
	float r = phase * cell * 0.42;
	float x = (dist - r) / (cell * 0.07);
	float slope = -2.0 * x * exp(-x * x) * (1.0 - phase) * (1.0 - phase) * 0.2;
	return dist > 1e-4 ? d / dist * slope : vec2(0.0);
}

void fragment() {
	float fill = v_custom.x;
	vec2 offset = v_custom.yz;
	float seed = v_custom.w;
	vec2 p = UV * 2.0 - 1.0; // -1..1 across the site; y here is +z (aft)

	// The puddle grows from a spot to the whole site, and slides to the low side.
	float radius = 0.2 + 0.7 * sqrt(fill);
	vec2 centre = offset * (1.0 - radius) * 0.95;
	vec2 q = p - centre;
	float pressed = clamp(length(offset), 0.0, 1.0);
	if (pressed > 0.01) {
		// Pressed against the low edge: narrower that way, spread along the edge.
		vec2 along = offset / length(offset);
		vec2 across = vec2(-along.y, along.x);
		q = along * dot(q, along) * (1.0 + 0.5 * pressed) + across * dot(q, across) / (1.0 + 0.25 * pressed);
	}
	float ragged = (noise(p * 2.3 + seed * 17.0) - 0.5) * 0.45 + (noise(p * 6.1 - seed * 5.0) - 0.5) * 0.12;
	float d = length(q) + ragged * radius;
	float water = 1.0 - smoothstep(radius - 0.05, radius + 0.01, d);
	// A darker damp rim where it has just run back from.
	float damp = (1.0 - smoothstep(radius, radius + 0.25, d)) * 0.35;
	if (water + damp < 0.003) discard;

	// The surface: wind ruffle and rain rings, in metres, so the rings are the same size in every puddle.
	vec2 w = p * v_radius;
	vec2 slope = rings(w, 0.22, seed) + rings(w + 0.11, 0.3, seed + 31.0);
	vec2 drift = vec2(TIME * 0.6, TIME * 0.2);
	slope += (vec2(noise(w * 9.0 + drift), noise(w * 9.0 - drift + 13.0)) - 0.5) * 0.25 * wind;
	slope *= water;
	NORMAL_MAP = normalize(vec3(-slope.x, slope.y, 1.0)) * 0.5 + 0.5;

	ALBEDO = mix(v_floor * 0.8, v_floor * 0.55, water); // damp rim, then standing water
	ROUGHNESS = mix(0.5, 0.06, water);
	SPECULAR = 0.3;  // water's reflectance (F0 about 0.02): dark looking down, a mirror at a glance
	METALLIC = 0.0;
	ALPHA = clamp(water * 0.9 + damp, 0.0, 1.0);
}
