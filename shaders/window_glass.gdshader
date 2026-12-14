// Bridge window glass with rain on it: beads that come and go, and drops that run down leaving a
// trail. Coordinates come from the pane's own mesh (each pane is a thin box), so the pattern sticks
// to the glass while the ship moves.
shader_type spatial;
render_mode blend_mix, cull_back, depth_draw_opaque;

uniform vec4 glass : source_color = vec4(0.55, 0.7, 0.8, 0.18);
uniform float wetness : hint_range(0.0, 1.0) = 0.0;  // how many beads are sitting on the glass
uniform float rain : hint_range(0.0, 1.0) = 0.0;     // how many are running down right now
uniform float bead_scale = 11.0;                     // cells per metre: big enough to read at 360 lines

varying vec3 obj_pos;
varying vec3 obj_n;

float hash(vec2 p) {
	return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453);
}

void vertex() {
	obj_pos = VERTEX;
	obj_n = NORMAL;
}

void fragment() {
	// The pane's plane coordinates (metres): panes face along x or z.
	vec2 uv = abs(obj_n.x) > abs(obj_n.z) ? obj_pos.zy : obj_pos.xy;

	// Beads: one candidate per cell, each with its own size, place and life cycle.
	vec2 g = uv * bead_scale;
	vec2 cell = floor(g);
	vec2 f = fract(g) - 0.5;
	float h = hash(cell);
	vec2 off = (vec2(hash(cell + 3.1), hash(cell + 7.7)) - 0.5) * 0.5;
	float life = fract(TIME * (0.03 + 0.08 * h) + h);
	float r = mix(0.12, 0.33, hash(cell + 1.7)) * (1.0 - 0.5 * life);
	vec2 rel = f - off;
	float bead = step(h, wetness * 0.35) * smoothstep(r, r * 0.55, length(rel));

	// Runners: some columns have a drop sliding down, leaving a thinning trail above it.
	float columns = 7.0;
	float col = floor(uv.x * columns);
	float hc = hash(vec2(col, 11.0));
	float x = fract(uv.x * columns) - 0.5 - (hc - 0.5) * 0.6;
	float period = 1.6;
	float local = fract(uv.y / period + TIME * (0.15 + 0.35 * hc) / period + hc * 3.0);
	float wobble = sin(uv.y * 23.0 + hc * 40.0) * 0.06;
	float head = smoothstep(0.07, 0.03, length(vec2((x + wobble) * 1.4, (local - 0.02) * period * 3.0)));
	float trail = smoothstep(0.035, 0.0, abs(x + wobble)) * smoothstep(0.45, 0.03, local) * step(0.02, local) * 0.5;
	float runner = step(1.0 - rain * 0.8, hc) * max(head, trail);

	float water = clamp(bead + runner, 0.0, 1.0);
	vec2 slope = rel / max(r, 0.01) * bead + vec2(x * 8.0, 0.0) * runner;
	NORMAL_MAP = normalize(vec3(-slope * 0.9, 1.0)) * 0.5 + 0.5;
	NORMAL_MAP_DEPTH = 1.0;
	ALBEDO = mix(glass.rgb, vec3(0.8, 0.85, 0.9), water * 0.15);
	ALPHA = glass.a + water * 0.2;
	ROUGHNESS = mix(0.05, 0.02, water);
	METALLIC = 0.0;
	SPECULAR = 0.6 + 0.3 * water;
}
