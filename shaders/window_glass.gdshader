// Bridge window glass with rain on it: beads that come and go, and drops that run down leaving a
// trail. Coordinates come from the pane's own mesh (each pane is a thin box), so the pattern sticks
// to the glass while the ship moves.
//
// Front panes have straight-line wipers (Game/BridgeWipers): `wiped` says, for each strip across a
// pane, how recently the blade went past (1 = just now). Wiped glass is clear, then beads up again as
// the rain refills it. A thin line of water is pushed along in front of the blade.
shader_type spatial;
render_mode blend_mix, cull_back, depth_draw_opaque;

uniform vec4 glass : source_color = vec4(0.55, 0.7, 0.8, 0.18);
uniform float wetness : hint_range(0.0, 1.0) = 0.0;  // how many beads are sitting on the glass
uniform float rain : hint_range(0.0, 1.0) = 0.0;     // how many are running down right now
uniform float bead_scale = 11.0;                     // cells per metre: big enough to read at 360 lines

// Wipers. Panes repeat every pane_width from pane_origin (mesh x); the blade runs between
// pane_origin + wipe_margin and the far mullion - wipe_margin, over wipe_y (mesh y).
const int WIPE_BINS = 32;
uniform float wiped[32];
uniform float blade = 0.0;
uniform float pane_origin = -16.0;
uniform float pane_width = 0.0;                      // 0 = no wipers on this glass
uniform float wipe_margin = 0.16;
uniform vec2 wipe_y = vec2(-0.9, 0.8);

varying vec3 obj_pos;
varying vec3 obj_n;

float hash(vec2 p) {
	return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453);
}

float wiped_at(float t) {
	float f = clamp(t, 0.0, 1.0) * float(WIPE_BINS) - 0.5;
	int i0 = clamp(int(floor(f)), 0, WIPE_BINS - 1);
	int i1 = min(i0 + 1, WIPE_BINS - 1);
	return mix(wiped[i0], wiped[i1], clamp(f - floor(f), 0.0, 1.0));
}

void vertex() {
	obj_pos = VERTEX;
	obj_n = NORMAL;
}

void fragment() {
	// The pane's plane coordinates (metres): panes face along x or z.
	bool front = abs(obj_n.z) > abs(obj_n.x);
	vec2 uv = front ? obj_pos.xy : obj_pos.zy;

	// Where this fragment sits in the blade's travel (0..1 across the pane), if it's in reach at all.
	float clear = 0.0;
	float edge = 0.0;
	if (front && pane_width > 0.0) {
		float across = mod(obj_pos.x - pane_origin, pane_width);
		float t = (across - wipe_margin) / (pane_width - 2.0 * wipe_margin);
		float reach = step(wipe_y.x, obj_pos.y) * step(obj_pos.y, wipe_y.y) * step(0.0, t) * step(t, 1.0);
		clear = wiped_at(t) * reach;
		// The bow wave of water the blade pushes along.
		float d = (t - blade) * (pane_width - 2.0 * wipe_margin);
		edge = reach * smoothstep(0.03, 0.0, abs(abs(d) - 0.05)) * wetness; // either side: it changes direction
	}
	float wet = wetness * (1.0 - clear);

	// Beads: one candidate per cell, each with its own size, place and life cycle.
	vec2 g = uv * bead_scale;
	vec2 cell = floor(g);
	vec2 f = fract(g) - 0.5;
	float h = hash(cell);
	vec2 off = (vec2(hash(cell + 3.1), hash(cell + 7.7)) - 0.5) * 0.5;
	float life = fract(TIME * (0.03 + 0.08 * h) + h);
	float r = mix(0.12, 0.33, hash(cell + 1.7)) * (1.0 - 0.5 * life);
	vec2 rel = f - off;
	float present = step(h, wet * 0.35);
	float bead = present * smoothstep(r, r * 0.55, length(rel));
	// A drop is a tiny lens: it shows the darker world below the horizon round its rim and catches a
	// glint near the top. That rim is what makes beads readable at 360 lines against a bright sky.
	float d = length(rel) / max(r, 0.01);
	float rim = present * smoothstep(1.0, 0.8, d) * smoothstep(0.35, 0.75, d);
	float glint = present * smoothstep(0.32, 0.12, length(rel - vec2(-0.25, 0.3) * r));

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
	float runner = step(1.0 - rain * 0.8, hc) * max(head, trail) * (1.0 - clear);

	float water = clamp(bead + runner + edge * 0.7, 0.0, 1.0);
	float dark = clamp(rim * 0.8 + runner * 0.35 + edge * 0.5, 0.0, 1.0);
	vec2 slope = rel / max(r, 0.01) * bead + vec2(x * 8.0, 0.0) * runner;
	NORMAL_MAP = normalize(vec3(-slope * 0.9, 1.0)) * 0.5 + 0.5;
	NORMAL_MAP_DEPTH = 1.0;
	ALBEDO = mix(mix(glass.rgb, vec3(0.8, 0.85, 0.9), water * 0.15), vec3(0.16, 0.18, 0.2), dark * 0.85);
	ALBEDO = mix(ALBEDO, vec3(0.95), glint * 0.6);
	ALPHA = glass.a + water * 0.12 + dark * 0.4 + glint * 0.3;
	ROUGHNESS = mix(0.05, 0.02, water);
	METALLIC = 0.0;
	SPECULAR = 0.6 + 0.3 * water;
}
