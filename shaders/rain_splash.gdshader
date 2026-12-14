// A raindrop hitting the deck: a little crown of droplets thrown up and out, falling back, gone in
// a quarter of a second. One MultiMesh instance per splash, drawn as a quad that turns about the
// vertical to face the camera. INSTANCE_CUSTOM: x = spawn time (the `now` clock, which wraps every
// `wrap` seconds), y = seed, z = size (0: a spent slot, not drawn), w = unused.
shader_type spatial;
render_mode blend_mix, unshaded, cull_disabled, depth_draw_never, shadows_disabled;

uniform float now = 0.0;
uniform float life = 0.26;
uniform float wrap = 16.0;
uniform vec4 tint : source_color = vec4(0.8, 0.84, 0.88, 0.7);

varying float v_age;
varying float v_seed;

void vertex() {
	v_age = mod(now - INSTANCE_CUSTOM.x + wrap, wrap) / life;
	v_seed = INSTANCE_CUSTOM.y;
	// Turn about the ship's vertical to face the camera, keeping the instance's scale.
	MODELVIEW_MATRIX = VIEW_MATRIX * mat4(
		vec4(normalize(cross(vec3(0.0, 1.0, 0.0), INV_VIEW_MATRIX[2].xyz)), 0.0),
		vec4(0.0, 1.0, 0.0, 0.0),
		vec4(normalize(cross(INV_VIEW_MATRIX[0].xyz, vec3(0.0, 1.0, 0.0))), 0.0),
		MODEL_MATRIX[3]);
	MODELVIEW_MATRIX = MODELVIEW_MATRIX * mat4(
		vec4(length(MODEL_MATRIX[0].xyz), 0.0, 0.0, 0.0),
		vec4(0.0, length(MODEL_MATRIX[1].xyz), 0.0, 0.0),
		vec4(0.0, 0.0, 1.0, 0.0),
		vec4(0.0, 0.0, 0.0, 1.0));
	// Spent (or not yet born): collapse to nothing so the fragment shader never runs.
	if (INSTANCE_CUSTOM.z < 0.25 || v_age > 1.0) VERTEX = vec3(0.0);
}

float hash(float n) {
	return fract(sin(n * 91.345) * 47453.21);
}

void fragment() {
	// x: -1..1 across, y: 0 at the deck to 1 at the top of the quad.
	vec2 p = vec2(UV.x * 2.0 - 1.0, 1.0 - UV.y);
	float t = clamp(v_age, 0.0, 1.0);
	float a = 0.0;
	// The crown: droplets flung out on parabolas. Far bigger than life, or nobody would see them.
	for (int i = 0; i < 6; i++) {
		float fi = float(i);
		float side = (fi + 0.5) / 6.0 * 2.0 - 1.0 + (hash(v_seed + fi) - 0.5) * 0.3;
		float up = 0.6 + 0.5 * hash(v_seed * 1.7 + fi) - 0.35 * abs(side);
		vec2 d = vec2(side * 0.8 * t, up * 2.4 * t - 2.2 * t * t + 0.04);
		float r = 0.11 * (1.0 - 0.45 * t);
		a = max(a, 1.0 - smoothstep(r * 0.5, r, length((p - d) * vec2(1.0, 0.8))));
	}
	// The first instant: a column of water jumping up where the drop broke...
	float jet = (1.0 - smoothstep(0.0, 0.35, t)) * (1.0 - smoothstep(0.05, 0.1, abs(p.x))) * (1.0 - smoothstep(0.0, 0.45 * (1.0 - t), p.y));
	a = max(a, jet);
	// ...and a ring opening along the deck.
	float ring = 1.0 - smoothstep(0.0, 0.06, abs(length(vec2(p.x, p.y * 5.0)) - 0.12 - t * 0.7));
	a = max(a, ring * (1.0 - smoothstep(0.1, 0.6, t)) * step(p.y, 0.12) * 0.8);
	ALBEDO = tint.rgb;
	ALPHA = a * tint.a * (1.0 - t * t * t);
}
